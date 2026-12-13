using System.Reflection;
using Logvu.Core.Config;
using Logvu.Tui;
using Shared.Core;

namespace Logvu;

internal static class Program
{
    private static int Main(string[] args) =>
        Run(
            args,
            new CommandIo(Console.In, Console.Out, Console.Error, Interactive: !Console.IsInputRedirected && !Console.IsErrorRedirected),
            new CommandStores(RecentFiles.DefaultStorePathFor("logvu"), LogvuHost.DefaultTrustedFolders()),
            LogvuHost.RunPicker,
            LogvuHost.Run);

    /// <summary>Runs the command line with the recent-configs picker and no stores. Returns the process exit code.</summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Run(args, new CommandIo(TextReader.Null, stdout, stderr, Interactive: false), CommandStores.None, LogvuHost.RunPicker, LogvuHost.Run);

    /// <summary>
    /// Runs the command line with no stores and no question. With no arguments, <paramref name="showPicker"/> is given the recent list (null
    /// when there is no store). Returns the process exit code.
    /// </summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Action<RecentFiles?> showPicker) =>
        Run(args, new CommandIo(TextReader.Null, stdout, stderr, Interactive: false), CommandStores.None, (recent, _) => showPicker(recent), LogvuHost.Run);

    /// <summary>
    /// Runs the command line over the given input and output, with the stores the recent list and the scripts' trust are kept in. Returns the
    /// process exit code.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="io">The input and outputs, and whether a person can answer a question.</param>
    /// <param name="stores">Where the recent list and the trusted folders are kept.</param>
    /// <param name="showPicker">Shows the recent-configs picker with the recent list and the trusted folders.</param>
    /// <param name="runMain">Runs the main window of a config that was opened, with the recent list and the trusted folders.</param>
    internal static int Run(
        string[] args,
        CommandIo io,
        CommandStores stores,
        Action<RecentFiles?, TrustedFolders?> showPicker,
        Action<LogvuConfig, RecentFiles?, TrustedFolders?> runMain)
    {
        if (args is ["--version"])
        {
            io.Stdout.WriteLine("logvu " + Version());
            return 0;
        }

        if (args is [])
        {
            showPicker(LoadRecent(stores.RecentPath), stores.Trusted);
            return 0;
        }

        if (args is [var configPath] && configPath.Length > 0 && !configPath.StartsWith('-'))
        {
            return Open(configPath, io, stores, runMain);
        }

        return Usage(io.Stderr);
    }

    // Loads the config, records it in the recent list and runs the main window, which switches sets from that list. A config that
    // does not load is reported and the TUI is not started. A config whose script the user does not trust does not run it.
    private static int Open(string configPath, CommandIo io, CommandStores stores, Action<LogvuConfig, RecentFiles?, TrustedFolders?> runMain)
    {
        LogvuConfigFile file;
        try
        {
            file = LogvuConfigFile.Read(configPath);
        }
        catch (LogvuConfigException ex)
        {
            io.Stderr.WriteLine($"logvu: {ex.Message}");
            return 1;
        }

        var trust = new EnvScriptTrust(stores.Trusted, question => ConfirmTrust(io.Stdin, io.Stderr, question));
        if (file.HasEnvScript && !io.Interactive && !trust.IsTrusted(file))
        {
            // Nobody can answer the question, so the folder is named and the way to trust it is shown.
            io.Stderr.WriteLine($"logvu: {file.ConfigPath} has an envScript and {FolderOf(file)} is not trusted. Open it in a terminal once to trust the folder.");
            return 1;
        }

        TrustDecision decision;
        try
        {
            decision = trust.Permit(file);
        }
        catch (IOException ex)
        {
            io.Stderr.WriteLine($"logvu: {ex.Message}");
            return 1;
        }

        if (decision == TrustDecision.Declined)
        {
            io.Stderr.WriteLine("logvu: cancelled");
            return 1;
        }

        if (decision == TrustDecision.RunUnsaved)
        {
            io.Stderr.WriteLine("logvu: " + LogvuHost.UnsavedTrustMessage);
        }

        LogvuConfig? config = file.HasEnvScript
            ? ResolveWithCtrlC(file, io.Stderr)
            : ResolveConfig(file, io.Stderr, CancellationToken.None);
        if (config is null)
        {
            return 1;
        }

        RecentFiles? recent = RecordRecent(stores.RecentPath, config.ConfigPath);
        runMain(config, recent, stores.Trusted);
        return 0;
    }

    /// <summary>
    /// Asks whether the folder of a config's script is trusted, on <paramref name="output"/>, and reads the answer from <paramref name="input"/>.
    /// Only <c>y</c> or <c>yes</c>, in any case, trusts. A closed input is a no.
    /// </summary>
    /// <param name="input">Where the answer is read from.</param>
    /// <param name="output">Where the question is written.</param>
    /// <param name="question">The question.</param>
    internal static bool ConfirmTrust(TextReader input, TextWriter output, TrustQuestion question)
    {
        output.WriteLine($"{question.FileName} runs a script when it is opened:");
        output.WriteLine(question.Command);
        output.Write($"Trust {question.Folder} and run it? [y/N] ");
        output.Flush();

        string? answer = input.ReadLine()?.Trim();
        return string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) || string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves a config whose <c>envScript</c> runs, with Ctrl+C cancelling the script. The script runs in its own process group or
    /// job, so a terminal Ctrl+C would not reach it, and logvu would exit and leave it running. The handler is removed on every path.
    /// </summary>
    private static LogvuConfig? ResolveWithCtrlC(LogvuConfigFile file, TextWriter stderr)
    {
        using var cancel = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            // Handled here, so the process does not end before the script is killed.
            e.Cancel = true;
            cancel.Cancel();
        };

        Console.CancelKeyPress += onCancel;
        try
        {
            return ResolveConfig(file, stderr, cancel.Token);
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>
    /// Runs the config's <c>envScript</c>, if it has one, and returns the resolved config. Writes the progress line first, then
    /// reports a cancel or a failure as <c>logvu: …</c> on <paramref name="stderr"/>. Returns null on a cancel or a failure. A config
    /// without a script writes nothing and completes at once.
    /// </summary>
    /// <param name="file">The config as read.</param>
    /// <param name="stderr">Receives the progress line and the messages.</param>
    /// <param name="cancellationToken">Stops the script; its process tree is killed.</param>
    internal static LogvuConfig? ResolveConfig(LogvuConfigFile file, TextWriter stderr, CancellationToken cancellationToken)
    {
        if (file.HasEnvScript)
        {
            stderr.WriteLine($"logvu: running envScript of {file.ConfigPath}…");
        }

        try
        {
            return file.ResolveAsync(cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stderr.WriteLine("logvu: cancelled");
            return null;
        }
        catch (LogvuConfigException ex)
        {
            stderr.WriteLine($"logvu: {ex.Message}");
            return null;
        }
    }

    // The folder a trust for the file would cover. A file whose links cannot be resolved has no folder to name, so its folder is named as written.
    private static string FolderOf(LogvuConfigFile file)
    {
        try
        {
            return EnvScriptTrust.FolderOf(file);
        }
        catch (IOException)
        {
            return Path.GetDirectoryName(file.ConfigPath) ?? file.ConfigPath;
        }
    }

    // The recent list in its store, or null when there is no store.
    private static RecentFiles? LoadRecent(string? storePath) => storePath is null ? null : RecentFiles.Load(storePath);

    // Moves an opened config to the front of the recent list and saves it, and returns the list. Without a store nothing is recorded and
    // the result is null; a failed save is ignored.
    private static RecentFiles? RecordRecent(string? storePath, string configPath)
    {
        RecentFiles? recent = LoadRecent(storePath);
        if (recent is null)
        {
            return null;
        }

        recent.Add(configPath);
        recent.TrySave();
        return recent;
    }

    private static int Usage(TextWriter stderr)
    {
        stderr.WriteLine("usage: logvu <config.json>");
        stderr.WriteLine("       logvu               pick a recently used config");
        stderr.WriteLine("       logvu --version");
        return 2;
    }

    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}

/// <summary>The input and outputs of the command line, and whether a person can answer a question on them.</summary>
/// <param name="Stdin">Where a question's answer is read from.</param>
/// <param name="Stdout">The standard output.</param>
/// <param name="Stderr">The standard error: the messages, and the questions.</param>
/// <param name="Interactive">False when the input or the error output is redirected, so that no question is asked.</param>
internal sealed record CommandIo(TextReader Stdin, TextWriter Stdout, TextWriter Stderr, bool Interactive);

/// <summary>Where the command line keeps its data: the recent list and the trusted folders. A null store has no location, and nothing is kept.</summary>
/// <param name="RecentPath">The recent list's store file, or null.</param>
/// <param name="Trusted">The trusted folders, or null.</param>
internal sealed record CommandStores(string? RecentPath, TrustedFolders? Trusted)
{
    /// <summary>No stores: nothing is recorded and nothing is trusted.</summary>
    public static CommandStores None { get; } = new(null, null);
}
