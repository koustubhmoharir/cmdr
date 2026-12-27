using Mdedit.Core.Render;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The current-line mark of the rendered view: the bar in the blank second column of the fold gutter, on the row the cursor is on, in Markdown
/// and AsciiDoc, in the editable view and in read mode, with a heading and its fold, a table row, a wrapped paragraph, and a move.
/// </summary>
public sealed partial class RenderedViewTests
{
    private const string Heading = "# Title\n\nSome text.\n\n- first item\n- second item\n";

    private const string TableDoc = "# Table\n\n| a | b |\n|---|---|\n| one | two |\n";

    private const string AsciidocHeading = "= Title\n\nSome text.\n\n* first item\n* second item\n";

    private static RenderedView Markdown(string text, bool editable) => new(RenderDocument.Parse(text)) { EditableFormatted = editable };

    private static RenderedView AsciiDoc(string text, bool editable) =>
        new(Mdedit.Core.AsciidocSyntax.Instance.Parse(text)) { EditableFormatted = editable };

    /// <summary>The cells of the current-line mark on a screen, as row and column: each cell the glyph of <see cref="CurrentLineMark"/> is drawn in.</summary>
    private static List<(int Row, int Column)> MarksOf(TerminalScreen screen)
    {
        string glyph = CurrentLineMark.Glyph.ToString();
        var marks = new List<(int Row, int Column)>();
        for (int row = 0; row < screen.Cells.Count; row++)
        {
            for (int column = 0; column < screen.Cells[row].Length; column++)
            {
                if (screen.Cells[row][column].Grapheme == glyph)
                {
                    marks.Add((row, column));
                }
            }
        }

        return marks;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Markdown_heading_with_its_fold_glyph_is_marked_in_the_blank_column(bool editable)
    {
        RenderedView view = Markdown(Heading, editable);

        Result result = Run(view, v => v.GoTo(Offset(Heading, "Title"), 0));

        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(0, 1)], MarksOf(screen));
        Assert.StartsWith("▾▌Title", screen.Text(0), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Markdown_folded_heading_is_marked_in_the_blank_column(bool editable)
    {
        RenderedView view = Markdown(Heading, editable);

        Result result = Run(
            view,
            v => v.GoTo(Offset(Heading, "Title"), 0),
            v => v.ToggleFold(v.SectionAroundCaret()!));

        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(0, 1)], MarksOf(screen));
        Assert.StartsWith("▸▌Title", screen.Text(0), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Markdown_table_row_is_marked_in_the_blank_column(bool editable)
    {
        RenderedView view = Markdown(TableDoc, editable);

        Result result = Run(view, v => v.GoTo(Offset(TableDoc, "one"), 0));

        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(screen.RowOf("one"), 1)], MarksOf(screen));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Markdown_wrapped_row_is_marked_on_the_row_the_cursor_is_on(bool editable)
    {
        RenderedView view = Markdown(Long, editable);

        Result result = Run(view, v => v.GoTo(Offset(Long, "upsilon"), 0));

        TerminalScreen screen = result.Screens[^1];
        int row = screen.RowOf("upsilon");
        // The paragraph starts on row 0, so the word is on a row that the wrap made, and the mark is on that row alone.
        Assert.True(row > 0);
        Assert.Equal([(row, 1)], MarksOf(screen));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Markdown_only_one_row_is_marked_after_the_cursor_moves(bool editable)
    {
        RenderedView view = Markdown(Heading, editable);

        Result result = Run(
            view,
            v => v.GoTo(Offset(Heading, "Title"), 0),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown));

        // Down goes from the heading to the text, then to the first item, then to the second.
        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(screen.RowOf("second item"), 1)], MarksOf(screen));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AsciiDoc_heading_is_marked_in_the_blank_column(bool editable)
    {
        RenderedView view = AsciiDoc(AsciidocHeading, editable);

        Result result = Run(view, v => v.GoTo(Offset(AsciidocHeading, "Title"), 0));

        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(0, 1)], MarksOf(screen));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AsciiDoc_only_one_row_is_marked_after_the_cursor_moves(bool editable)
    {
        RenderedView view = AsciiDoc(AsciidocHeading, editable);

        Result result = Run(
            view,
            v => v.GoTo(Offset(AsciidocHeading, "Title"), 0),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown));

        // Down goes from the heading to the text, then to the first item.
        TerminalScreen screen = result.Screens[^1];
        Assert.Equal([(screen.RowOf("first item"), 1)], MarksOf(screen));
    }
}
