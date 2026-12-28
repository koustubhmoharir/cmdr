using Cleanup.Core;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Cfgedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>
/// The cleanup tab in termex: the Alt+T menu entry, the settings folder's <c>cleanup.json</c>, the second use that selects the tab, the schema that
/// opens the tab, and a close while a deletion runs. The checks run on a temporary system, whose home, temporary and process folders are made by the
/// test, so only the test's own folder is ever deleted.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CleanupTabTests
{
    [Fact]
    public void Clean_up_disk_is_in_the_Alt_T_menu_after_find_and_recent_files_when_there_is_a_settings_folder()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            List<string> rows = PaletteRows(c.App);
            int find = rows.FindIndex(row => row.Contains("Find and recent files", StringComparison.Ordinal));
            int clean = rows.FindIndex(row => row.Contains("Clean up disk", StringComparison.Ordinal));
            Assert.True(find >= 0);
            Assert.True(clean > find);
            yield return true;
        }
    }

    [Fact]
    public void Clean_up_disk_is_not_in_the_menu_without_a_settings_folder()
    {
        using Context c = Run(Steps, withStore: false);

        IEnumerable<bool> Steps(Context c)
        {
            List<string> rows = PaletteRows(c.App);
            Assert.Contains(rows, row => row.Contains("Find and recent files", StringComparison.Ordinal));
            Assert.DoesNotContain(rows, row => row.Contains("Clean up disk", StringComparison.Ordinal));
            yield return true;
        }
    }

    [Fact]
    public void Clean_up_disk_opens_cleanup_json_in_the_settings_folder_with_no_question_and_creates_neither_the_file_nor_a_record()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            string config = Path.Combine(c.Settings, CleanupConfig.FileName);
            c.Workspace.OpenCleanup();
            yield return true;

            CleanupSession session = Tab(c);
            Assert.Equal(Path.GetFullPath(config), session.Path);
            Assert.True(Directory.Exists(c.Settings));
            Assert.False(File.Exists(config));
            Assert.Same(session, c.Workspace.Active);
            Assert.Single(c.Workspace.Sessions);
        }
    }

    [Fact]
    public void A_second_use_selects_the_cleanup_tab_that_was_shown_last()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.OpenCleanup();
            yield return true;
            CleanupSession session = Tab(c);
            string notes = Path.Combine(c.Root, "notes.txt");
            File.WriteAllText(notes, "text");
            Assert.True(c.Workspace.Open(notes));
            Assert.NotSame(session, c.Workspace.Active);

            c.Workspace.OpenCleanup();
            yield return true;

            Assert.Same(session, c.Workspace.Active);
            Assert.Equal(2, c.Workspace.Sessions.Count);
        }
    }

    [Fact]
    public void A_config_with_the_cleanup_schema_opens_in_the_cleanup_tab_and_Open_with_cfg_opens_it_in_the_configuration_editor()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            string text = "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 1 }";
            string config = Path.Combine(c.Root, "cleanup-copy.json");
            File.WriteAllText(config, text);
            Assert.True(c.Workspace.Open(config));
            yield return true;
            Assert.IsType<CleanupSession>(c.Workspace.Active);

            string other = Path.Combine(c.Root, "config-copy.json");
            File.WriteAllText(other, text);
            Assert.True(c.Workspace.Open(other, editor: "cfg"));
            yield return true;
            Assert.IsNotType<CleanupSession>(c.Workspace.Active);
        }
    }

    [Fact]
    public void The_cleanup_tab_is_one_of_the_open_files_of_the_workspace()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.OpenCleanup();
            yield return true;
            CleanupSession session = Tab(c);

            Assert.Contains(session.Path, ((IEditorHostFiles)c.Workspace).OpenFiles);
        }
    }

    [Fact]
    public void Closing_the_cleanup_tab_while_a_deletion_runs_asks_and_a_refusal_keeps_it_and_an_acceptance_stops_the_deletion_and_closes_it()
    {
        using Context c = Run(Steps);

        IEnumerable<bool> Steps(Context c)
        {
            string folder = Path.Combine(c.Temp, "go-build1");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "data"), new byte[100]);
            c.Workspace.OpenCleanup();
            CleanupSession session = Tab(c);
            foreach (bool tick in UiScenario.Until(() => session.State is ReadyState, "the check to end")) yield return tick;
            session.Ask = (owner, title, message, choices, chosen) => chosen(0);
            session.Tab.HandleKey(Key.Delete);
            Assert.True(session.IsDeleting);

            session.AskNow = (title, message, choices) => 1;
            c.Workspace.Close(session);
            Assert.Contains(session, c.Workspace.Sessions);

            session.AskNow = (title, message, choices) => 0;
            c.Workspace.Close(session);
            Assert.DoesNotContain(session, c.Workspace.Sessions);
        }
    }

    // The application and the workspace of a run, with the cleanup factory over a temporary system. The tabs are closed when the context is disposed.
    private sealed class Context : IDisposable
    {
        public required IApplication App { get; init; }

        public required Workspace Workspace { get; init; }

        /// <summary>The temporary folder of the run, which holds the system's home, temporary and process folders.</summary>
        public required string Root { get; init; }

        /// <summary>The settings folder, which holds <c>recent.json</c> and so the cleanup config. It is not made by the run.</summary>
        public required string Settings { get; init; }

        /// <summary>The temporary folder of the simulated system: the folder the categories look in.</summary>
        public string Temp => Path.Combine(Root, "tmp");

        public void Dispose()
        {
            Workspace.Dispose();
            App.Dispose();
            Directory.Delete(Root, recursive: true);
        }
    }

    // Runs the steps on the UI loop of a workspace with the cleanup and configuration factories, and returns the context once the loop has ended.
    private static Context Run(Func<Context, IEnumerable<bool>> steps, bool withStore = true)
    {
        string root = Directory.CreateTempSubdirectory("termex-cleanup-").FullName;
        string settings = Path.Combine(root, "settings");
        string home = Path.Combine(root, "home");
        string temp = Path.Combine(root, "tmp");
        string proc = Path.Combine(root, "proc");
        foreach (string folder in new[] { home, temp, proc })
        {
            Directory.CreateDirectory(folder);
        }

        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        // The clock is a day ahead, so that the files the test makes are idle: the categories leave out what changed within its idle time.
        Func<DateTime> clock = () => DateTime.UtcNow.AddDays(1);
        var cleanup = new CleanupEditorFactory(
            path => new CleanupEnvironment(new LinuxCleanupPlatform(home, temp, proc), clock, null, root, path) { GitCeiling = root },
            clock);
        IEditorFactory[] factories = [cleanup, new ConfigEditorFactory([new CleanupConfigCheck()]), new TextEditorFactory()];
        RecentFiles? recent = withStore ? RecentFiles.Load(Path.Combine(settings, "recent.json")) : null;
        var workspace = new Workspace(app, factories, root, recent);
        var context = new Context { App = app, Workspace = workspace, Root = root, Settings = settings };
        UiScenario.Run(app, workspace, () => steps(context));
        return context;
    }

    // The cleanup tab of the workspace: the one open tab that is a cleanup tab.
    private static CleanupSession Tab(Context c) => c.Workspace.Sessions.OfType<CleanupSession>().Single();

    // The rows of the command palette that the menu (Alt+T) shows, captured while it is open.
    private static List<string> PaletteRows(IApplication app)
    {
        var rows = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog)
            {
                return true;
            }

            rows.AddRange(Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
        return rows;
    }
}
