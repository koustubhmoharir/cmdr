using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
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
    public void A_file_taller_than_the_screen_opens_with_the_caret_and_the_view_at_the_top()
    {
        string text = string.Join("\n", Enumerable.Range(1, 40).Select(line => $"line {line}"));

        OpenInWorkspace(text, (_, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            Assert.Equal(0, view.Area.CaretOffset);
            Assert.Equal(0, view.Area.Viewport.Y);
            Assert.StartsWith("Ln 1, Col 1", StatusOf(view), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Ctrl_Z_right_after_opening_leaves_the_text_and_the_file_not_dirty()
    {
        string text = "one\ntwo\nthree";

        OpenInWorkspace(text, (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal(text, view.Area.Text);
            Assert.False(session.IsDirty);
        });
    }

    [Fact]
    public void Reload_keeps_the_caret_line_and_column_and_the_undo_history()
    {
        OpenInWorkspace("one\ntwo\nthree", (app, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = 5;
            app.Keyboard.RaiseKeyDownEvent(Key.X);
            Assert.Equal("one\ntxwo\nthree", view.Area.Text);

            view.Reload(SourceText.Create("one\nalpha\nbeta\ngamma", Encoding.UTF8, false));
            Assert.Equal("one\nalpha\nbeta\ngamma", view.Area.Text);
            Assert.Equal(6, view.Area.CaretOffset);
            Assert.StartsWith("Ln 2, Col 3", StatusOf(view), StringComparison.Ordinal);

            app.Keyboard.RaiseKeyDownEvent(Key.Z.WithCtrl);
            Assert.Equal("one\ntxwo\nthree", view.Area.Text);
        });
    }

    [Fact]
    public void Reload_clamps_the_caret_to_a_shorter_file()
    {
        OpenInWorkspace("one\ntwo!\nthree", (_, session) =>
        {
            var view = Assert.IsType<TextEditorView>(session.View);
            view.Area.CaretOffset = 7;
            Assert.StartsWith("Ln 2, Col 4", StatusOf(view), StringComparison.Ordinal);

            view.Reload(SourceText.Create("one\nxy\nzzz", Encoding.UTF8, false));
            Assert.Equal(6, view.Area.CaretOffset);
            Assert.StartsWith("Ln 2, Col 3", StatusOf(view), StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData(".cs", "class A { }", "C#")]
    [InlineData(".yaml", "a: 1", "Yaml")]
    [InlineData("", "#!/usr/bin/env bash\necho", "Shell")]
    [InlineData(".txt", "plain", null)]
    public void The_text_is_highlighted_by_the_file_name_or_the_shebang(string extension, string text, string? expected)
    {
        OpenInWorkspace(
            text,
            (_, session) => Assert.Equal(expected, Assert.IsType<TextEditorView>(session.View).Area.HighlightingDefinition?.Name),
            extension);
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

    /// <summary>Opens a temporary text file in a workspace, and runs the steps on the application's loop with its session.</summary>
    /// <param name="text">The text of the file.</param>
    /// <param name="steps">The steps, which receive the application and the opened session.</param>
    /// <param name="extension">The extension of the file, with its dot.</param>
    private static void OpenInWorkspace(string text, Action<IApplication, TextEditorSession> steps, string extension = ".txt")
    {
        string path = Path.Combine(Path.GetTempPath(), $"termex-text-{Guid.NewGuid():N}{extension}");
        try
        {
            File.WriteAllText(path, text);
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
                    steps(app, Assert.IsType<TextEditorSession>(workspace.Active));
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

    /// <summary>The text of the status line, which starts with the caret's line and column.</summary>
    private static string StatusOf(TextEditorView view) =>
        view.SubViews.OfType<Label>().Single(label => label.Text.StartsWith("Ln ", StringComparison.Ordinal)).Text;
}
