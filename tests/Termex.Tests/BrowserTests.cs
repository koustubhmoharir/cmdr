using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

public sealed class BrowserTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public IEditorSession Open(IEditorHost host, string path, bool create) => new Session(path);
    }
    private sealed class Session(string path) : IEditorSession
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
    }
    [Fact]
    public void Mounted_browser_fills_screen_opens_menu_and_returns_to_editor_with_state()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-browser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string file = System.IO.Path.Combine(root, "document.txt");
        File.WriteAllText(file, "test");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new Factory()], root, null);
            Exception? error = null;
            int stage = 0, ticks = 0;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                try
                {
                    if (++ticks > 250) throw new TimeoutException($"Browser stage {stage} timed out");
                    if (stage == 0 && app.TopRunnableView == workspace)
                    {
                        Assert.True(workspace.Open(file));
                        stage = 1;
                        app.AddTimeout(TimeSpan.FromMilliseconds(20), () => { workspace.Browse(); return false; });
                    }
                    else if (stage == 1 && app.TopRunnableView is OpenDialog dialog)
                    {
                        // The browser has no frame, so its title is the terminal title: the application's name, whatever documents are open.
                        Assert.Equal("termex", dialog.Title);
                        Assert.Equal(80, dialog.Frame.Width);
                        Assert.Equal(25, dialog.Frame.Height);
                        Assert.Equal(80, dialog.Viewport.Width);
                        // The button row is the dialog's padding below the content, so it is the only part of the screen the viewport leaves out.
                        Assert.Equal(Thickness.Empty, dialog.Border.Thickness);
                        Assert.Equal(Thickness.Empty, dialog.Margin.Thickness);
                        Assert.Equal(25 - dialog.Padding.Thickness.Bottom, dialog.Viewport.Height);
                        dialog.RevealBrowserFile(file);
                        app.Keyboard.RaiseKeyDownEvent(Key.F10);
                        Assert.True(app.Popovers?.GetActivePopover()?.Visible);
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                        stage = 2;
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    }
                    else if (stage == 2 && app.TopRunnableView == workspace)
                    {
                        Assert.True(workspace.Active!.View.HasFocus);
                        Assert.Equal($"{file} — Test", workspace.Title);
                        stage = 3;
                        app.AddTimeout(TimeSpan.FromMilliseconds(20), () => { workspace.Browse(); return false; });
                    }
                    else if (stage == 3 && app.TopRunnableView is OpenDialog reopened)
                    {
                        Assert.Equal(file, reopened.BrowserSelectedPath);
                        stage = 4;
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    }
                    else if (stage == 4 && app.TopRunnableView == workspace)
                    {
                        Assert.True(workspace.Active!.View.HasFocus);
                        app.RequestStop(workspace);
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    error = ex;
                    if (app.TopRunnable is { } top) app.RequestStop(top);
                    app.RequestStop(workspace);
                    return false;
                }
                return true;
            });
            app.Run(workspace);
            if (error is not null) throw error;
            Assert.Equal(4, stage);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Guard_rejects_open_files_and_their_parents_but_not_siblings()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(System.IO.Path.Combine(root, "child"));
        string file = System.IO.Path.Combine(root, "child", "document.txt");
        File.WriteAllText(file, "test");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new Factory()], root, null);
            Assert.True(workspace.Open(file));
            Assert.Contains(file, workspace.GuardFileOperation("delete", file));
            Assert.Contains(file, workspace.GuardFileOperation("rename", root));
            Assert.Null(workspace.GuardFileOperation("delete", System.IO.Path.Combine(root, "other")));
            if (!OperatingSystem.IsWindows())
            {
                string alias = System.IO.Path.Combine(root, "alias");
                Directory.CreateSymbolicLink(alias, System.IO.Path.Combine(root, "child"));
                Assert.Contains(file, workspace.GuardFileOperation("delete", alias));
            }
            File.Delete(file);
            Assert.Contains(file, workspace.GuardFileOperation("delete", file));
        }
        finally { Directory.Delete(root, true); }
    }
}
