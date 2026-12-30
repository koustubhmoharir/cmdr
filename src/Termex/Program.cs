using System.Reflection;
using System.Runtime.CompilerServices;
using Cfgedit.Tui;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Cmdr.Core.Config;
using Cmdr.Tui;
using Csvedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Mdedit.Tui;
using Scratchpad.Tui;
using Shared.Core;
using Shared.Processes;
using Shared.Tui;
using Terminal.Gui.App;

namespace Termex;

internal static class Program
{
    // The editors --as accepts, by the id of their factory.
    private static readonly string[] EditorIds = ["text", "md", "pad", "adoc", "cfg", "csv", "cmdr", "logvu", "cleanup"];

    private static int Main(string[] args)
    {
        UnpackedLibraries.GiveToUser();
        return Run(args);
    }

    /// <summary>Whether <paramref name="id"/> names an editor that <c>--as</c> accepts.</summary>
    internal static bool IsEditorId(string id) => EditorIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    internal static int Run(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the command line and the user interface. Returns the process exit code.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the errors.</param>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args is [ServiceElevation.Flag, ..]) return ServiceElevation.Execute(args);
        if (args is [ProcessElevation.Flag, ..]) return ProcessElevation.Execute(args);

        // A stop of a command with Ctrl+C restarts this executable as the helper, so the helper is answered before anything else.
        if (CtrlCHelperArguments.TryRun(args, "termex") is { } helperExitCode)
        {
            return helperExitCode;
        }

        if (args is ["--version"])
        {
            stdout.WriteLine("termex " + Version());
            return 0;
        }

        // The width measure is installed before any command output is parsed: cmdr's output is laid out by the widths it gives.
        RuntimeHelpers.RunModuleConstructor(typeof(DisplayWidthSetup).Module.ModuleHandle);

        string? editor = null;
        bool restore = false;
        var paths = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--restore" && !restore) restore = true;
            else if (args[i] == "--as" && i + 1 < args.Length && editor == null)
            {
                editor = args[++i];
            }
            else if (args[i].StartsWith('-'))
            {
                stderr.WriteLine($"Usage: termex [--as {string.Join('|', EditorIds)}] [file ... | directory]");
                stderr.WriteLine("       termex --restore [directory]");
                stderr.WriteLine("       termex --version");
                return 2;
            }
            else paths.Add(args[i]);
        }
        if (editor != null && (paths.Count != 1 || Directory.Exists(paths[0]) || !IsEditorId(editor)))
        {
            stderr.WriteLine("termex: --as requires an editor and one file");
            return 2;
        }
        if (restore && (editor != null || paths.Count > 1 || (paths.Count == 1 && !Directory.Exists(paths[0]))))
        {
            stderr.WriteLine("termex: --restore accepts at most one existing directory and cannot be combined with --as");
            return 2;
        }
        string launch = Directory.GetCurrentDirectory();
        if (paths.Count > 1 && paths.Any(Directory.Exists))
        {
            stderr.WriteLine("termex: a directory must be the only operand");
            return 2;
        }
        string directory = paths.Count == 1 && Directory.Exists(paths[0]) ? Path.GetFullPath(paths[0]) : launch;
        WorkspaceStore? store = null;
        WorkspaceSession? saved = null;
        try
        {
            if (restore)
            {
                store = WorkspaceStore.Open(paths.Count == 0 ? null : directory);
                saved = store.Load();
            }
        }
        catch (IOException ex)
        {
            store?.Dispose();
            stderr.WriteLine("termex: " + ex.Message);
            return 1;
        }
        // Release ownership only after the writer has flushed and the UI has restored the terminal.
        using var ownership = store;
        var writer = store == null ? null : new WorkspaceWriter(store);
        using (writer)
        using (IApplication app = Application.Create())
        {
            app.Init();
            AppLook.Apply();
            IReadOnlyList<IConfigCheck> checks = [new CmdrConfigCheck(), new LogvuConfigCheck(), new CleanupConfigCheck()];

            // The configuration editor matches every JSON file, so the cmdr, logvu and cleanup factories come before it: a config of theirs opens in them.
            var text = new TextEditorFactory();
            using var workspace = new Workspace(app, [new MarkdownEditorFactory(), new ScratchpadEditorFactory(), new AsciidocEditorFactory(), new CommandEditorFactory(), new LogEditorFactory(), new CleanupEditorFactory(), new ArchiveEditorFactory(text.Display), new ConfigEditorFactory(checks), new CsvEditorFactory(), text], directory);
            var foreground = new ForegroundActions(app, workspace);
            workspace.TerminalActionRequested = foreground.Request;
            workspace.Authenticate = foreground.Authenticate;
            app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
            {
                if (writer != null)
                {
                    workspace.EnableSession(writer, saved, paths.Count == 0 ? "default" : directory);
                    WarnAboutSudo(workspace);
                    return false;
                }
                if (!(paths.Count == 1 && Directory.Exists(paths[0])))
                {
                    bool first = true;
                    foreach (string path in paths)
                    {
                        if (workspace.Open(Path.GetFullPath(path, launch), editor, first)) first = false;
                    }
                }
                if (workspace.Sessions.Count == 0) workspace.Browse();
                WarnAboutSudo(workspace);
                return false;
            });
            app.Run(workspace);
        }
        if (writer?.Error is not { } error) return 0;
        stderr.WriteLine("termex: workspace save failed: " + error);
        return 1;
    }

    // What termex itself writes goes to the user, but a program the user starts from it is as much root as termex is.
    private static void WarnAboutSudo(Workspace workspace)
    {
        if (FolderUser.BySudo() != null) workspace.ShowInfo("Running as root by sudo. Shells and commands started here also run as root.");
    }

    // The version set in Directory.Build.props.
    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
