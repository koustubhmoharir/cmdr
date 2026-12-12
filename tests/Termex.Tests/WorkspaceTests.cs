using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class WorkspaceTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, bool create)
        {
            var session = new Session(path);
            Opened.Add(session);
            return session;
        }
    }

    private sealed class Session(string path) : IEditorSession, IEditorNavigation
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty { get; set; }
        public bool IsBusy { get; set; }
        public long Revision { get; set; }
        public string? LossWarning => null;
        public event Action? Changed;
        public Action<bool>? PendingSave;
        public bool Disposed;
        public string Position = "initial";
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => PendingSave = completed;
        public void Dispose() { Disposed = true; View.Dispose(); }
        public Action CapturePosition() { string value = Position; return () => Position = value; }
        public void GoToFragment(string fragment) => Position = fragment;
        public void Notify() => Changed?.Invoke();
    }

    [Fact]
    public void Mounted_key_dispatch_switches_tabs_and_keeps_focus_in_editor()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        Exception? error = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            try
            {
                Assert.True(workspace.Open("one.test"));
                Assert.True(workspace.Open("two.test"));
                app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
                Assert.Same(factory.Opened[0], workspace.Active);
                Assert.True(factory.Opened[0].View.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
                Assert.Same(factory.Opened[1], workspace.Active);
            }
            catch (Exception ex) { error = ex; }
            finally { app.RequestStop(workspace); }
            return false;
        });
        app.Run(workspace);
        if (error != null) throw error;
    }

    [Fact]
    public void Mounted_menu_cancel_restores_editor_focus_and_does_not_quit()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        Exception? error = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            try
            {
                Assert.True(workspace.Open("menu.test"));
                var menu = workspace.SubViews.OfType<Button>().Single();
                var bar = workspace.SubViews.OfType<TabBar>().Single();
                Assert.True(menu.FrameToScreen().Right <= bar.FrameToScreen().Left);
                bool paletteOpened = false;
                app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
                {
                    paletteOpened = app.TopRunnableView != workspace;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    return false;
                });
                var point = menu.ViewportToScreen(new System.Drawing.Point(1, 0));
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
                Assert.True(paletteOpened);
                Assert.Same(workspace, app.TopRunnableView);
                Assert.Same(factory.Opened[0], workspace.Active);
                Assert.True(factory.Opened[0].View.HasFocus);
                Assert.False(factory.Opened[0].Disposed);
            }
            catch (Exception ex) { error = ex; }
            finally { app.RequestStop(workspace); }
            return false;
        });
        app.Run(workspace);
        if (error != null) throw error;
    }

    [Fact]
    public void Close_all_keeps_discarded_buffers_when_a_later_save_cancels()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        workspace.Open("first.test");
        workspace.Open("second.test");
        factory.Opened.ForEach(s => s.IsDirty = true);
        int prompt = 0;
        workspace.ClosePrompt = _ => prompt++ == 0 ? 1 : 0;
        workspace.Quit();
        Assert.NotNull(factory.Opened[1].PendingSave);
        Assert.All(factory.Opened, s => Assert.False(s.Disposed));
        factory.Opened[1].PendingSave!(false);
        Assert.Equal(2, workspace.Sessions.Count);
        Assert.All(factory.Opened, s => Assert.False(s.Disposed));
    }

    [Fact]
    public void Navigation_back_and_forward_restore_positions()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        workspace.Open("first.test");
        workspace.Navigate("second.test", "target");
        workspace.History(false);
        Assert.Same(factory.Opened[0], workspace.Active);
        workspace.History(true);
        Assert.Same(factory.Opened[1], workspace.Active);
        Assert.Equal("target", factory.Opened[1].Position);
    }
    [Fact]
    public void Close_rechecks_discarded_revision_after_an_async_save()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        workspace.Open("revision-first.test");
        workspace.Open("revision-second.test");
        factory.Opened.ForEach(s => s.IsDirty = true);
        int prompt = 0;
        workspace.ClosePrompt = _ => prompt++ == 0 ? 1 : 0;
        workspace.Quit();
        factory.Opened[0].Revision++;
        factory.Opened[1].IsDirty = false;
        factory.Opened[1].PendingSave!(true);
        Assert.Equal(2, workspace.Sessions.Count);
        Assert.All(factory.Opened, s => Assert.False(s.Disposed));
        Assert.Same(factory.Opened[0], workspace.Active);
    }

    [Fact]
    public void Symbolic_alias_and_missing_original_do_not_create_another_tab()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(folder);
        try
        {
            string file = System.IO.Path.Combine(folder, "a.test");
            string link = System.IO.Path.Combine(folder, "link.test");
            File.WriteAllText(file, "a");
            File.CreateSymbolicLink(link, file);
            using IApplication app = Application.Create();
            app.Init("ansi");
            var factory = new Factory();
            using var workspace = new Workspace(app, [factory], folder, null);
            Assert.True(workspace.Open(file));
            Assert.True(workspace.Open(link));
            File.Delete(file);
            Assert.True(workspace.Open(file));
            Assert.Single(workspace.Sessions);
        }
        finally { Directory.Delete(folder, true); }
    }

}
