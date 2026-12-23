using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>The mouse on canvas cells, and the arrows that go several cells.</summary>
public class PointerTests
{
    private static PadPoint At(int x, int y) => new(x, y);

    // Clicks as the window makes them: a press, and a click where the cursor was on the block before.
    private static void Click(PadEditor editor, int x, int y)
    {
        bool on = editor.Cursor is OnBlockCursor;
        editor.PressAt(At(x, y));
        if (on && editor.Cursor is OnBlockCursor)
        {
            editor.ClickAt(At(x, y));
        }
    }

    [Fact]
    public void A_long_step_on_the_canvas_ends_on_the_edge_of_a_block_and_off_an_edge_is_one_cell()
    {
        PadEditor editor = Open(Text("ab", 10, 0));
        editor.PlaceAt(At(1, 1));

        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(new CanvasCursor(At(5, 1)), editor.Cursor);
        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(new CanvasCursor(At(9, 1)), editor.Cursor);
        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(At(10, 1), Assert.IsType<EdgeCursor>(editor.Cursor).Cell);
        editor.Move(PadDirection.Right, cells: 4);
        Assert.IsType<OnBlockCursor>(editor.Cursor);
        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(At(13, 1), Assert.IsType<EdgeCursor>(editor.Cursor).Cell);
        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(new CanvasCursor(At(14, 1)), editor.Cursor);

        // From two cells away it stops on the edge, and at the end of the canvas on its last cell.
        editor.PlaceAt(At(16, 1));
        editor.Move(PadDirection.Left, cells: 4);
        Assert.Equal(At(13, 1), Assert.IsType<EdgeCursor>(editor.Cursor).Cell);
        editor.PlaceAt(At(PadLimits.MaxCoordinate - 2, 9));
        editor.Move(PadDirection.Right, cells: 4);
        Assert.Equal(new CanvasCursor(At(PadLimits.MaxCoordinate, 9)), editor.Cursor);
    }

    [Fact]
    public void Clicks_go_onto_a_block_then_to_a_cell_and_a_double_click_goes_into_it()
    {
        // ╭───┬───╮ at (0, 0), with the cells at x 1-3 and 5-7 and y 1 and 3.
        PadEditor editor = Open(Grid(0, 0, [3, 3], false, ["aa", "bb"], ["cc", "dd"]));
        editor.PlaceAt(At(20, 20));

        Click(editor, 5, 3);
        Assert.Equal(new OnBlockCursor(editor.Pad.Blocks[0].Id, At(5, 3)), editor.Cursor);
        Click(editor, 5, 3);
        Assert.True(editor.Cursor is GridCursor { Row: 1, Column: 1, AnchorRow: 1, AnchorColumn: 1 });
        Click(editor, 1, 1);
        Assert.True(editor.Cursor is GridCursor { Row: 0, Column: 0 });
        editor.DoubleClickAt(At(2, 1));
        Assert.True(editor.Cursor is TextCursor { Place: { Row: 0, Column: 0 }, Offset: 1, Anchor: 1 });

        // Inside, a press elsewhere stays inside, and one on the border does not.
        editor.PressAt(At(6, 3));
        Assert.True(editor.Cursor is TextCursor { Place: { Row: 1, Column: 1 }, Offset: 1 });
        editor.PressAt(At(0, 2));
        Assert.IsType<EdgeCursor>(editor.Cursor);
    }

    [Fact]
    public void A_drag_over_cells_or_items_selects_them_and_one_in_a_text_selects_characters()
    {
        PadEditor grid = Open(Grid(0, 0, [2, 2], false, ["aa", "bb"], ["cc", "dd"])).Into();
        grid.PressAt(At(4, 3));
        grid.DragTo(At(1, 1));
        Assert.True(grid.Cursor is GridCursor { Row: 0, Column: 0, AnchorRow: 1, AnchorColumn: 1 });
        Assert.True(grid.IsSelectedAt(At(4, 1)));
        grid.DragTo(At(90, 90));
        Assert.True(grid.Cursor is GridCursor { Row: 1, Column: 1, AnchorRow: 1, AnchorColumn: 1 });
        Assert.False(grid.IsSelectedAt(At(4, 1)));

        PadEditor list = Open(List(0, 0, (0, "one"), (1, "two"), (0, "three"))).Into();
        list.PressAt(At(4, 1));
        list.DragTo(At(4, 2));
        Assert.True(list.Cursor is ItemCursor { Item: 1, Anchor: 0 });

        PadEditor text = Open(Text("one two\nthree")).Into();
        text.PressAt(At(2, 1));
        text.DragTo(At(3, 2));
        Assert.True(text.Cursor is TextCursor { Anchor: 1, Offset: 10 });
        text.DragTo(At(3, 40));
        Assert.True(text.Cursor is TextCursor { Anchor: 1, Offset: 13 });
        text.DoubleClickAt(At(6, 1));
        Assert.Equal("two", text.Copy());
    }

    [Theory]
    [InlineData("Ship *Friday*, see it.\nSecond line.", 6, 0, 7)]
    [InlineData("Ship *Friday*, see it.\nSecond line.", 13, 0, 15)]
    [InlineData("Ship *Friday*, see it.\nSecond line.", 90, 0, 22)]
    [InlineData("Ship *Friday*, see it.\nSecond line.", 7, 1, 30)]
    [InlineData("Ship *Friday*, see it.\nSecond line.", 7, 9, 35)]
    [InlineData("a *b*\nc", 9, 0, 5)]
    [InlineData("a\n\nb", 4, 1, 2)]
    [InlineData("", 4, 0, 0)]
    public void A_click_on_formatted_text_goes_to_the_same_character_of_the_source(string content, int column, int row, int offset)
    {
        PadEditor editor = Open(Text(content, 0, 0, 100, 20));
        editor.PressAt(At(1 + column, 1 + row));
        editor.ClickAt(At(1 + column, 1 + row));
        Assert.Equal(offset, Assert.IsType<TextCursor>(editor.Cursor).Offset);
    }

    [Fact]
    public void What_is_written_around_an_item_or_cell_does_not_shift_a_click()
    {
        PadEditor list = Open(List(0, 0, (0, "x"), (0, "* a *b* c"))).Into();
        string shown = string.Concat(list.Layout.Blocks[0].Row(2).Select(cell => cell.Text));
        list.DoubleClickAt(At(shown.IndexOf('c'), 2));
        Assert.Equal(8, Assert.IsType<TextCursor>(list.Cursor).Offset);

        PadEditor grid = Open(Grid(0, 0, [9], false, ["a *b* c\n* d"])).Into();
        grid.DoubleClickAt(At(5, 1));
        Assert.Equal(6, Assert.IsType<TextCursor>(grid.Cursor).Offset);
        grid.Esc();
        grid.DoubleClickAt(At(3, 2));
        Assert.Equal(10, Assert.IsType<TextCursor>(grid.Cursor).Offset);
    }

    [Fact]
    public void A_drag_moves_a_block_or_an_edge_and_is_one_step_of_undo()
    {
        PadEditor editor = Open(Text("abcd", 0, 0));
        string first = editor.Pad.Text;
        editor.PressAt(At(2, 1));
        editor.DragTo(At(4, 3));

        // No motion, and then on.
        editor.DragTo(At(4, 3));
        editor.DragTo(At(12, 6));
        Assert.Equal((10, 5), (editor.Pad.Blocks[0].X, editor.Pad.Blocks[0].Y));
        Assert.True(editor.Undo());
        Assert.Equal(first, editor.Pad.Text);
        Assert.False(editor.Undo());

        // The right edge; the height still follows the content.
        editor.PressAt(At(5, 1));
        editor.DragTo(At(9, 1));
        editor.DragTo(At(1, 1));
        editor.DragTo(At(1, 2));
        editor.DragTo(At(8, 2));
        Assert.Equal((0, 0, 9, null), (editor.Pad.Blocks[0].X, editor.Pad.Blocks[0].Y, editor.Pad.Blocks[0].Width, editor.Pad.Blocks[0].Height));
        editor.Undo();
        Assert.Equal(first, editor.Pad.Text);

        // The top left corner, no further than the smallest size.
        editor.PressAt(At(0, 0));
        editor.DragTo(At(-3, -2));
        Assert.Equal((-3, -2, 9, 5), (editor.Pad.Blocks[0].X, editor.Pad.Blocks[0].Y, editor.Pad.Blocks[0].Width, editor.Pad.Blocks[0].Height));
        editor.DragTo(At(50, 50));
        Assert.Equal((3, 0, 3, 3), (editor.Pad.Blocks[0].X, editor.Pad.Blocks[0].Y, editor.Pad.Blocks[0].Width, editor.Pad.Blocks[0].Height));
        Assert.Equal(At(3, 0), editor.Layout.CursorCell);
        editor.Undo();
        Assert.Equal(first, editor.Pad.Text);
    }
}
