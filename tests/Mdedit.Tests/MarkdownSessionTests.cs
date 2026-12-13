using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Mdedit.Tests;

public sealed class MarkdownSessionTests
{
    [Fact]
    public void Mounted_sessions_preserve_edits_and_delegate_links_and_history()
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        string first = System.IO.Path.Combine(directory, "first.md");
        string second = System.IO.Path.Combine(directory, "second.md");
        File.WriteAllText(first, "# First\n\n[second](second.md#part)\n");
        File.WriteAllText(second, "# Part\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);
            var host = new Host(app);
            var factory = new MarkdownEditorFactory();
            using IEditorSession a = factory.Open(host, first, false)!;
            using IEditorSession b = factory.Open(host, second, false)!;
            var window = new Window { BorderStyle = LineStyle.None };
            window.Add(a.View, b.View);
            b.View.Visible = false;
            var editor = (MainWindow)a.View;
            TerminalHarness.RunWindow(app, window, 80, 20,
                () => { a.Activate(); Assert.True(editor.InReadMode); editor.NewKeyDownEvent(Key.X); Assert.False(a.IsDirty); editor.Editor.Buffer.Insert(0, "Intro\n\n"); Assert.True(a.IsDirty); },
                () => { a.Deactivate(); a.View.Visible = false; b.View.Visible = true; b.Activate(); },
                () => { b.Deactivate(); b.View.Visible = false; a.View.Visible = true; a.Activate(); Assert.True(a.IsDirty); },
                () => { editor.View.PlaceCaret("# First\n\n[second](second.md#part)\n".IndexOf("second", StringComparison.Ordinal), null); editor.NewKeyDownEvent(Key.Enter); Assert.Equal((second, "part"), host.Target); },
                () => { editor.NewKeyDownEvent(Key.CursorLeft.WithAlt); Assert.False(host.Forward); },
                () => { bool saved = false; a.Save(ok => saved = ok); Assert.True(saved); Assert.False(a.IsDirty); Assert.StartsWith("Intro", File.ReadAllText(first)); });
            window.Remove(a.View);
            window.Remove(b.View);
            window.Dispose();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Hosted_window_has_no_title_bar_starts_the_document_at_row_zero_and_shows_the_position_on_the_message_line()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"mdsession-{Guid.NewGuid():N}.md");
        File.WriteAllText(path, "# First\n\nText\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);
            using IEditorSession session = new MarkdownEditorFactory().Open(new Host(app), path, false)!;
            using var window = new Window { BorderStyle = LineStyle.None };
            window.Add(session.View);
            TerminalScreen screen = TerminalHarness.RunWindow(app, window, 80, 20, () => session.Activate())[0];

            // The document starts on the first row, with no file name or glyph above it; the message line (row 18) ends with the position.
            Assert.Contains("First", screen.Text(0));
            Assert.DoesNotContain("mdsession-", screen.Text(0));
            Assert.EndsWith("All  4 lines", screen.Text(18));
            window.Remove(session.View);
        }
        finally { File.Delete(path); }
    }

    private sealed class Host(IApplication app) : IEditorHost
    {
        public IApplication App => app;
        public (string, string?) Target { get; private set; }
        public bool Forward { get; private set; } = true;
        public void Browse() { }
        public void Quit() { }
        public void Close(IEditorSession session) { }
        public void Navigate(string path, string? fragment) => Target = (path, fragment);
        public void History(bool forward) => Forward = forward;
    }
}
