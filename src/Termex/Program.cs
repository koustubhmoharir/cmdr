using System.Runtime.CompilerServices;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Tui;
using Csvedit.Tui;
using Logvu.Core.Config;
using Logvu.Tui;
using Mdedit.Tui;
using Shared.Core;
using Shared.Processes;
using Shared.Tui;
using Terminal.Gui.App;

namespace Termex;

internal static class Program
{
    // The editors --as accepts, by the id of their factory.
    private static readonly string[] EditorIds = ["text", "md", "cfg", "csv", "cmdr", "logvu"];

    private static int Main(string[] args) => Run(args);

    /// <summary>Whether <paramref name="id"/> names an editor that <c>--as</c> accepts.</summary>
    internal static bool IsEditorId(string id) => EditorIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    internal static int Run(string[] args)
    {
        // A stop of a command with Ctrl+C restarts this executable as the helper, so the helper is answered before anything else.
        if (CtrlCHelperArguments.TryRun(args, "termex") is { } helperExitCode)
        {
            return helperExitCode;
        }

        // The width measure is installed before any command output is parsed: cmdr's output is laid out by the widths it gives.
        RuntimeHelpers.RunModuleConstructor(typeof(DisplayWidthSetup).Module.ModuleHandle);

        string? editor = null;
        var paths = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--as" && i + 1 < args.Length && editor == null)
            {
                editor = args[++i];
            }
            else if (args[i].StartsWith('-'))
            {
                Console.Error.WriteLine($"Usage: termex [--as {string.Join('|', EditorIds)}] [file ... | directory]");
                return 2;
            }
            else paths.Add(args[i]);
        }
        if (editor != null && (paths.Count != 1 || Directory.Exists(paths[0]) || !IsEditorId(editor)))
        {
            Console.Error.WriteLine("termex: --as requires an editor and one file");
            return 2;
        }
        string launch = Directory.GetCurrentDirectory();
        if (paths.Count > 1 && paths.Any(Directory.Exists))
        {
            Console.Error.WriteLine("termex: a directory must be the only operand");
            return 2;
        }
        string directory = paths.Count == 1 && Directory.Exists(paths[0]) ? Path.GetFullPath(paths[0]) : launch;
        IApplication app = Application.Create();
        try
        {
            app.Init();
            AppLook.Apply();
            IReadOnlyList<IConfigCheck> checks = [new CmdrConfigCheck(), new LogvuConfigCheck()];

            // The configuration editor matches every JSON file, so the cmdr and logvu factories come before it: a config of theirs opens in them.
            using var workspace = new Workspace(app, [new MarkdownEditorFactory(), new CommandEditorFactory(), new LogEditorFactory(), new ConfigEditorFactory(checks), new CsvEditorFactory(), new TextEditorFactory()], directory);
            var foreground = new ForegroundActions(app, workspace);
            workspace.TerminalActionRequested = foreground.Request;
            app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
            {
                if (!(paths.Count == 1 && Directory.Exists(paths[0])))
                {
                    bool first = true;
                    foreach (string path in paths)
                    {
                        if (workspace.Open(Path.GetFullPath(path, launch), editor, first)) first = false;
                    }
                }
                if (workspace.Sessions.Count == 0) workspace.Browse();
                return false;
            });
            app.Run(workspace);
            return 0;
        }
        finally { app.Dispose(); }
    }
}
