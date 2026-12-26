using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class CursorTests
{
    private static EdgeCursor Edge(PadEditor editor, int block, int x, int y) => new(editor.Pad.Blocks[block].Id, new PadPoint(x, y));

    private static OnBlockCursor On(PadEditor editor, int block, int x, int y) => new(editor.Pad.Blocks[block].Id, new PadPoint(x, y));

    [Fact]
    public void Crossing_a_block_goes_over_the_edge_onto_the_block_and_off_again()
    {
        // The block is 8 by 8, from column 2 and row 0.
        PadEditor editor = Open(Text("123456\n2\n3\n4\n5\n6", 2, 0));
        editor.PlaceAt(new PadPoint(1, 5));

        editor.Move(PadDirection.Right);
        Assert.Equal(Edge(editor, 0, 2, 5), editor.Cursor);
        editor.Move(PadDirection.Right);
        Assert.Equal(On(editor, 0, 3, 5), editor.Cursor);
        editor.Move(PadDirection.Right);
        Assert.Equal(Edge(editor, 0, 9, 5), editor.Cursor);
        editor.Move(PadDirection.Right);
        Assert.Equal(At(10, 5), editor.Cursor);

        editor.Move(PadDirection.Left);
        editor.Move(PadDirection.Left);
        Assert.Equal(On(editor, 0, 8, 5), editor.Cursor);
        editor.Move(PadDirection.Up);
        Assert.Equal(Edge(editor, 0, 8, 0), editor.Cursor);
        editor.Move(PadDirection.Down);
        Assert.Equal(On(editor, 0, 8, 1), editor.Cursor);
        editor.Move(PadDirection.Down);
        Assert.Equal(Edge(editor, 0, 8, 7), editor.Cursor);
    }

    [Fact]
    public void The_current_block_keeps_the_cursor_and_off_it_the_front_one_has_it()
    {
        // Two blocks of 6 columns; the second starts in the middle of the first.
        PadEditor editor = Open(Text("aaaa\naaaa\naaaa", 0, 0), Text("bbbb\nbbbb", 3, 1));
        editor.PlaceAt(new PadPoint(10, 10));
        editor.PlaceAt(new PadPoint(4, 2));
        Assert.Equal(On(editor, 1, 4, 2), editor.Cursor);

        editor.PlaceAt(new PadPoint(0, 2));
        editor.PlaceAt(new PadPoint(4, 2));
        Assert.Equal(On(editor, 0, 4, 2), editor.Cursor);

        editor.Move(PadDirection.Right);
        Assert.Equal(Edge(editor, 0, 5, 2), editor.Cursor);
        editor.Move(PadDirection.Right);
        Assert.Equal(On(editor, 1, 6, 2), editor.Cursor);
    }

    [Fact]
    public void Moves_stay_within_the_limits()
    {
        PadEditor editor = Open();
        editor.PlaceAt(new PadPoint(PadLimits.MaxCoordinate, 0));

        Assert.False(editor.Move(PadDirection.Right));
        Assert.False(editor.PlaceAt(new PadPoint(0, -PadLimits.MaxCoordinate - 1)));
        Assert.True(editor.Move(PadDirection.Left));
    }

    [Fact]
    public void Shift_with_an_arrow_across_an_edge_resizes()
    {
        PadEditor editor = Open(Text("abcd", 0, 0));
        editor.PlaceAt(new PadPoint(5, 1));

        Assert.False(editor.Move(PadDirection.Up, extend: true));
        editor.Move(PadDirection.Right, extend: true);
        Assert.Equal("[x=0,y=0,w=7]\n****\nabcd\n****", Source(editor));
        Assert.Equal(Edge(editor, 0, 6, 1), editor.Cursor);

        editor.Move(PadDirection.Left, extend: true);
        editor.Move(PadDirection.Left, extend: true);
        Assert.Equal("[x=0,y=0,w=5]\n****\nabcd\n****", Source(editor));
        Assert.Equal(Edge(editor, 0, 4, 1), editor.Cursor);
    }

    [Fact]
    public void A_corner_resizes_both_ways_and_the_far_sides_stay_for_the_near_ones()
    {
        PadEditor editor = Open(Text("abcd", 0, 0));
        editor.PlaceAt(new PadPoint(0, 0));

        editor.Move(PadDirection.Left, extend: true);
        editor.Move(PadDirection.Up, extend: true);

        Assert.Equal("[x=-1,y=-1,w=7,h=4]\n****\nabcd\n****", Source(editor));
        Assert.Equal(Edge(editor, 0, -1, -1), editor.Cursor);
    }

    [Fact]
    public void A_size_stays_at_least_3()
    {
        PadEditor editor = Open(Text(string.Empty));
        editor.PlaceAt(new PadPoint(2, 1));

        Assert.False(editor.Move(PadDirection.Left, extend: true));
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public void The_cursor_stays_on_the_edge_when_the_other_size_shrinks()
    {
        // Wider, the text takes one row and the block is lower than the cursor was.
        PadEditor editor = Open(Text("aa bb cc", w: 4));
        editor.PlaceAt(new PadPoint(3, 3));

        for (int step = 0; step < 4; step++)
        {
            editor.Move(PadDirection.Right, extend: true);
        }

        Assert.Equal(new PadRect(0, 0, 8, 4), editor.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(editor, 0, 7, 3), editor.Cursor);
    }

    [Fact]
    public void Shift_with_an_arrow_on_a_block_moves_it()
    {
        PadEditor editor = Open(Text("abcd", 0, 0));
        editor.PlaceAt(new PadPoint(2, 1));

        editor.Move(PadDirection.Right, extend: true);
        editor.Move(PadDirection.Down, extend: true);

        Assert.Equal("[x=1,y=1]\n****\nabcd\n****", Source(editor));
        Assert.Equal(On(editor, 0, 3, 2), editor.Cursor);
        editor.Undo();
        Assert.Equal("[x=0,y=0]\n****\nabcd\n****", Source(editor));
        // The two moves were one step.
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Jumps_go_to_the_nearest_block_and_back_to_the_exact_place()
    {
        // Right of the first: one in its rows, far away, and one near but below.
        PadEditor editor = Open(Text("a", 0, 0), Text("b", 30, 0), Text("c", 6, 8));
        editor.PlaceAt(new PadPoint(0, 1));

        editor.Jump(PadDirection.Right);
        Assert.Equal(On(editor, 1, 31, 1), editor.Cursor);
        editor.Jump(PadDirection.Left);
        Assert.Equal(Edge(editor, 0, 0, 1), editor.Cursor);

        editor.Jump(PadDirection.Down);
        Assert.Equal(On(editor, 2, 7, 9), editor.Cursor);
        editor.Move(PadDirection.Left);
        editor.Jump(PadDirection.Up);
        Assert.Equal(On(editor, 0, 1, 1), editor.Cursor);
    }

    [Fact]
    public void A_row_counts_as_two_columns_and_ties_go_by_file_order()
    {
        // From the canvas: 10 columns across and 1 row down, against 6 rows down.
        PadEditor editor = Open(Text("a", 0, 7), Text("b", 11, 2), Text("c", 11, 2));
        editor.PlaceAt(new PadPoint(0, 0));

        editor.Jump(PadDirection.Down);
        Assert.Equal(On(editor, 0, 1, 8), editor.Cursor);
        editor.Jump(PadDirection.Up);
        editor.Jump(PadDirection.Right);
        Assert.Equal(editor.Pad.Blocks[1].Id, ((OnBlockCursor)editor.Cursor).Block);
    }

    [Fact]
    public void Nothing_in_a_direction_does_nothing()
    {
        PadEditor editor = Open(Text("a", 0, 0));
        editor.PlaceAt(new PadPoint(1, 1));

        Assert.False(editor.Jump(PadDirection.Right));
        Assert.False(editor.Jump(PadDirection.Up));
    }

    [Fact]
    public void Tab_steps_through_the_blocks_from_top_to_bottom_and_left_to_right()
    {
        PadEditor editor = Open(Text("c", 0, 10), Text("b", 20, 0), Text("a", 0, 0));
        editor.PlaceAt(new PadPoint(10, 0));

        editor.Tab();
        Assert.Equal(On(editor, 1, 21, 1), editor.Cursor);
        editor.Tab();
        Assert.Equal(On(editor, 0, 1, 11), editor.Cursor);
        editor.Tab();
        Assert.Equal(On(editor, 2, 1, 1), editor.Cursor);
        editor.Tab(back: true);
        Assert.Equal(On(editor, 0, 1, 11), editor.Cursor);

        editor.PlaceAt(new PadPoint(10, 5));
        editor.Tab(back: true);
        Assert.Equal(On(editor, 1, 21, 1), editor.Cursor);
    }

    [Fact]
    public void Enter_goes_one_level_in_and_Esc_back()
    {
        PadEditor editor = Open(List(0, 0, (0, "ab"), (0, "cd")));
        editor.PlaceAt(new PadPoint(4, 0));
        Assert.False(editor.Esc());

        editor.Enter();
        Assert.Equal(On(editor, 0, 4, 1), editor.Cursor);
        Assert.False(editor.Esc());

        editor.Enter();
        var item = new ItemCursor(1, 0, 0) { Entry = new PadPoint(4, 1) };
        Assert.Equal(item, editor.Cursor);
        editor.Enter();
        Assert.Equal(new TextCursor(1, TextPlace.Item(0), 2, 2, null) { Entry = new PadPoint(4, 1) }, editor.Cursor);

        editor.Esc();
        Assert.Equal(item, editor.Cursor);
        editor.Esc();
        Assert.Equal(On(editor, 0, 4, 1), editor.Cursor);
    }

    [Fact]
    public void Enter_on_a_text_block_starts_at_the_start()
    {
        PadEditor editor = Open(Text("ab")).Into();

        Assert.Equal(new TextCursor(1, TextPlace.Whole, 0, 0, null), editor.Cursor);
        editor.Esc();
        Assert.Equal(On(editor, 0, 1, 1), editor.Cursor);
    }

    [Fact]
    public void On_items_the_arrows_go_up_and_down_and_to_parent_and_child()
    {
        PadEditor editor = Open(List(0, 0, (0, "a"), (1, "b"), (1, "c"), (0, "d"))).Into();
        int Item() => ((ItemCursor)editor.Cursor).Item;

        Assert.False(editor.Move(PadDirection.Up));
        Assert.False(editor.Move(PadDirection.Left));
        editor.Move(PadDirection.Right);
        Assert.Equal(1, Item());
        Assert.False(editor.Move(PadDirection.Right));
        editor.Move(PadDirection.Down);
        editor.Move(PadDirection.Left);
        Assert.Equal(0, Item());
        editor.End();
        Assert.Equal(3, Item());
        Assert.False(editor.Move(PadDirection.Down));
        editor.Move(PadDirection.Up, extend: true);
        editor.Move(PadDirection.Up, extend: true);
        Assert.Equal((1, 3), (Item(), ((ItemCursor)editor.Cursor).Anchor));
        editor.Home();
        Assert.Equal((0, 0), (Item(), ((ItemCursor)editor.Cursor).Anchor));
    }

    [Fact]
    public void On_cells_the_arrows_stay_in_the_grid_and_the_last_cell_is_remembered()
    {
        PadEditor editor = Open(Grid(0, 0, [1, 1, 1], false, ["a", "b", "c"], ["d", "e", "f"])).Into();
        (int, int) Cell() => (((GridCursor)editor.Cursor).Row, ((GridCursor)editor.Cursor).Column);

        Assert.False(editor.Move(PadDirection.Left));
        editor.End();
        Assert.Equal((0, 2), Cell());
        Assert.False(editor.Move(PadDirection.Right));
        editor.ToEnd();
        Assert.Equal((1, 2), Cell());
        editor.Home();
        Assert.Equal((1, 0), Cell());

        // The cell where a selection starts stays the current one, and the next arrow goes on from it.
        editor.ToStart(extend: true);
        Assert.Equal((1, 0), Cell());
        Assert.Equal(0, ((GridCursor)editor.Cursor).EndRow);
        editor.End(extend: true);
        Assert.True(editor.Cursor is GridCursor { Row: 1, Column: 0, EndRow: 0, EndColumn: 2 });
        Assert.False(editor.Move(PadDirection.Right, extend: true));
        editor.Move(PadDirection.Up);
        Assert.Equal((0, 0), Cell());
        editor.Move(PadDirection.Down);
        editor.Move(PadDirection.Right);

        editor.Esc();
        editor.Enter();
        Assert.Equal((1, 1), Cell());
    }

    [Fact]
    public void The_caret_moves_by_grapheme_word_and_shown_row()
    {
        PadEditor editor = Open(Text("one two, e\u0301 three four", w: 11)).Into();
        editor.ToggleSource();
        int Offset() => ((TextCursor)editor.Cursor).Offset;

        // Rows: "one two, " (0), "é three " (9), "four" (18).
        editor.Jump(PadDirection.Right);
        Assert.Equal(4, Offset());
        editor.Jump(PadDirection.Right);
        Assert.Equal(7, Offset());
        editor.Jump(PadDirection.Right);
        Assert.Equal(9, Offset());
        editor.Move(PadDirection.Right);
        Assert.Equal(11, Offset());
        editor.Move(PadDirection.Down);
        Assert.Equal(19, Offset());
        editor.Move(PadDirection.Up);
        editor.Move(PadDirection.Up);
        Assert.Equal(1, Offset());
        editor.End();
        Assert.Equal(8, Offset());
        editor.Home(extend: true);
        Assert.Equal((0, 8), (Offset(), ((TextCursor)editor.Cursor).Anchor));
        editor.Move(PadDirection.Right);
        Assert.Equal((8, 8), (Offset(), ((TextCursor)editor.Cursor).Anchor));
        editor.ToEnd();
        Assert.Equal(22, Offset());
        editor.Jump(PadDirection.Left);
        Assert.Equal(18, Offset());
        Assert.False(editor.Jump(PadDirection.Up));
    }

    [Fact]
    public void Up_and_Down_keep_the_wanted_column_and_pages_go_by_the_inner_height()
    {
        PadEditor editor = Open(Text("abcdef\nx\nabcdef\n4\n5\n6", w: 12, h: 5)).Into();
        int Offset() => ((TextCursor)editor.Cursor).Offset;

        editor.End();
        editor.Move(PadDirection.Down);
        Assert.Equal(8, Offset());
        editor.Move(PadDirection.Down);
        Assert.Equal(15, Offset());
        editor.PageDown();
        Assert.Equal(21, Offset());
        editor.PageUp();
        editor.PageUp();
        Assert.Equal(6, Offset());
        editor.Move(PadDirection.Down, extend: true);
        editor.PageDown(extend: true);
        editor.PageDown(extend: true);
        Assert.Equal((21, 6), (Offset(), ((TextCursor)editor.Cursor).Anchor));
    }

    [Fact]
    public void Moves_past_the_ends_go_on_in_the_next_item()
    {
        PadEditor editor = Open(List(0, 0, (0, "ab cd"), (1, "efgh"))).Into().IntoText();
        TextCursor Cursor() => (TextCursor)editor.Cursor;

        // The end of the first item.
        editor.Move(PadDirection.Right);
        Assert.Equal((TextPlace.Item(1), 0), (Cursor().Place, Cursor().Offset));
        editor.Move(PadDirection.Left);
        Assert.Equal((TextPlace.Item(0), 5), (Cursor().Place, Cursor().Offset));
        editor.Jump(PadDirection.Right);
        Assert.Equal((TextPlace.Item(1), 0), (Cursor().Place, Cursor().Offset));
        editor.Jump(PadDirection.Left);
        Assert.Equal((TextPlace.Item(0), 5), (Cursor().Place, Cursor().Offset));

        // The column stays: the second item's text starts 2 columns further right.
        editor.Move(PadDirection.Down);
        Assert.Equal((TextPlace.Item(1), 3), (Cursor().Place, Cursor().Offset));
        Assert.False(editor.Move(PadDirection.Down));
        Assert.False(editor.Move(PadDirection.Right) && editor.Move(PadDirection.Right) && editor.Move(PadDirection.Right));
        Assert.False(editor.Move(PadDirection.Right, extend: true));
    }

    [Fact]
    public void In_a_grid_Left_and_Right_go_in_reading_order_and_Up_and_Down_in_the_column()
    {
        PadEditor editor = Open(Grid(0, 0, [2, 2], false, ["a", "b"], ["c", "d"])).Into().IntoText();
        TextPlace Place() => ((TextCursor)editor.Cursor).Place;

        editor.Move(PadDirection.Down);
        Assert.Equal(TextPlace.Cell(1, 0), Place());
        editor.Move(PadDirection.Up);
        editor.ToEnd();
        editor.Move(PadDirection.Right);
        Assert.Equal(TextPlace.Cell(0, 1), Place());
        editor.Move(PadDirection.Down);
        editor.ToStart();
        editor.Move(PadDirection.Left);
        Assert.Equal(TextPlace.Cell(1, 0), Place());
    }

    [Fact]
    public void The_outline_lists_captions_in_order_and_goes_to_them()
    {
        PadEditor editor = Open(Text("a", 0, 9, caption: "Low"), Text("b"), Text("c", 9, 0, caption: "Right"));

        Assert.Equal(["Right", "Low"], editor.Outline().Select(entry => entry.Caption));
        editor.GoTo(editor.Outline()[1].Id);
        Assert.Equal(On(editor, 0, 1, 10), editor.Cursor);
    }
}
