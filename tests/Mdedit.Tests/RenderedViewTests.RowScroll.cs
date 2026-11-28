using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.Input;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// The row scroll of the view: Ctrl+Down and Ctrl+Up move the top line by one display row and keep the cursor and the selection, and nothing
/// changes when the cursor's row would leave the viewport or the top is at an end. The expected lines come from the layout's rows.
/// </summary>
public sealed partial class RenderedViewTests
{
    // Two sections of filler, the first folded by a test: the second heading is then the third display line.
    private static readonly string TwoSections = "# One\n\n" + Repeat("Filler one.\n\n", 20) + "# Two\n\n" + Repeat("Filler two.\n\n", 20);

    [Fact]
    public void Ctrl_Down_scrolls_one_row_and_keeps_the_cursor_and_the_selection()
    {
        RenderedView view = View(Numbered(30));
        SourceRange? selection = null;

        Result result = Run(
            view,
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorRight.WithShift),
            v => v.HandleKey(Key.CursorRight.WithShift),
            v => selection = v.SelectionRange,
            v => v.HandleKey(RenderedView.ScrollDownKey));

        Snap before = result.Snaps[5];
        Snap after = result.Snaps[6];
        Assert.Equal(0, before.Top);
        Assert.Equal(1, after.Top);
        Assert.Equal(before.Offset, after.Offset);
        Assert.Equal(before.Line, after.Line);
        Assert.NotNull(selection);
        Assert.Equal(selection, view.SelectionRange);
    }

    [Fact]
    public void Ctrl_Up_scrolls_back_one_row_and_keeps_the_cursor()
    {
        RenderedView view = View(Numbered(30));

        Result result = Run(
            view,
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(Key.CursorDown),
            v => v.HandleKey(RenderedView.ScrollDownKey),
            v => v.HandleKey(RenderedView.ScrollUpKey));

        Assert.Equal(1, result.Snaps[3].Top);
        Assert.Equal(0, result.Snaps[4].Top);
        Assert.Equal(result.Snaps[3].Offset, result.Snaps[4].Offset);
        Assert.Equal(result.Snaps[3].Line, result.Snaps[4].Line);
    }

    [Fact]
    public void Ctrl_Down_on_the_top_row_does_nothing_and_is_handled()
    {
        RenderedView view = View(Numbered(30));
        var handled = new List<bool>();

        Result result = Run(view, v => handled.Add(v.HandleKey(RenderedView.ScrollDownKey)));

        Assert.Equal(new[] { true }, handled);
        Assert.Equal(0, result.Snaps[0].Top);
        Assert.Equal(0, result.Snaps[0].Offset);
        Assert.Equal(new Point(2, 0), result.Snaps[0].Cursor);
    }

    [Fact]
    public void Ctrl_Up_at_the_start_of_the_document_does_nothing_and_is_handled()
    {
        RenderedView view = View(Numbered(30));
        var handled = new List<bool>();

        Result result = Run(view, v => handled.Add(v.HandleKey(RenderedView.ScrollUpKey)));

        Assert.Equal(new[] { true }, handled);
        Assert.Equal(0, result.Snaps[0].Top);
        Assert.Equal(0, result.Snaps[0].Offset);
    }

    [Fact]
    public void Ctrl_Up_on_the_bottom_row_does_nothing_when_the_top_is_scrolled()
    {
        RenderedView view = View(Numbered(30));
        var handled = new List<bool>();

        Result result = Run(
            view,
            v => v.HandleKey(Key.End.WithCtrl),
            v => handled.Add(v.HandleKey(RenderedView.ScrollUpKey)));

        // The end puts the cursor on the bottom row of a scrolled view, so the row above it would be past the bottom after the scroll.
        Snap end = result.Snaps[0];
        Assert.True(end.Top > 0);
        Assert.Equal(Height - 1, end.Line - end.Top);
        Assert.Equal(new[] { true }, handled);
        Assert.Equal(end.Top, result.Snaps[1].Top);
        Assert.Equal(end.Offset, result.Snaps[1].Offset);
    }

    [Fact]
    public void Ctrl_Down_at_the_maximum_top_does_nothing()
    {
        RenderedView view = View(Numbered(30));

        Result result = Run(
            view,
            v => v.HandleKey(Key.End.WithCtrl),
            v => v.HandleKey(RenderedView.ScrollDownKey));

        Assert.True(result.Snaps[0].Top > 0);
        Assert.Equal(result.Snaps[0].Top, result.Snaps[1].Top);
        Assert.Equal(result.Snaps[0].Offset, result.Snaps[1].Offset);
    }

    [Fact]
    public void Ctrl_Down_keeps_the_cursor_on_a_continuation_row_of_a_wrapped_line()
    {
        // Three copies of the paragraph are over the viewport's rows at 40 columns, so the top can scroll.
        string text = "Intro.\n\n" + Repeat(Long + "\n\n", 3) + "Last.\n";
        RenderedView view = View(text);
        int caret = text.LastIndexOf("omega", StringComparison.Ordinal) + 2;

        Result result = Run(
            view,
            v => v.PlaceCaret(caret, null),
            v => v.HandleKey(RenderedView.ScrollDownKey),
            v => v.HandleKey(RenderedView.ScrollDownKey));

        // The caret is on a row below the top, so each Ctrl+Down scrolls and the caret stays on its offset.
        Snap placed = result.Snaps[0];
        Assert.True(placed.Line - placed.Top >= 2);
        Assert.Equal(caret, result.Snaps[1].Offset);
        Assert.Equal(placed.Top + 1, result.Snaps[1].Top);
        Assert.Equal(placed.Top + 2, result.Snaps[2].Top);
        Assert.Equal(caret, result.Snaps[2].Offset);
    }

    [Fact]
    public void Ctrl_Down_scrolls_past_a_fold_above_the_viewport_and_the_rows_follow_the_display_lines()
    {
        RenderedView view = View(TwoSections);

        Result result = Run(
            view,
            v =>
            {
                v.PlaceCaret(Offset(TwoSections, "One"), null);
                v.HandleKey(RenderedView.ToggleFoldKey);
            },
            v => v.PlaceCaret(Offset(TwoSections, "Filler two."), null),
            v => v.HandleKey(RenderedView.ScrollDownKey),
            v => v.HandleKey(RenderedView.ScrollDownKey),
            v => v.HandleKey(RenderedView.ScrollUpKey));

        // With One folded, display line 0 is its summary, 1 is blank and 2 is the heading of Two: after two rows down the top is the heading.
        int caret = Offset(TwoSections, "Filler two.");
        Assert.Equal(caret, result.Snaps[1].Offset);
        Assert.Equal(0, result.Snaps[1].Top);
        Assert.Equal(1, result.Snaps[2].Top);
        Assert.Equal(2, result.Snaps[3].Top);
        Assert.Equal(caret, result.Snaps[4].Offset);
        Assert.Equal(1, result.Snaps[4].Top);
        // The harness keeps a screen before each step and one after each, so the screen after action k is the one at 2k + 1.
        Assert.Equal("▾ Two", Rows(result.Screens[7])[0].TrimEnd());
        Assert.Equal(string.Empty, Rows(result.Screens[9])[0].TrimEnd());
    }

    [Fact]
    public void Ctrl_Down_in_an_empty_document_is_handled_and_does_nothing()
    {
        RenderedView view = View(string.Empty);
        var handled = new List<bool>();

        Result result = Run(
            view,
            v => handled.Add(v.HandleKey(RenderedView.ScrollDownKey)),
            v => handled.Add(v.HandleKey(RenderedView.ScrollUpKey)));

        Assert.Equal(new[] { true, true }, handled);
        Assert.Equal(0, result.Snaps[^1].Top);
    }
}
