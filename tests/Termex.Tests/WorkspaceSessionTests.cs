using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class WorkspaceSessionTests
{
    private sealed class Factory(string id) : IEditorFactory
    {
        public string Id => id;
        public string Name => id;
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(path, creation);
            Opened.Add(session);
            return session;
        }
    }

    private sealed class Session(string path, FileCreation creation) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public FileCreation Creation => creation;
        public bool IsDirty { get; set; }
        public bool IsBusy => false;
        public long Revision => 0;
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public void Dispose() => View.Dispose();
    }

    private sealed class Context(IApplication app, Workspace workspace, Factory first, Factory second, string root, WorkspaceStore database)
    {
        public IApplication App => app;
        public Workspace Workspace => workspace;
        public Factory First => first;
        public Factory Second => second;
        public string Root => root;
        public WorkspaceStore Database => database;
        public BrowserView Shown => Workspace.Browsers.Single(b => b.Visible);
        public void Press(Key key) => App.Keyboard.RaiseKeyDownEvent(key);
    }

    private static void Run(string root, string store, RecentFiles recent, Func<Context, IEnumerable<bool>> steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        var first = new Factory("first");
        var second = new Factory("second");
        using var workspace = new Workspace(app, [first, second], root, recent);
        workspace.ReportError = _ => { };
        workspace.WriteRaw = _ => { };
        using var database = WorkspaceStore.Open(null, store);
        using var writer = new WorkspaceWriter(database);
        var context = new Context(app, workspace, first, second, root, database);
        UiScenario.Run(app, workspace, Start);
        IEnumerable<bool> Start()
        {
            workspace.EnableSession(writer, database.Load(), "test");
            foreach (bool tick in steps(context)) yield return tick;
        }
    }

    private static IEnumerable<bool> Loaded(BrowserView browser, string folder) =>
        UiScenario.Until(() => !browser.List.IsLoading && browser.List.Folder == folder, "The browser folder");

    [Fact]
    public void Round_trip_restores_editors_and_promoted_browser_and_closing_a_restored_tab()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string a = Path.Combine(root, "a.txt"), b = Path.Combine(root, "b.txt");
            string store = Path.Combine(root, "data");
            File.WriteAllText(a, "a");
            File.WriteAllText(b, "b");
            var recent = RecentFiles.Load(Path.Combine(root, "recent.json"));
            Run(root, store, recent, Save);
            string[] order = recent.Files.ToArray();
            Run(root, store, recent, RestoreAndClose);
            Assert.Equal(order, recent.Files);
            Run(root, store, recent, RestoreAgain);

            IEnumerable<bool> Save(Context c)
            {
                c.Workspace.Browse();
                foreach (bool tick in Loaded(c.Shown, root)) yield return tick;
                Assert.True(((IBrowserHost)c.Workspace).OpenFile(a));
                c.Press(Key.O.WithCtrl);
                c.Press(Key.T.WithCtrl);
                Assert.Null(c.Workspace.TemporaryBrowser);
                Assert.Equal(2, c.Workspace.Browsers.Count);
                ReadingPreferences.For(c.App).ToggleWrap();
                ReadingPreferences.For(c.App).ReadingWidth = 80;
                Assert.True(c.Workspace.Open(b, "second"));
                Assert.True(c.Workspace.Open(a));
                c.Workspace.Quit();
            }
            IEnumerable<bool> RestoreAndClose(Context c)
            {
                Assert.Single(c.First.Opened);
                Assert.Single(c.Second.Opened);
                Assert.Equal(a, c.First.Opened[0].Path);
                Assert.Equal(b, c.Second.Opened[0].Path);
                Assert.False(ReadingPreferences.For(c.App).Wrap);
                Assert.Equal(80, ReadingPreferences.For(c.App).ReadingWidth);
                Assert.Same(c.First.Opened[0], c.Workspace.Active);
                c.Press(Key.PageDown.WithCtrl);
                Assert.Same(c.Second.Opened[0], c.Workspace.Active);
                c.Press(Key.PageUp.WithCtrl);
                c.Press(Key.O.WithCtrl);
                Assert.Equal(2, c.Workspace.Browsers.Count);
                Assert.NotNull(c.Workspace.TemporaryBrowser);
                c.Press(Key.Esc);
                Assert.Same(c.First.Opened[0], c.Workspace.Active);
                int column = UiScenario.Row(c.App, 0).IndexOf("b.txt", StringComparison.Ordinal);
                Assert.True(column >= 0);
                c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.MiddleButtonClicked, ScreenPosition = new(column + 1, 0) });
                c.Workspace.Quit();
                yield break;
            }
            IEnumerable<bool> RestoreAgain(Context c)
            {
                Assert.Single(c.First.Opened);
                Assert.Empty(c.Second.Opened);
                yield break;
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Hidden_text_editor_keeps_position_across_restarts_but_not_after_close()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "long.txt"), store = Path.Combine(root, "data");
            File.WriteAllText(file, string.Join("\n", Enumerable.Repeat(new string('x', 120), 80)));
            var recent = RecentFiles.Load(Path.Combine(root, "recent.json"));
            RunText(Save);
            RunText(QuitHidden);
            RunText(RestoreAndClose);

            void RunText(Func<IApplication, Workspace, TextEditorFactory, IEnumerable<bool>> steps)
            {
                using IApplication app = Application.Create();
                app.Init("ansi");
                app.Driver!.SetScreenSize(100, 25);
                var factory = new TextEditorFactory();
                using var workspace = new Workspace(app, [factory], root, recent);
                workspace.ReportError = _ => { };
                workspace.WriteRaw = _ => { };
                using var database = WorkspaceStore.Open(null, store);
                using var writer = new WorkspaceWriter(database);
                UiScenario.Run(app, workspace, Start);
                IEnumerable<bool> Start()
                {
                    workspace.EnableSession(writer, database.Load(), "test");
                    foreach (bool tick in steps(app, workspace, factory)) yield return tick;
                }
            }

            IEnumerable<bool> Save(IApplication app, Workspace workspace, TextEditorFactory factory)
            {
                Assert.True(workspace.Open(file));
                var editor = Assert.IsType<TextEditorSession>(workspace.Active);
                app.LayoutAndDraw();
                if (editor.Editor.Area.WordWrap) app.Keyboard.RaiseKeyDownEvent(Key.W.WithAlt);
                editor.GoToLine(35, 45);
                editor.Editor.Area.Viewport = editor.Editor.Area.Viewport with { X = 10, Y = 20 };
                Assert.True(factory.Display.LineNumbers);
                app.Keyboard.RaiseKeyDownEvent(TextEditorView.LineNumbersKey);
                Assert.False(factory.Display.LineNumbers);
                app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
                Assert.NotNull(workspace.TemporaryBrowser);
                workspace.Quit();
                yield break;
            }
            IEnumerable<bool> QuitHidden(IApplication app, Workspace workspace, TextEditorFactory factory)
            {
                Assert.Null(workspace.TemporaryBrowser);
                Assert.IsType<TextEditorSession>(workspace.Active);
                workspace.Quit();
                yield break;
            }
            IEnumerable<bool> RestoreAndClose(IApplication app, Workspace workspace, TextEditorFactory factory)
            {
                Assert.Null(workspace.TemporaryBrowser);
                var editor = Assert.IsType<TextEditorSession>(workspace.Active);
                foreach (bool tick in UiScenario.Until(() => editor.Editor.Area.Viewport.Y == 20, "Restored scroll")) yield return tick;
                var area = editor.Editor.Area;
                var position = area.Document!.GetLocation(area.CaretOffset);
                Assert.Equal(35, position.Line);
                Assert.Equal(46, position.Column);
                Assert.Equal(10, area.Viewport.X);
                Assert.False(factory.Display.LineNumbers);
                workspace.Close(editor);
                Assert.True(workspace.Open(file));
                var reopened = Assert.IsType<TextEditorSession>(workspace.Active);
                app.LayoutAndDraw();
                Assert.Equal(0, reopened.Editor.Area.CaretOffset);
                Assert.Equal(0, reopened.Editor.Area.Viewport.X);
                Assert.Equal(0, reopened.Editor.Area.Viewport.Y);
                workspace.Quit();
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_language_chosen_for_the_file_of_a_hidden_editor_is_saved_with_the_workspace()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "a.txt"), store = Path.Combine(root, "data");
            File.WriteAllText(file, "x");
            var recent = RecentFiles.Load(Path.Combine(root, "recent.json"));
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(100, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], root, recent);
            workspace.ReportError = _ => { };
            workspace.WriteRaw = _ => { };
            using var database = WorkspaceStore.Open(null, store);
            using var writer = new WorkspaceWriter(database);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.EnableSession(writer, database.Load(), "test");
                Assert.True(workspace.Open(file));
                app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
                workspace.Browse();
                yield return true;

                // As a preview of the file in the browser would.
                SyntaxChoices.For(app).Choose(file, true, "json");
                foreach (bool tick in UiScenario.Until(
                    () => database.Load()?.Tabs.Any(tab => tab.State?.Contains("\"Language\":\"json\"") == true) == true, "The saved language")) yield return tick;
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Split_browser_restores_both_folders_and_active_pane()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string child = Path.Combine(root, "child"), store = Path.Combine(root, "data");
            Directory.CreateDirectory(child);
            File.WriteAllText(Path.Combine(child, "one.txt"), "one");
            File.WriteAllText(Path.Combine(child, "two.txt"), "two");
            var recent = RecentFiles.Load(Path.Combine(root, "recent.json"));
            Run(root, store, recent, Save);
            Run(root, store, recent, Restore);
            IEnumerable<bool> Save(Context c)
            {
                c.Workspace.Browse();
                BrowserView browser = c.Shown;
                foreach (bool tick in Loaded(browser, root)) yield return tick;
                c.Press(Key.F6);
                foreach (bool tick in UiScenario.Until(() => browser.Other is not null, "The split")) yield return tick;
                browser.Active.List.Sort(FolderSortColumn.Name, false);
                browser.Active.List.Open(child, "one.txt");
                foreach (bool tick in Loaded(browser, child)) yield return tick;
                c.Workspace.Quit();
            }
            IEnumerable<bool> Restore(Context c)
            {
                BrowserView browser = c.Shown;
                foreach (bool tick in Loaded(browser, child)) yield return tick;
                Assert.NotNull(browser.Other);
                Assert.Equal(child, browser.Active.List.Folder);
                Assert.Equal(root, browser.Other!.List.Folder);
                Assert.Equal("one.txt", browser.Active.List.Current?.Name);
                Assert.False(browser.Active.List.SortAscending);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Opening_a_document_is_saved_before_quit()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "live.txt");
            File.WriteAllText(file, "live");
            Run(root, Path.Combine(root, "data"), RecentFiles.Load(Path.Combine(root, "recent.json")), Steps);
            IEnumerable<bool> Steps(Context c)
            {
                Assert.True(c.Workspace.Open(file));
                foreach (bool tick in UiScenario.Until(() => c.Database.Load()?.Tabs.Any(t => t.Path == file) == true, "The live workspace save")) yield return tick;
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Missing_document_is_not_created_when_restoring()
    {
        using var trash = new TestHomeTrash();
        string root = Path.Combine(Path.GetTempPath(), $"termex-session-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "gone.txt"), store = Path.Combine(root, "data");
            File.WriteAllText(file, "a");
            var recent = RecentFiles.Load(Path.Combine(root, "recent.json"));
            Run(root, store, recent, Save);
            File.Delete(file);
            Run(root, store, recent, Restore);
            Assert.False(File.Exists(file));
            IEnumerable<bool> Save(Context c) { Assert.True(c.Workspace.Open(file)); c.Workspace.Quit(); yield break; }
            IEnumerable<bool> Restore(Context c)
            {
                Assert.Empty(c.First.Opened);
                Assert.Single(c.Workspace.Browsers);
                yield break;
            }
        }
        finally { Directory.Delete(root, true); }
    }
}
