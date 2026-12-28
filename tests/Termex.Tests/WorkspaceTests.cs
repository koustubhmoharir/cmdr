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
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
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
        public string? SavedTo { get; set; }
        public string SavePath => SavedTo ?? path;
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
                var menu = workspace.SubViews.OfType<DropDownTitle>().Single();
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

    // The text of a screen row, as the driver holds it after a layout and draw.
    private static string Row(IApplication app, int row)
    {
        app.LayoutAndDraw();
        return string.Concat(Enumerable.Range(0, app.Screen.Width).Select(c => app.Driver!.Contents![row, c].Grapheme));
    }

    // Runs the workspace with a callback after it started, and rethrows what the callback threw.
    private static void RunWith(IApplication app, Workspace workspace, Action body)
    {
        Exception? error = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
            finally { app.RequestStop(workspace); }
            return false;
        });
        app.Run(workspace);
        if (error != null) throw error;
    }

    [Fact]
    public void The_workspace_has_no_frame_and_the_dropdown_title_and_tab_bar_start_the_first_row()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("one.test"));
            Assert.Equal(new System.Drawing.Size(80, 25), workspace.Viewport.Size);
            var menu = workspace.SubViews.OfType<DropDownTitle>().Single();
            var bar = workspace.SubViews.OfType<TabBar>().Single();
            Assert.Equal(0, menu.FrameToScreen().Y);
            Assert.Equal(0, menu.FrameToScreen().X);
            Assert.Equal(0, bar.FrameToScreen().Y);
            Assert.Equal(menu.FrameToScreen().Right, bar.FrameToScreen().Left);
            Assert.StartsWith(" termex ▾ ┃", Row(app, 0));

            // The rule is the second row, the whole width, and the active editor starts under it.
            Assert.Equal(new string('─', 80), Row(app, 1));
            Assert.Equal(1, workspace.SubViews.OfType<TabRule>().Single().FrameToScreen().Y);
            Assert.Equal(2, workspace.Active!.View.FrameToScreen().Y);
        });
    }

    [Fact]
    public void Closing_a_dirty_tab_asks_about_the_file_that_Save_writes_not_the_tab_path()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(200, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("doc.test"));
            Session session = factory.Opened[0];
            session.IsDirty = true;
            session.SavedTo = "edited.test";
            string? question = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnableView is not Dialog dialog)
                {
                    return true;
                }

                question = string.Join("\n", Enumerable.Range(0, 25).Select(row => Row(app, row)));
                dialog.Buttons.Single(button => button.Text.Replace("_", string.Empty) == "Cancel").InvokeCommand(Command.Accept);
                return false;
            });

            workspace.Close(session);

            Assert.NotNull(question);
            Assert.Contains("edited.test", question, StringComparison.Ordinal);
            Assert.Contains("Save changes?", question, StringComparison.Ordinal);
            Assert.Single(workspace.Sessions);
            Assert.Null(session.PendingSave);
        });
    }

    [Fact]
    public void Close_progress_is_shown_on_the_last_row_until_escape_and_the_title_is_unchanged()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(200, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("save.test"));
            string title = workspace.Title;
            factory.Opened[0].IsDirty = true;
            workspace.ClosePrompt = _ => 0;
            workspace.Close(factory.Opened[0]);
            Assert.NotNull(factory.Opened[0].PendingSave);
            Assert.Equal(title, workspace.Title);
            Assert.Contains("Saving", Row(app, 24));
            Assert.Contains("Esc cancels close", Row(app, 24));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            Assert.DoesNotContain("Saving", Row(app, 24));
            Assert.Equal(title, workspace.Title);
            Assert.Single(workspace.Sessions);
        });
    }

    [Fact]
    public void File_path_items_open_the_tab_menu_first_copy_for_that_tab_without_selecting_it_and_the_message_clears_on_a_key()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        var written = new List<string>();
        workspace.WriteRaw = written.Add;
        int stage = 0;
        var items = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (stage == 1 && app.TopRunnableView is CommandPaletteDialog)
            {
                stage = 2;
                items.AddRange(Enumerable.Range(0, 25).Select(r => Row(app, r)));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            }
            return stage < 2;
        });
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("first.test"));
            Assert.True(workspace.Open("second.test"));
            Assert.Same(factory.Opened[1], workspace.Active);
            var bar = workspace.SubViews.OfType<TabBar>().Single();
            stage = 1;
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new System.Drawing.Point(Row(app, 0).IndexOf("first.test", StringComparison.Ordinal) + 1, 0) });
            Assert.Equal(2, stage);

            // The Copy items are the first group, directly above the close commands.
            int copy = items.FindIndex(item => item.Contains("Copy name"));
            int close = items.FindIndex(item => item.Contains("Close others"));
            Assert.InRange(copy, 0, close - 1);
            Assert.DoesNotContain(items, item => item.Contains("Copy file path"));
            Assert.Same(factory.Opened[1], workspace.Active);
            Assert.Single(written);
            Assert.StartsWith("Copied ", Row(app, 24).TrimStart());
            Assert.Contains("first.test", Row(app, 24));
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            Assert.DoesNotContain("Copied", Row(app, 24));
        });
    }

    [Fact]
    public void Copy_file_path_of_the_menu_opens_only_the_copy_items_for_the_active_tab_and_a_close_progress_message_is_not_cleared_by_a_key()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        var factory = new Factory();
        using var workspace = new Workspace(app, [factory], Directory.GetCurrentDirectory(), null);
        var written = new List<string>();
        workspace.WriteRaw = written.Add;
        var items = new List<string>();
        bool opened = false;
        bool menu = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened || app.TopRunnableView is not CommandPaletteDialog) return true;
            if (!menu)
            {
                // The workspace menu: its Copy file path… is chosen, which opens the file path menu.
                menu = true;
                foreach (char c in "Copy file") app.Keyboard.RaiseKeyDownEvent((Key)c);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                return true;
            }
            opened = true;
            items.AddRange(Enumerable.Range(0, 25).Select(r => Row(app, r)));
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        RunWith(app, workspace, () =>
        {
            Assert.True(workspace.Open("first.test"));
            Assert.True(workspace.Open("second.test"));
            app.Keyboard.RaiseKeyDownEvent(Key.F1.WithShift);
            Assert.False(menu);
            app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
            Assert.True(opened);
            Assert.DoesNotContain(items, item => item.Contains("Close"));
            Assert.Contains(items, item => item.Contains("Copy name"));
            Assert.Single(written);
            Assert.Contains("Copied", Row(app, 24));

            // A close in progress shows its message, which the next key does not clear.
            factory.Opened[1].IsDirty = true;
            workspace.ClosePrompt = _ => 0;
            workspace.Close(factory.Opened[1]);
            Assert.Contains("Saving", Row(app, 24));
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            Assert.Contains("Saving", Row(app, 24));
        });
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
