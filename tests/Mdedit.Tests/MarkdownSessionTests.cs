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
    public void A_confirmed_new_markdown_file_is_opened_without_the_create_question()
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        string path = System.IO.Path.Combine(directory, "new.md");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);

            // The question would be a dialog of the application: it is cancelled, so a question makes the open fail.
            bool asked = false;
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnable is not { } question) return true;
                asked = true;
                app.RequestStop(question);
                return false;
            });

            using IEditorSession? session = new MarkdownEditorFactory().Open(new FakeEditorHost(app), path, FileCreation.Confirmed);

            Assert.False(asked);
            Assert.NotNull(session);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_tab_takes_the_line_number_choice_of_another_tab_when_it_is_shown()
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        string first = System.IO.Path.Combine(directory, "first.md");
        string second = System.IO.Path.Combine(directory, "second.md");
        File.WriteAllText(first, "# First\n");
        File.WriteAllText(second, "# Second\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);
            var host = new FakeEditorHost(app);
            var factory = new MarkdownEditorFactory();
            using IEditorSession a = factory.Open(host, first, FileCreation.None)!;
            using IEditorSession b = factory.Open(host, second, FileCreation.None)!;
            var window = new Window { BorderStyle = LineStyle.None };
            window.Add(a.View, b.View);
            b.View.Visible = false;
            var shown = (MainWindow)a.View;
            var other = (MainWindow)b.View;
            TerminalHarness.RunWindow(app, window, 80, 20,
                () =>
                {
                    a.Activate();
                    Assert.True(shown.Editor.ShowLineNumbers);
                    shown.NewKeyDownEvent(Key.L.WithAlt);
                    Assert.False(shown.Editor.ShowLineNumbers);
                },
                () =>
                {
                    a.Deactivate();
                    a.View.Visible = false;
                    b.View.Visible = true;
                    b.Activate();
                    Assert.False(other.Editor.ShowLineNumbers);
                    other.NewKeyDownEvent(Key.L.WithAlt);
                    Assert.True(other.Editor.ShowLineNumbers);
                });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Sessions_in_one_host_keep_their_edits_and_pass_links_and_history_to_the_host()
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
            var host = new FakeEditorHost(app);
            var factory = new MarkdownEditorFactory();
            using IEditorSession a = factory.Open(host, first, FileCreation.None)!;
            using IEditorSession b = factory.Open(host, second, FileCreation.None)!;
            var window = new Window { BorderStyle = LineStyle.None };
            window.Add(a.View, b.View);
            b.View.Visible = false;
            var editor = (MainWindow)a.View;
            TerminalHarness.RunWindow(app, window, 80, 20,
                () => { a.Activate(); Assert.True(editor.InReadMode); editor.NewKeyDownEvent(Key.X); Assert.False(a.IsDirty); editor.Editor.Buffer.Insert(0, "Intro\n\n"); Assert.True(a.IsDirty); },
                () => { a.Deactivate(); a.View.Visible = false; b.View.Visible = true; b.Activate(); },
                () => { b.Deactivate(); b.View.Visible = false; a.View.Visible = true; a.Activate(); Assert.True(a.IsDirty); },
                () => { editor.View.PlaceCaret("# First\n\n[second](second.md#part)\n".IndexOf("second", StringComparison.Ordinal), null); editor.NewKeyDownEvent(Key.Enter); Assert.Equal((second, "part"), Assert.Single(host.Navigations)); },
                () => { editor.NewKeyDownEvent(Key.CursorLeft.WithAlt); Assert.Equal([false], host.Histories); },
                () => { bool saved = false; a.Save(ok => saved = ok); Assert.True(saved); Assert.False(a.IsDirty); Assert.StartsWith("Intro", File.ReadAllText(first)); });
            window.Remove(a.View);
            window.Remove(b.View);
            window.Dispose();
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void A_tab_window_has_no_title_bar_starts_the_document_at_row_zero_and_shows_the_position_on_the_message_line()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"mdsession-{Guid.NewGuid():N}.md");
        File.WriteAllText(path, "# First\n\nText\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 20);
            using IEditorSession session = new MarkdownEditorFactory().Open(new FakeEditorHost(app), path, FileCreation.None)!;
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
}
