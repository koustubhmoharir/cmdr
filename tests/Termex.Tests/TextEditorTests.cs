using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Termex;

namespace Termex.Tests;

public sealed class TextEditorTests
{
    [Fact]
    public void Mounted_editor_round_trips_mixed_endings_and_undo_clears_dirty()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "one\r\ntwo\nthree\rfour");
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            Exception? error = null;
            app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
            {
                try
                {
                    Assert.True(workspace.Open(path));
                    var session = Assert.IsType<TextEditorSession>(workspace.Active);
                    var view = Assert.IsType<TextEditorView>(session.View);
                    Assert.Equal("one\r\ntwo\nthree\rfour", view.Area.Text);
                    var search = view.SubViews.OfType<SearchBar>().Single();
                    app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
                    Assert.True(search.Visible);
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    Assert.False(search.Visible);
                    view.Area.CaretOffset = view.Area.Text.Length;
                    app.Keyboard.RaiseKeyDownEvent(Key.X);
                    Assert.True(session.IsDirty);
                    app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
                    Assert.False(session.IsDirty);
                    bool saved = false;
                    session.Save(ok => saved = ok);
                    Assert.True(saved);
                    Assert.Equal("one\r\ntwo\nthree\rfour", File.ReadAllText(path));
                }
                catch (Exception ex) { error = ex; }
                finally { app.RequestStop(workspace); }
                return false;
            });
            app.Run(workspace);
            if (error is not null) throw error;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Rejects_invalid_binary_and_oversized_files()
    {
        string path = Path.GetTempFileName();
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetDirectoryName(path)!, null);
            var factory = new TextEditorFactory();
            File.WriteAllBytes(path, [0xff]);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, false));
            File.WriteAllBytes(path, [0]);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, false));
            using (var stream = File.OpenWrite(path)) stream.SetLength(TextEditorFactory.MaxBytes + 1L);
            Assert.Throws<IOException>(() => factory.Open(workspace, path, false));
        }
        finally { File.Delete(path); }
    }
}
