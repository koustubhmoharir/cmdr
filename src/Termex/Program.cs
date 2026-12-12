using Cfgedit.Tui;
using Mdedit.Tui;
using Csvedit.Tui;
using Cmdr.Core.Config;
using Logvu.Core.Config;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;

namespace Termex;

internal static class Program
{
    private static int Main(string[] args)
    {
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
                Console.Error.WriteLine("Usage: termex [--as text|md|cfg|csv] [file ... | directory]");
                return 2;
            }
            else paths.Add(args[i]);
        }
        if (editor != null && (paths.Count != 1 || Directory.Exists(paths[0]) || !new[] { "text", "md", "cfg", "csv" }.Contains(editor, StringComparer.OrdinalIgnoreCase)))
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
            using var workspace = new Workspace(app, [new MarkdownEditorFactory(), new ConfigEditorFactory(checks), new CsvEditorFactory(), new TextEditorFactory()], directory);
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
