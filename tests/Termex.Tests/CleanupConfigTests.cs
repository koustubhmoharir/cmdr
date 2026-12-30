using Cfgedit.Tui;
using Cleanup.Core.Config;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex.Tests;

/// <summary>
/// What termex does with the cleanup, which is a tab of smgr: no menu entry, a cleanup config is edited in the configuration editor, and a saved
/// workspace that names the cleanup editor restores.
/// </summary>
[Collection("Terminal GUI")]
public sealed class CleanupConfigTests
{
    private static readonly string Config = "{ \"$schema\": \"" + CleanupConfig.SchemaUri + "\", \"version\": 1 }";

    // An editor as the cleanup was, which keeps a view of its own, so that a workspace can be saved with its id.
    private sealed class OldFactory : IEditorFactory
    {
        public string Id => "cleanup";
        public string Name => "Clean up disk";
        public bool Matches(string path) => false;
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation) => new OldSession(path);
    }

    private sealed class OldSession(string path) : IEditorSession, IEditorViewState
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty => false;
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
        public string CaptureViewState() => "{\"Version\":1,\"Scroll\":3}";
        public void RestoreViewState(string state) => throw new InvalidOperationException("The saved view is of another editor.");
    }

    [Fact]
    public void Clean_up_disk_is_not_in_the_Alt_T_menu_with_a_settings_folder() => Run(MenuSteps);

    private static IEnumerable<bool> MenuSteps(IApplication app, Workspace workspace, string root)
    {
        var rows = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
        Assert.Contains(rows, row => row.Contains("Find and recent files", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.Contains("Clean up disk", StringComparison.Ordinal));
        yield return true;
    }

    [Fact]
    public void A_config_with_the_cleanup_schema_opens_in_the_configuration_editor() => Run(OpenSteps);

    private static IEnumerable<bool> OpenSteps(IApplication app, Workspace workspace, string root)
    {
        string config = Path.Combine(root, "cleanup-copy.json");
        File.WriteAllText(config, Config);
        Assert.True(workspace.Open(config));
        yield return true;
        Assert.Equal("ConfigEditorSession", workspace.Active!.GetType().Name);
    }

    [Fact]
    public void A_workspace_that_names_the_cleanup_editor_restores_without_an_error()
    {
        string root = Directory.CreateTempSubdirectory("termex-cleanup-").FullName;
        try
        {
            string config = Path.Combine(root, "cleanup-copy.json"), never = Path.Combine(root, "cleanup.json");
            string store = Path.Combine(root, "data");
            File.WriteAllText(config, Config);

            RunSaved(root, store, [new OldFactory()], SaveSteps);
            RunSaved(root, store, [new ConfigEditorFactory([new CleanupConfigCheck()]), new TextEditorFactory()], RestoreSteps);

            IEnumerable<bool> SaveSteps(IApplication app, Workspace workspace)
            {
                // The default configuration is one that was never written.
                Assert.True(workspace.Open(never, "cleanup", newFile: true));
                Assert.True(workspace.Open(config, "cleanup"));
                workspace.Quit();
                yield break;
            }

            IEnumerable<bool> RestoreSteps(IApplication app, Workspace workspace)
            {
                yield return true;
                IEditorSession session = Assert.Single(workspace.Sessions);
                Assert.Equal(config, session.Path);
                Assert.Equal("ConfigEditorSession", session.GetType().Name);
                Assert.Same(session, workspace.Active);
                app.LayoutAndDraw();
                Assert.DoesNotContain(Enumerable.Range(0, app.Screen.Height), row => UiScenario.Row(app, row).Contains("Could not restore", StringComparison.Ordinal));
                Assert.False(File.Exists(never));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // Runs the steps of a workspace that keeps itself in the store.
    private static void RunSaved(string root, string store, IEditorFactory[] factories, Func<IApplication, Workspace, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        using var workspace = new Workspace(app, factories, root, RecentFiles.Load(Path.Combine(root, "recent.json")));
        string? error = null;
        workspace.ReportError = message => error = message;
        workspace.WriteRaw = _ => { };
        using var database = WorkspaceStore.Open(null, store);
        using var writer = new WorkspaceWriter(database);
        UiScenario.Run(app, workspace, Start);
        Assert.Null(error);

        IEnumerable<bool> Start()
        {
            workspace.EnableSession(writer, database.Load(), "test");
            foreach (bool tick in steps(app, workspace)) yield return tick;
        }
    }

    private static void Run(Func<IApplication, Workspace, string, IEnumerable<bool>> steps)
    {
        string root = Directory.CreateTempSubdirectory("termex-cleanup-").FullName;
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            IEditorFactory[] factories = [new ConfigEditorFactory([new CleanupConfigCheck()]), new TextEditorFactory()];
            using var workspace = new Workspace(app, factories, root, RecentFiles.Load(Path.Combine(root, "settings", "recent.json")));
            UiScenario.Run(app, workspace, () => steps(app, workspace, root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
