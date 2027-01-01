using System.Collections.Immutable;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class EditTests
{
    private static TextCursor Caret(PadEditor editor) => (TextCursor)editor.Cursor;

    private static PadEditor OnCanvas(int x = 5, int y = 3)
    {
        PadEditor editor = Open();
        editor.PlaceAt(new PadPoint(x, y));
        return editor;
    }

    private static PadEditor InItem(PadEditor editor, int item, int offset)
    {
        editor.Into();
        for (int step = 0; step < item; step++)
        {
            editor.Move(PadDirection.Down);
        }

        editor.Enter();
        editor.ToStart();
        for (int step = 0; step < offset; step++)
        {
            editor.Move(PadDirection.Right);
        }

        return editor;
    }

    private static string Items(PadEditor editor) => string.Join(
        ',', ((ListBlock)editor.Pad.Blocks[0]).Items.Select(item => $"{item.Level}{item.Text}"));

    private static string Cells(PadEditor editor) => string.Join(
        ';', ((GridBlock)editor.Pad.Blocks[0]).Rows.Select(row => string.Join(',', row)));

    private static string Widths(PadEditor editor) => string.Join(',', ((GridBlock)editor.Pad.Blocks[0]).ColumnWidths);

    private static PadEditor ListOf(params (int Level, string Text)[] items) => Open(List(0, 0, items));

    private static PadEditor SmallGrid(bool header = false) =>
        Open(Grid(0, 0, [2, null], header, ["a", "b"], ["c", "d"], ["e", "f"]));

    [Fact]
    public void Typing_on_the_canvas_makes_a_text_block_at_the_cursor()
    {
        PadEditor editor = OnCanvas();

        Assert.True(editor.Type("h"));
        editor.Type("i");

        Assert.Equal("[x=4,y=2]\n****\nhi\n****", Source(editor));
        Assert.Equal(2, Caret(editor).Offset);
        Assert.Equal(new PadPoint(7, 3), editor.Layout.CursorCell);

        editor.Undo();
        Assert.Empty(editor.Pad.Blocks);
        Assert.Equal(At(5, 3), editor.Cursor);
        editor.Redo();
        Assert.Equal("[x=4,y=2]\n****\nhi\n****", Source(editor));
    }

    [Fact]
    public void Pasting_drops_control_characters_and_is_a_step_of_its_own()
    {
        PadEditor editor = OnCanvas();
        editor.Type("a");

        editor.Paste("b\r\nc\u0007\rd\te\u007f");

        Assert.Equal("ab\nc\nd\te", ((TextBlock)editor.Pad.Blocks[0]).Content);
        editor.Undo();
        Assert.Equal("a", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void A_cursor_move_ends_a_run_of_typing_and_deleting_is_another_run()
    {
        PadEditor editor = OnCanvas();
        editor.Type("abc");
        editor.Move(PadDirection.Left);
        editor.Type("x");
        editor.Type("y");
        editor.Backspace();
        editor.Backspace();
        string Content() => ((TextBlock)editor.Pad.Blocks[0]).Content;
        Assert.Equal("abc", Content());

        editor.Undo();
        Assert.Equal("abxyc", Content());
        Assert.Equal(4, Caret(editor).Offset);
        editor.Undo();
        Assert.Equal("abc", Content());
        Assert.Equal(2, Caret(editor).Offset);
        editor.Undo();
        Assert.Empty(editor.Pad.Blocks);
        Assert.False(editor.Undo());
    }

    [Fact]
    public void Deleting_takes_graphemes_words_and_selections()
    {
        PadEditor editor = Open(Text("one two e\u0301")).Into();
        string Content() => ((TextBlock)editor.Pad.Blocks[0]).Content;

        editor.ToEnd();
        editor.Backspace();
        Assert.Equal("one two ", Content());
        editor.DeleteWordLeft();
        Assert.Equal("one ", Content());
        editor.ToStart();
        editor.DeleteWordRight();
        Assert.Equal(string.Empty, Content());
        Assert.False(editor.Delete());
        Assert.False(editor.Backspace());

        editor.Type("abcd");
        editor.Move(PadDirection.Left, extend: true);
        editor.Move(PadDirection.Left, extend: true);
        editor.Type("X");
        Assert.Equal("abX", Content());
    }

    [Fact]
    public void Enter_in_a_text_block_keeps_the_indentation_and_Tab_indents()
    {
        PadEditor editor = Open(Text("  ab\ncd")).Into();
        string Content() => ((TextBlock)editor.Pad.Blocks[0]).Content;

        editor.Home();
        editor.Move(PadDirection.Right);
        editor.Move(PadDirection.Right);
        editor.Move(PadDirection.Right);
        editor.Enter();
        Assert.Equal("  a\n  b\ncd", Content());

        editor.ToStart();
        editor.Move(PadDirection.Down, extend: true);
        editor.Move(PadDirection.Down, extend: true);
        Assert.True(editor.Tab());
        Assert.Equal("    a\n    b\ncd", Content());
        editor.Tab(back: true);
        editor.Tab(back: true);
        Assert.Equal("a\nb\ncd", Content());
        Assert.False(editor.Tab(back: true));
    }

    [Fact]
    public void Enter_in_an_item_splits_it_and_its_children_stay_after()
    {
        PadEditor editor = InItem(ListOf((0, "abcd"), (1, "child")), 0, 2);

        editor.Enter();

        Assert.Equal("0ab,1cd,1child", Items(editor));
        Assert.Equal((TextPlace.Item(1), 0), (Caret(editor).Place, Caret(editor).Offset));
    }

    [Fact]
    public void Enter_in_an_empty_nested_item_takes_it_out()
    {
        PadEditor editor = InItem(ListOf((0, "a"), (1, "b")), 1, 1);

        editor.Enter();
        Assert.Equal("0a,1b,1", Items(editor));
        editor.Enter();
        Assert.Equal("0a,1b,0", Items(editor));
        editor.NewLine();
        editor.Type("x");
        Assert.Equal("0a,1b,0\nx", Items(editor));
    }

    [Fact]
    public void Backspace_and_Delete_join_items_and_lower_the_levels_that_would_jump()
    {
        PadEditor editor = InItem(ListOf((0, "a"), (1, "b"), (2, "c"), (2, "d")), 1, 0);

        editor.Backspace();
        Assert.Equal("0ab,1c,1d", Items(editor));
        Assert.Equal(1, Caret(editor).Offset);

        editor.ToEnd();
        editor.Delete();
        Assert.Equal("0abc,1d", Items(editor));
        Assert.Equal(2, Caret(editor).Offset);
    }

    [Fact]
    public void Levels_change_with_the_children_and_at_most_one_below_the_item_before()
    {
        PadEditor editor = ListOf((0, "a"), (0, "b"), (1, "c"), (0, "d")).Into();
        Assert.False(editor.Tab());
        editor.Move(PadDirection.Down);

        Assert.True(editor.Tab());
        Assert.Equal("0a,1b,2c,0d", Items(editor));
        Assert.False(editor.Tab());
        Assert.True(editor.Rearrange(PadDirection.Left));
        Assert.Equal("0a,0b,1c,0d", Items(editor));
        Assert.False(editor.Tab(back: true));
    }

    [Fact]
    public void Items_move_among_their_siblings_with_their_children()
    {
        PadEditor editor = ListOf((0, "a"), (1, "a1"), (0, "b"), (0, "c"), (1, "c1")).Into();

        Assert.False(editor.Rearrange(PadDirection.Up));
        Assert.True(editor.Rearrange(PadDirection.Down));
        Assert.Equal("0b,0a,1a1,0c,1c1", Items(editor));
        Assert.Equal(1, ((ItemCursor)editor.Cursor).Item);
        editor.Rearrange(PadDirection.Down);
        Assert.Equal("0b,0c,1c1,0a,1a1", Items(editor));
        Assert.False(editor.Rearrange(PadDirection.Down));
        editor.Move(PadDirection.Right);
        Assert.False(editor.Rearrange(PadDirection.Up));

        editor.Home();
        editor.Move(PadDirection.Down, extend: true);
        editor.Rearrange(PadDirection.Down);
        Assert.Equal("0a,1a1,0b,0c,1c1", Items(editor));
    }

    [Fact]
    public void Insert_adds_an_item_below_the_children()
    {
        PadEditor editor = ListOf((0, "a"), (1, "b"), (0, "c")).Into();

        editor.Insert();

        Assert.Equal("0a,1b,0,0c", Items(editor));
        Assert.Equal(TextPlace.Item(2), Caret(editor).Place);
    }

    [Fact]
    public void Delete_removes_items_with_their_children_and_empties_the_last_one()
    {
        PadEditor editor = ListOf((0, "a"), (1, "b"), (0, "c")).Into();

        editor.Delete();
        Assert.Equal("0c", Items(editor));
        editor.Delete();
        Assert.Equal("0", Items(editor));
        Assert.False(editor.Delete());
        Assert.IsType<ItemCursor>(editor.Cursor);
    }

    [Fact]
    public void Typing_on_an_item_or_a_block_does_nothing()
    {
        PadEditor editor = ListOf((0, "a")).Into();

        Assert.False(editor.Type("x"));
        editor.Esc();
        Assert.False(editor.Type("x"));
        editor.Move(PadDirection.Left);
        Assert.False(editor.Type("x"));
        Assert.False(editor.Paste("x"));
        Assert.False(editor.Delete());
    }

    [Fact]
    public void A_block_is_pasted_from_the_top_left_selected_cell_and_typing_goes_into_the_current_one()
    {
        PadEditor editor = SmallGrid().Into();
        editor.Move(PadDirection.Right);
        editor.Move(PadDirection.Down);
        editor.Move(PadDirection.Up, extend: true);
        editor.Move(PadDirection.Left, extend: true);

        editor.Paste("x\ty\r\n");
        Assert.Equal("x,y;c,d;e,f", Cells(editor));
        Assert.True(editor.Cursor is GridCursor { All: false, Row: 0, Column: 0, EndRow: 0, EndColumn: 1 });

        editor.Undo();
        editor.Type("y");
        Assert.Equal("a,b;c,y;e,f", Cells(editor));
    }

    [Fact]
    public void A_single_pasted_value_fills_the_selected_cells()
    {
        PadEditor editor = SmallGrid().Into();
        editor.Move(PadDirection.Down, extend: true);
        editor.Paste("x");
        Assert.Equal("x,b;x,d;e,f", Cells(editor));

        editor.SelectAll();
        editor.Paste("z");
        Assert.Equal("z,z;z,z;z,z", Cells(editor));
        Assert.True(editor.Cursor is GridCursor { Row: 0, Column: 0, EndRow: 2, EndColumn: 1 });
        editor.Undo();
        Assert.Equal("x,b;x,d;e,f", Cells(editor));
    }

    [Fact]
    public void A_pasted_block_adds_the_rows_and_columns_that_the_grid_lacks()
    {
        PadEditor editor = SmallGrid().Into();
        editor.Move(PadDirection.Down);
        editor.Move(PadDirection.Down);
        editor.Move(PadDirection.Right);

        editor.Paste("1\t2\n3");
        Assert.Equal("a,b,;c,d,;e,1,2;,3,", Cells(editor));
        Assert.Equal(3, ((GridBlock)editor.Pad.Blocks[0]).ColumnWidths.Length);

        // The block is selected: the next arrow goes on from its first cell, and Delete clears all of it.
        Assert.True(editor.Cursor is GridCursor { Row: 2, Column: 1, EndRow: 3, EndColumn: 2 });
        editor.Delete();
        Assert.Equal("a,b,;c,d,;e,,;,,", Cells(editor));
        editor.Undo();

        Assert.False(editor.Paste(new string('\t', PadLimits.MaxColumns)));
        Assert.Equal("a,b,;c,d,;e,1,2;,3,", Cells(editor));
    }

    [Fact]
    public void After_a_paste_the_first_cell_of_the_block_is_in_view_until_the_selection_is_extended()
    {
        PadEditor editor = Open(Grid(0, 0, [3], false, ["a"], ["b"]) with { Height = 5 }).Into();
        editor.Paste("1\n2\n3\n4\n5\n6");
        Assert.Equal(0, editor.Layout.Blocks[0].HiddenAbove);
        editor.Move(PadDirection.Up, extend: true);
        Assert.True(editor.Layout.Blocks[0].HiddenAbove > 0);
        Assert.True(editor.Cursor is GridCursor { Row: 0, EndRow: 4 });
    }

    [Fact]
    public void Copied_cells_with_tabs_quotes_and_line_breaks_are_pasted_as_they_were_and_stray_quotes_are_kept()
    {
        PadEditor editor = Open(Grid(0, 0, [null, null], false, ["a\nb", "say \"x\""], ["", ""])).Into();
        editor.Move(PadDirection.Right, extend: true);
        string copied = editor.CopySource()!;
        editor.Move(PadDirection.Down);
        editor.Paste(copied);
        editor.Move(PadDirection.Down);
        ImmutableArray<ImmutableArray<string>> rows = ((GridBlock)editor.Pad.Blocks[0]).Rows;
        Assert.Equal(rows[0].AsEnumerable(), rows[1].AsEnumerable());

        editor.Paste("5\" pipe\tx");
        Assert.Equal(["5\" pipe", "x"], ((GridBlock)editor.Pad.Blocks[0]).Rows[1].AsEnumerable());
    }

    [Fact]
    public void Typing_on_a_cell_replaces_its_text()
    {
        PadEditor editor = SmallGrid().Into();

        editor.Type("x");
        editor.Type("y");

        Assert.Equal("xy,b;c,d;e,f", Cells(editor));
        Assert.Equal((TextPlace.Cell(0, 0), 2), (Caret(editor).Place, Caret(editor).Offset));
        editor.Undo();
        Assert.Equal("a,b;c,d;e,f", Cells(editor));
        Assert.IsType<GridCursor>(editor.Cursor);
    }

    [Fact]
    public void Inside_a_cell_Enter_goes_below_and_Tab_to_the_next_one_with_all_selected()
    {
        PadEditor editor = SmallGrid().Into().IntoText();

        editor.Enter();
        Assert.Equal((TextPlace.Cell(1, 0), 1), (Caret(editor).Place, Caret(editor).Offset));
        editor.Tab();
        Assert.Equal((TextPlace.Cell(1, 1), 1, 0), (Caret(editor).Place, Caret(editor).Offset, Caret(editor).Anchor));
        editor.Tab(back: true);
        editor.Tab(back: true);
        Assert.Equal(TextPlace.Cell(0, 1), Caret(editor).Place);
        editor.Tab(back: true);
        Assert.False(editor.Tab(back: true));
        editor.Enter();
        editor.Enter();
        Assert.False(editor.Enter());
        editor.NewLine();
        editor.Type("g");
        Assert.Equal("a,b;c,d;e\ng,f", Cells(editor));
    }

    [Fact]
    public void Rows_and_columns_are_inserted_removed_and_moved()
    {
        PadEditor editor = SmallGrid().Into();

        editor.Insert();
        Assert.Equal("a,b;,;c,d;e,f", Cells(editor));
        Assert.IsType<GridCursor>(editor.Cursor);
        editor.RemoveRow();
        editor.InsertColumn();
        Assert.Equal("a,,b;c,,d;e,,f", Cells(editor));
        Assert.Equal("2,2,", Widths(editor));
        editor.RemoveColumn();
        editor.Home();
        editor.Rearrange(PadDirection.Right);
        Assert.Equal("b,a;d,c;f,e", Cells(editor));
        Assert.Equal(",2", Widths(editor));
        editor.Rearrange(PadDirection.Down);
        Assert.Equal("b,a;f,e;d,c", Cells(editor));
        Assert.False(editor.Rearrange(PadDirection.Down));
    }

    [Fact]
    public void The_header_row_does_not_move_and_nothing_moves_above_it()
    {
        PadEditor editor = SmallGrid(header: true).Into();

        Assert.False(editor.Rearrange(PadDirection.Down));
        editor.Move(PadDirection.Down);
        Assert.False(editor.Rearrange(PadDirection.Up));
        editor.ToggleHeader();
        Assert.True(editor.Rearrange(PadDirection.Up));
        Assert.Equal("c,d;a,b;e,f", Cells(editor));
    }

    [Fact]
    public void The_last_row_and_column_stay_and_widths_can_be_set()
    {
        PadEditor editor = Open(Grid(0, 0, [null], false, ["a"])).Into();

        Assert.False(editor.RemoveRow());
        Assert.False(editor.RemoveColumn());
        Assert.True(editor.SetColumnWidth(4));
        Assert.False(editor.SetColumnWidth(4));
        Assert.False(editor.SetColumnWidth(0));
        Assert.Equal("[x=0,y=0,cols=\"1*4\"]\n|===\n|a\n|===", Source(editor));
    }

    [Fact]
    public void Delete_and_Backspace_clear_the_selected_cells()
    {
        PadEditor editor = SmallGrid().Into();
        editor.Move(PadDirection.Down, extend: true);
        editor.Move(PadDirection.Right, extend: true);

        Assert.True(editor.Backspace());

        Assert.Equal(",;,;e,f", Cells(editor));
        Assert.False(editor.Delete());
    }

    [Fact]
    public void Copy_gives_text_items_cells_or_the_block_without_its_place()
    {
        PadEditor list = ListOf((0, "a"), (1, "b\nc"), (0, "d")).Into();
        Assert.Equal("a\n  b\n  c", list.CopySource());
        list.Enter();
        Assert.Null(list.CopySource());
        list.Home(extend: true);
        Assert.Equal("a", list.CopySource());

        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["a\tb", "say \"x\""], ["c\nd", "e"])).Into();
        grid.Move(PadDirection.Down, extend: true);
        grid.Move(PadDirection.Right, extend: true);
        Assert.Equal("\"a\tb\"\t\"say \"\"x\"\"\"\n\"c\nd\"\te", grid.CopySource());

        PadEditor block = Open(Text("body", 3, 4, w: 20, caption: "Cap"));
        block.PlaceAt(new PadPoint(5, 5));
        Assert.Equal(".Cap\n[w=20]\n****\nbody\n****", block.CopySource());
    }

    [Fact]
    public void Cut_copies_and_removes()
    {
        PadEditor editor = ListOf((0, "a"), (0, "b")).Into();

        Assert.Equal("a", editor.Cut());
        Assert.Equal("0b", Items(editor));
        editor.Enter();
        Assert.Null(editor.Cut());
        editor.Home(extend: true);
        Assert.Equal("b", editor.Cut());
        Assert.Equal("0", Items(editor));
    }

    [Fact]
    public void A_block_is_removed_captioned_and_fitted()
    {
        PadEditor editor = Open(Text("abc", w: 10, h: 5), Text("other", 20, 0));
        editor.PlaceAt(new PadPoint(2, 2));

        editor.SetCaption("T\nx");
        Assert.Equal("T x", editor.Pad.Blocks[0].Caption);
        editor.FitToContent();
        Assert.StartsWith(".T x\n[x=0,y=0]\n", Source(editor));
        Assert.False(editor.FitToContent());
        Assert.True(editor.Delete());
        Assert.Single(editor.Pad.Blocks);
        Assert.IsType<CanvasCursor>(editor.Cursor);
        editor.Undo();
        Assert.Equal(2, editor.Pad.Blocks.Length);
    }

    [Fact]
    public void New_blocks_go_inside()
    {
        PadEditor grid = OnCanvas(1, 1);
        grid.NewGrid();
        Assert.Equal("[x=0,y=0,cols=\"10,10\"]\n|===\n| |\n| |\n|===", Source(grid));
        Assert.Equal(TextPlace.Cell(0, 0), Caret(grid).Place);
        Assert.Equal(new PadPoint(1, 1), grid.Layout.CursorCell);

        PadEditor list = OnCanvas(1, 1);
        list.NewList();
        Assert.Equal("[x=0,y=0]\n* {empty}", Source(list));

        PadEditor text = OnCanvas(1, 1);
        text.NewText();
        Assert.Equal("[x=0,y=0]\n****\n****", Source(text));
    }

    [Fact]
    public void A_block_made_and_never_filled_leaves_no_step()
    {
        PadEditor editor = Open(Text("keep", 20, 0));
        editor.PlaceAt(new PadPoint(5, 5));
        editor.Type("a");
        editor.Undo();
        editor.Redo();
        editor.Undo();
        string before = editor.Pad.Text;

        editor.NewList();
        editor.Esc();
        Assert.Equal(2, editor.Pad.Blocks.Length);
        editor.Esc();
        editor.Move(PadDirection.Left);
        editor.Move(PadDirection.Left);

        Assert.Equal(before, editor.Pad.Text);
        Assert.False(editor.CanUndo);
        Assert.True(editor.CanRedo);
        Assert.IsType<CanvasCursor>(editor.Cursor);
    }

    [Fact]
    public void A_block_left_empty_is_removed_and_undo_brings_it_back()
    {
        PadEditor editor = Open(Text("a", 0, 0), Text("other", 20, 0)).Into();
        editor.Delete();
        editor.Esc();
        Assert.Equal(2, editor.Pad.Blocks.Length);

        editor.Jump(PadDirection.Right);

        Assert.Single(editor.Pad.Blocks);
        Assert.Equal(new OnBlockCursor(2, new PadPoint(21, 1)), editor.Cursor);
        editor.Undo();
        Assert.Equal(2, editor.Pad.Blocks.Length);
        Assert.Equal(string.Empty, ((TextBlock)editor.Pad.Blocks[0]).Content);
        editor.Undo();
        Assert.Equal("a", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void An_empty_block_that_was_only_passed_over_stays()
    {
        PadEditor editor = Open(Text(string.Empty, 5, 0));
        editor.PlaceAt(new PadPoint(4, 1));
        for (int step = 0; step < 5; step++)
        {
            editor.Move(PadDirection.Right);
        }

        Assert.Equal(At(9, 1), editor.Cursor);
        Assert.Single(editor.Pad.Blocks);
    }

    [Fact]
    public void Undo_keeps_500_steps()
    {
        PadEditor editor = Open(List(0, 0, (0, "a"))).Into();
        for (int step = 0; step < 600; step++)
        {
            editor.Enter();
            editor.Type("x");
            editor.Esc();
        }

        int steps = 0;
        while (editor.Undo())
        {
            steps++;
        }

        Assert.Equal(500, steps);
    }

    [Fact]
    public void Changed_tells_whether_the_pad_changed()
    {
        PadEditor editor = OnCanvas();
        var changes = new List<bool>();
        editor.Changed += changes.Add;

        editor.Move(PadDirection.Right);
        editor.Type("a");
        editor.Esc();
        editor.Undo();
        editor.Esc();

        Assert.Equal([false, true, false, true], changes);
    }

    [Fact]
    public void An_operation_past_the_limits_does_nothing()
    {
        PadEditor editor = OnCanvas(-PadLimits.MaxCoordinate, 0);
        Assert.False(editor.Type("a"));

        editor = OnCanvas();
        Assert.False(editor.Type(new string('a', PadLimits.MaxBytes)));
        Assert.Empty(editor.Pad.Blocks);
        Assert.Equal(At(5, 3), editor.Cursor);
    }

    [Fact]
    public void A_pad_changed_outside_keeps_the_cursor_with_the_block_at_the_same_place()
    {
        PadEditor editor = Open(Text("one", 0, 0), Text("hello", 0, 10)).Into(1);
        editor.ToEnd();
        Pad changed = PadAssert.Read(":termex-scratchpad: 1\n\n[x=0,y=0]\n****\none\n****\n\n[x=3,y=12]\n****\nhi\n****\n");

        Assert.True(editor.Replace(changed));
        Assert.Equal((2, 2), (Caret(editor).Block, Caret(editor).Offset));
        Assert.False(editor.Replace(changed));

        Assert.True(editor.Undo());
        Assert.Equal(5, Caret(editor).Offset);
        Assert.True(editor.Redo());

        Pad other = PadAssert.Read(":termex-scratchpad: 1\n\n[x=0,y=0]\n****\none\n****\n\n[x=30,y=30]\n* item\n");
        PadPoint cell = editor.Layout.CursorCell;
        editor.Replace(other);
        Assert.Equal(new CanvasCursor(cell), editor.Cursor);
    }

    [Fact]
    public void An_empty_block_with_a_caption_stays_when_the_cursor_leaves_it()
    {
        var editor = new PadEditor(Pad.Empty("\n"));
        editor.NewText();
        editor.SetCaption("Later");
        editor.Esc();
        editor.PlaceAt(new PadPoint(50, 50));

        Assert.Equal("Later", Assert.Single(editor.Pad.Blocks).Caption);
    }
}
