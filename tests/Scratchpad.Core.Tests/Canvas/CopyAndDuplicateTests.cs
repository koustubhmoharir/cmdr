using Mdedit.Core.Tables;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Ctrl+C copies the text as it is shown, Alt+C the source; Ctrl+D copies rows below them; the commands of an item or cell inside its text.</summary>
public sealed class CopyAndDuplicateTests
{
    private static string Rows(PadEditor editor) => string.Join(" / ", ((GridBlock)editor.Pad.Blocks[0]).Rows.Select(row => string.Join('|', row)));

    [Fact]
    public void Plain_copy_of_a_text_is_what_is_shown_and_the_source_keeps_its_markup()
    {
        PadEditor text = Open(Text("a *b* `c` d")).Into();
        text.SelectAll();
        Assert.Equal("a b c d", text.CopyText());
        Assert.Equal("a *b* `c` d", text.CopySource());
    }

    [Fact]
    public void A_colour_is_in_the_source_only()
    {
        PadEditor text = Open(Text("a [.red]#b# c")).Into();
        text.SelectAll();
        Assert.Equal("a b c", text.CopyText());
        Assert.Equal("a [.red]#b# c", text.CopySource());
    }

    [Fact]
    public void Items_keep_two_blanks_for_each_level_in_both_copies()
    {
        PadEditor list = Open(List(0, 10, (0, "one"), (1, "two *x*"))).Into();
        list.SelectAll();
        Assert.Equal("one\n  two x", list.CopyText());
        Assert.Equal("one\n  two *x*", list.CopySource());
    }

    [Fact]
    public void Cells_are_tab_separated_and_quoted_in_both_copies()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["*a*", "b"], ["c\nd", "e\"q"])).Into();
        grid.Move(PadDirection.Down, extend: true);
        grid.Move(PadDirection.Right, extend: true);
        Assert.Equal("a\tb\n\"c\nd\"\t\"e\"\"q\"", grid.CopyText());
        Assert.Equal("*a*\tb\n\"c\nd\"\t\"e\"\"q\"", grid.CopySource());
    }

    [Fact]
    public void A_block_copies_its_shown_content_without_its_caption_and_its_source_with_the_caption()
    {
        PadEditor block = Open(Text("*body*", 3, 4, w: 20, caption: "Cap"));
        block.PlaceAt(new PadPoint(5, 5));
        Assert.Equal("body", block.CopyText());
        Assert.Equal(".Cap\n[w=20]\n****\n*body*\n****", block.CopySource());
    }

    [Fact]
    public void Plain_text_pasted_back_is_the_same_text_as_the_shown_one()
    {
        PadEditor source = Open(Text("a *b*")).Into();
        source.SelectAll();
        string plain = source.CopyText()!;

        PadEditor target = Open(Text(string.Empty)).Into();
        Assert.True(target.Paste(plain));
        Assert.Equal("a b", ((TextBlock)target.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Duplicate_rows_copies_the_row_of_the_cursor_below_it_and_keeps_the_cursor()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["a", "b"], ["c", "d"], ["e", "f"])).Into();
        grid.Move(PadDirection.Down);

        Assert.True(grid.DuplicateRows());
        Assert.Equal("a|b / c|d / c|d / e|f", Rows(grid));
        Assert.True(grid.Cursor is GridCursor { Row: 1, Column: 0, EndRow: 1 });

        Assert.True(grid.Undo());
        Assert.Equal("a|b / c|d / e|f", Rows(grid));
    }

    [Fact]
    public void Duplicate_rows_copies_a_selection_of_rows_below_its_last_row()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["a", "b"], ["c", "d"], ["e", "f"], ["g", "h"])).Into();
        grid.Move(PadDirection.Down);
        grid.Move(PadDirection.Down, extend: true);

        Assert.True(grid.DuplicateRows());
        Assert.Equal("a|b / c|d / e|f / c|d / e|f / g|h", Rows(grid));
        Assert.True(grid.Cursor is GridCursor { Row: 1, EndRow: 2 });
    }

    [Fact]
    public void The_header_row_is_refused_with_a_message_and_nothing_changes()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], true, ["h1", "h2"], ["c", "d"])).Into();
        Assert.False(grid.DuplicateRows());
        Assert.Equal(TableEdit.HeaderCannotBeDuplicated, grid.LastEditError);
        Assert.Equal("h1|h2 / c|d", Rows(grid));

        grid.Move(PadDirection.Up, extend: true);
        Assert.False(grid.DuplicateRows());
        Assert.Equal("h1|h2 / c|d", Rows(grid));
    }

    [Fact]
    public void Duplicate_rows_from_inside_a_cell_copies_its_row_and_keeps_the_caret_in_the_cell()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["a", "b"], ["c", "d"])).Into();
        grid.Move(PadDirection.Down);
        grid.Enter();
        Assert.True(grid.Cursor is TextCursor { Place.Kind: TextPlaceKind.Cell, Place.Row: 1 });

        Assert.True(grid.DuplicateRows());
        Assert.Equal("a|b / c|d / c|d", Rows(grid));
        Assert.True(grid.Cursor is TextCursor { Place.Kind: TextPlaceKind.Cell, Place.Row: 1 });
    }

    [Fact]
    public void Duplicate_rows_that_would_make_the_scratchpad_too_large_is_refused_without_a_message()
    {
        string big = new('x', PadLimits.MaxBytes / 2 + 1000);
        PadEditor grid = Open(Grid(0, 0, [null], false, [big], ["y"])).Into();
        grid.GoTo(grid.Pad.Blocks[0].Id);
        grid.Enter();
        Assert.False(grid.DuplicateRows());
        Assert.Null(grid.LastEditError);
        Assert.Equal(2, ((GridBlock)grid.Pad.Blocks[0]).Rows.Length);
    }

    [Fact]
    public void A_list_item_inside_its_text_is_moved_inserted_and_removed_as_the_item()
    {
        PadEditor list = Open(List(0, 10, (0, "one"), (0, "two"), (0, "three"))).Into();
        // The caret goes to the new item, and after a removal to the item that takes its place.
        Assert.True(list.NewItem(above: false));
        Assert.Equal(new[] { "one", string.Empty, "two", "three" }, Items(list));

        Assert.True(list.RemoveItem());
        Assert.Equal(new[] { "one", "two", "three" }, Items(list));

        Assert.True(list.MoveItem(down: true));
        Assert.Equal(new[] { "one", "three", "two" }, Items(list));

        Assert.True(list.NewItem(above: true));
        Assert.Equal(new[] { "one", "three", string.Empty, "two" }, Items(list));
    }

    [Fact]
    public void A_cell_inside_its_text_moves_its_row_and_column_and_clears_its_cells()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["a", "b"], ["c", "d"])).Into();
        grid.Enter();
        Assert.True(grid.Cursor is TextCursor { Place.Kind: TextPlaceKind.Cell });

        Assert.True(grid.MoveRow(down: true));
        Assert.Equal("c|d / a|b", Rows(grid));

        Assert.True(grid.MoveColumn(right: true));
        Assert.Equal("d|c / b|a", Rows(grid));

        // The cursor is on the cell that moved to the second row and the second column.
        Assert.True(grid.ClearCells());
        Assert.Equal("d|c / b|", Rows(grid));
    }

    private static string[] Items(PadEditor editor) => ((ListBlock)editor.Pad.Blocks[0]).Items.Select(item => item.Text).ToArray();
}
