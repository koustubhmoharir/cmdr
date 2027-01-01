using System.Diagnostics;
using Shared.Core;
using Shared.Processes;

namespace Termex;

/// <summary>Where Open shell and Run command start their program.</summary>
internal enum LaunchTarget
{
    /// <summary>The terminal of termex, which is released while the program runs.</summary>
    CurrentTerminal,

    /// <summary>A new pane of zellij.</summary>
    Zellij,

    /// <summary>A new tab of Windows Terminal, on Windows.</summary>
    WindowsTerminal,

    /// <summary>A new tab of Windows Terminal, from WSL.</summary>
    Wsl,
}

/// <summary>What came of starting a launcher (zellij or wt.exe).</summary>
/// <param name="Exited">Whether it ended within the time it was given.</param>
/// <param name="ExitCode">Its exit code, when it ended.</param>
/// <param name="Output">What it wrote to standard output.</param>
/// <param name="Error">What it wrote to standard error.</param>
internal sealed record LauncherResult(bool Exited, int ExitCode, string Output = "", string Error = "");

/// <summary>
/// The surroundings of termex that decide where a program starts. What reads the system or starts a program can be replaced, so that tests never
/// reach the zellij or Windows Terminal they run in.
/// </summary>
internal sealed class TerminalHost
{
    /// <summary>How long a launcher is waited for.</summary>
    internal static readonly TimeSpan LauncherTimeout = TimeSpan.FromSeconds(5);

    public required bool Windows { get; init; }

    /// <summary>Whether termex is root by sudo.</summary>
    public required bool Sudo { get; init; }

    /// <summary>The value of an environment variable, or null.</summary>
    public required Func<string, string?> Variable { get; init; }

    /// <summary>The class of the window that owns the console, or null when there is none.</summary>
    public required Func<string?> ConsoleOwnerClass { get; init; }

    public required string LocalData { get; init; }

    public required string UserName { get; init; }

    /// <summary>The full path of the shell termex was started from on Windows, or null.</summary>
    public required Func<string?> DetectShell { get; init; }

    /// <summary>The full path of the running WindowsTerminal.exe on Windows, or null when it is not known.</summary>
    public required Func<string?> RunningTerminal { get; init; }

    public required Func<string, bool> FileExists { get; init; }

    /// <summary>Starts a launcher with its streams kept off the screen and waits for it. Throws when it cannot be started.</summary>
    public required Func<ProcessStartInfo, LauncherResult> Launch { get; init; }

    /// <summary>How long a new shell of zellij is waited for before the command is typed into it all the same.</summary>
    public TimeSpan ShellWait { get; init; } = TimeSpan.FromSeconds(2);

    // The program of the Terminal that a WSL session runs in, while its file exists (see WslTerminal).
    private string? _wslTerminal;

    public static TerminalHost ForThisSystem() => new()
    {
        Windows = OperatingSystem.IsWindows(),
        Sudo = FolderUser.BySudo() != null,
        Variable = Environment.GetEnvironmentVariable,
        ConsoleOwnerClass = WindowsTerminal.ConsoleOwnerClass,
        LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        UserName = Environment.UserName,
        DetectShell = AncestorShell.Find,
        RunningTerminal = RunningWindowsTerminal.Find,
        FileExists = IsFileOrLink,
        Launch = start => RunLauncher(start, LauncherTimeout),
    };

    /// <summary>
    /// The program of the Windows Terminal that this WSL session runs in: its wt.exe, else its WindowsTerminal.exe. It takes about a second to find, so
    /// a found one is kept while its file exists. Nothing found is not kept, and null then means that wt.exe from PATH is used.
    /// </summary>
    internal string? WslTerminal()
    {
        if (_wslTerminal is null || !FileExists(_wslTerminal)) _wslTerminal = TerminalLaunch.FindWslTerminal(this);
        return _wslTerminal;
    }

    /// <summary>
    /// Where a program starts now. Under sudo it is always this terminal: the programs of the others would not be root's, or would be asked for by
    /// root from a session of the user.
    /// </summary>
    public LaunchTarget Target()
    {
        if (Sudo) return LaunchTarget.CurrentTerminal;

        // The value of ZELLIJ is "0", so only its presence says anything.
        if (Has("ZELLIJ")) return LaunchTarget.Zellij;
        if (Windows)
        {
            return WindowsTerminal.Detected(Variable("WT_SESSION"), ConsoleOwnerClass) ? LaunchTarget.WindowsTerminal : LaunchTarget.CurrentTerminal;
        }

        return Has("WT_SESSION") && Has("WSL_DISTRO_NAME") ? LaunchTarget.Wsl : LaunchTarget.CurrentTerminal;
    }

    /// <summary>The shell: $SHELL, or /bin/sh, and on Windows the one termex was started from, or the command interpreter.</summary>
    public HostShell Shell()
    {
        if (!Windows) return HostShell.At(Variable("SHELL") is { Length: > 0 } shell ? shell : "/bin/sh");
        if (DetectShell() is { } detected) return HostShell.At(detected, detected: true);

        // COMSPEC names cmd, whatever the file is called.
        return new HostShell(CommandInterpreter, ShellKind.Cmd, "cmd");
    }

    /// <summary>The command interpreter of Windows.</summary>
    public string CommandInterpreter => Variable("COMSPEC") is { Length: > 0 } interpreter ? interpreter : "cmd.exe";

    /// <summary>
    /// The full path of a program in PATH, or null. The search of Process.Start also looks in the current folder, where anything may be, so it is
    /// not used.
    /// </summary>
    public string? FindOnPath(string name) =>
        (Variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(Path.IsPathRooted)
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(FileExists);

    /// <summary>
    /// Runs a launcher with no input and its output captured, so that nothing reaches the screen of termex. A launcher that does not end in time
    /// is left running.
    /// </summary>
    internal static LauncherResult RunLauncher(ProcessStartInfo start, TimeSpan timeout)
    {
        start.UseShellExecute = false;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        var process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
        try { process.StandardInput.Close(); }
        catch (IOException) { } // it has ended already
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();

        // Not disposed while it runs: that would close the pipes it may still write to.
        if (!process.WaitForExit(timeout)) return new LauncherResult(false, 0);
        int code = process.ExitCode;

        // A program that the launcher started may hold the pipes open after it, so the reading is not waited for without end.
        Task.WaitAll([output, error], timeout);
        var result = new LauncherResult(true, code, output.IsCompletedSuccessfully ? output.Result : "", error.IsCompletedSuccessfully ? error.Result : "");
        if (output.IsCompleted && error.IsCompleted) process.Dispose();
        return result;
    }

    // From WSL, wt.exe can be a link that runs though it cannot be followed, so a link counts whatever it leads to.
    internal static bool IsFileOrLink(string path)
    {
        if (File.Exists(path)) return true;
        FileAttributes attributes = new FileInfo(path).Attributes;
        return (int)attributes != -1 && attributes.HasFlag(FileAttributes.ReparsePoint) && !attributes.HasFlag(FileAttributes.Directory);
    }

    private bool Has(string variable) => !string.IsNullOrEmpty(Variable(variable));
}
