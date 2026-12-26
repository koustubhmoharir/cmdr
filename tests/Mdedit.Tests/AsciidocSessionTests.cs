using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Mdedit.Tests;

/// <summary>An AsciiDoc file in a tab, from its factory: what is shown, the two modes, an included file, links and saving.</summary>
[Collection("Terminal GUI")]
public sealed partial class AsciidocSessionTests
{
    private const string Text = "= Title\n\n[#top]\n== First\n\nA *bold* `word`, see <<last>> and xref:other.adoc#part[the other].\n\n----\ninclude::tree.txt[]\n----\n\n[#last]\n== Last\n\n* item\n";

    [Theory]
    [InlineData("a.adoc", true)]
    [InlineData("a.ASCIIDOC", true)]
    [InlineData("a.asc", true)]
    [InlineData("a.md", false)]
    [InlineData("adoc", false)]
    public void The_factory_takes_asciidoc_files(string path, bool taken) => Assert.Equal(taken, new AsciidocEditorFactory().Matches(path));

    [Fact]
    public void A_document_is_shown_rendered_with_its_include_and_typing_does_not_change_it()
    {
        Run((session, window, _) =>
        [
            () =>
            {
                Assert.True(window.InReadMode);
                window.NewKeyDownEvent(Key.X);
                Assert.False(session.IsDirty);
            },
            () => { },
        ], screen =>
        {
            Assert.Contains("A bold word, see Last and the other.", screen);
            Assert.Contains("inside the tree", screen);
            Assert.DoesNotContain("include::", screen);
            Assert.DoesNotContain("==", screen);
        });
    }

    [Fact]
    public void Links_go_to_the_heading_in_the_document_and_to_the_other_file()
    {
        Run((_, window, host) =>
        [
            () =>
            {
                window.View.PlaceCaret(Text.IndexOf("the other]", StringComparison.Ordinal), null);
                window.NewKeyDownEvent(Key.Enter);
                (string path, string? fragment) = Assert.Single(host.Navigations);
                Assert.Equal("other.adoc", Path.GetFileName(path));
                Assert.Equal("part", fragment);
            },
            () =>
            {
                window.View.PlaceCaret(Text.IndexOf("<<last>>", StringComparison.Ordinal), null);
                window.NewKeyDownEvent(Key.Enter);
                Assert.Equal(Text.IndexOf("Last", StringComparison.Ordinal), window.View.CursorOffset);
            },
        ]);
    }

    [Fact]
    public void The_source_is_edited_and_saved_in_source_mode_and_the_view_shows_the_change()
    {
        Run((session, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E.WithAlt),
            () =>
            {
                Assert.True(window.InEditMode);
                Assert.Equal("Asciidoc", window.Editor.HighlightingDefinition!.Name);
                window.Editor.Buffer.Insert(Text.Length, "* added\n");
                Assert.True(session.IsDirty);
                bool saved = false;
                session.Save(ok => saved = ok);
                Assert.True(saved);
                Assert.Equal(Text + "* added\n", File.ReadAllText(session.Path));
            },
            () => window.NewKeyDownEvent(Key.E.WithAlt),
            () => Assert.False(window.InReadMode),
        ], screen => Assert.Contains("added", screen));
    }

    [Fact]
    public void Inline_code_is_written_in_the_source_and_refused_in_read_mode()
    {
        Run((session, window, _) =>
        [
            () =>
            {
                window.View.PlaceCaret(Text.IndexOf("bold", StringComparison.Ordinal), null);
                window.NewKeyDownEvent(MainWindow.InlineCodeKey);
                Assert.False(session.IsDirty);
                Assert.IsNotType<TextInputDialog>(window.App!.TopRunnableView);
            },
            () => window.NewKeyDownEvent(Key.E.WithAlt),
            () =>
            {
                int start = Text.IndexOf("see", StringComparison.Ordinal);
                window.Editor.PlaceCaret(start + 3, start);
                window.NewKeyDownEvent(MainWindow.InlineCodeKey);
                Assert.Equal(Text.Replace("see", "`see`"), window.Editor.Buffer.Text);
                Assert.Equal(start + 5, window.Editor.CaretOffset);
            },
        ]);
    }

    [Fact]
    public void Bold_and_italic_are_written_in_the_source_and_refused_in_read_mode()
    {
        Run((session, window, _) =>
        [
            () =>
            {
                window.View.PlaceCaret(Text.IndexOf("see", StringComparison.Ordinal), null);
                window.NewKeyDownEvent(MainWindow.BoldKey);
                Assert.False(session.IsDirty);
            },
            () => window.NewKeyDownEvent(Key.E.WithAlt),
            () =>
            {
                int start = Text.IndexOf("see", StringComparison.Ordinal);
                window.Editor.PlaceCaret(start + 3, start);
                window.NewKeyDownEvent(MainWindow.BoldKey);
                Assert.Equal(Text.Replace("see", "*see*"), window.Editor.Buffer.Text);
                window.NewKeyDownEvent(MainWindow.BoldKey);
                window.NewKeyDownEvent(MainWindow.ItalicKey);
                Assert.Equal(Text.Replace("see", "_see_"), window.Editor.Buffer.Text);
                Assert.Equal((start + 1, start + 4), (window.Editor.SelectionStart, window.Editor.SelectionEnd));
            },
        ]);
    }

    // The field, the range that is written over and the title are those of the code the caret is in, or of none.
    [Theory]
    [InlineData("[#foo]`abc`\n", "foo", "Inline code:")]
    [InlineData("[#foo]`abc`\n", "bc", "Inline code:abc")]
    public void InlineCode_asks_with_the_code_at_the_caret_and_Enter_without_a_change_writes_nothing(string text, string at, string asked)
    {
        var shown = new List<string>();
        Run(
            (session, window, _) =>
            [
                () => window.NewKeyDownEvent(Key.E.WithAlt),
                () => window.Editor.PlaceCaret(text.IndexOf(at, StringComparison.Ordinal), null),
                () =>
                {
                    MainWindowTests.AnswerInlineCode(window.App!, null, shown);
                    Assert.Equal(text, window.Editor.Buffer.Text);
                    Assert.False(session.IsDirty);
                },
            ],
            text: text);

        Assert.Equal([asked], shown);
    }

    [Fact]
    public void Tab_passes_over_the_copies_of_a_repeated_cell()
    {
        const string Table = "|===\n|a 2*|b |c\n\n|d |e |f |g\n|===\n";
        Run((_, window, _) =>
        [
            () => window.View.PlaceCaret(Table.IndexOf("b |", StringComparison.Ordinal), null),
            () => window.NewKeyDownEvent(Key.Tab),
            () => Assert.Equal(Table.IndexOf('c'), window.View.CursorOffset),
            () => window.NewKeyDownEvent(Key.Tab.WithShift),
            () => Assert.Equal(Table.IndexOf("b |", StringComparison.Ordinal), window.View.CursorOffset),
        ], text: Table);
    }

    private static void Run(Func<IEditorSession, MainWindow, FakeEditorHost, Action[]> steps, Action<string>? last = null, string text = Text)
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "doc.adoc");
        File.WriteAllText(file, text);
        File.WriteAllText(Path.Combine(directory, "tree.txt"), "inside the tree\n");
        File.WriteAllText(Path.Combine(directory, "other.adoc"), "[#part]\n== Part\n");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 40);
            var host = new FakeEditorHost(app);
            using IEditorSession session = new AsciidocEditorFactory().Open(host, file, FileCreation.None)!;
            using var window = new Window { BorderStyle = Terminal.Gui.Drawing.LineStyle.None };
            window.Add(session.View);
            var main = (MainWindow)session.View;
            host.Window = main;
            host.WindowPath = file;
            Action[] all = [session.Activate, .. steps(session, main, host)];
            List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, 80, 40, all);
            last?.Invoke(string.Join('\n', Enumerable.Range(0, 40).Select(screens[^1].Text)));
            window.Remove(session.View);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
