using Mdedit.Core.Render;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class LayoutTests
{
    private static void Shows(PadEditor editor, params string[] lines) => Assert.Equal(Lines(lines), Picture(editor));

    [Fact]
    public void The_pictures_of_the_design()
    {
        PadEditor editor = Open(
            Text("Ship *Friday*, see `notes.txt`.\nSecond line.", 0, 0, 30, caption: "Release plan"),
            Grid(33, 0, [12, 5, 7], true, ["Name", "Qty", "Price"], ["*Nut*", "4", "3"]));
        editor.PlaceAt(new PadPoint(0, 10));

        Assert.Equal(
            Lines(
                "╭ Release plan ──────────────╮   ╭────────────┬─────┬───────╮",
                "│Ship Friday, see notes.txt. │   │Name        │Qty  │Price  │",
                "│Second line.                │   ├────────────┼─────┼───────┤",
                "╰────────────────────────────╯   │Nut         │4    │3      │",
                "                                 ╰────────────┴─────┴───────╯"),
            Picture(editor, 0, 0, 62, 5));
    }

    [Fact]
    public void A_block_without_a_size_is_as_large_as_its_content()
    {
        Shows(Open(Text("ab")), "╭──╮", "│ab│", "╰──╯");
        Shows(Open(Text(string.Empty)), "╭─╮", "│ │", "╰─╯");
    }

    [Fact]
    public void The_caption_widens_a_block_and_is_cut_in_a_narrow_one()
    {
        Shows(Open(Text("a", caption: "Title")), "╭ Title ╮", "│a      │", "╰───────╯");
        Shows(Open(Text("a", w: 8, caption: "A long title")), "╭ A l… ╮", "│a     │", "╰──────╯");
        Shows(Open(Text("a", w: 5, caption: "Title")), "╭ … ╮", "│a  │", "╰───╯");
        Shows(Open(Text("a", w: 4, caption: "Title")), "╭──╮", "│a │", "╰──╯");
        Shows(Open(Text("a", caption: "漢字")), "╭ 漢字 ╮", "│a     │", "╰──────╯");
        Shows(Open(Text("a", w: 7, caption: "漢字")), "╭ 漢… ╮", "│a    │", "╰─────╯");
    }

    [Fact]
    public void Text_wraps_at_the_width_between_words_and_inside_long_ones()
    {
        Shows(Open(Text("one two three abcdefghij", w: 7)), "╭─────╮", "│one  │", "│two  │", "│three│", "│abcde│", "│fghij│", "╰─────╯");
    }

    [Fact]
    public void Items_have_bullets_by_level_and_wrap_below_their_text()
    {
        ListBlock list = List(0, 0, (0, "alpha beta gamma"), (1, "*two*"), (2, "[x] done"), (3, "d")) with { Width = 14 };

        Shows(
            Open(list),
            "╭────────────╮",
            "│• alpha beta│",
            "│  gamma     │",
            "│  ◦ two     │",
            "│    ▪ [x]   │",
            "│      done  │",
            "│      • d   │",
            "╰────────────╯");
    }

    [Fact]
    public void A_grid_has_lines_between_its_rows_and_wraps_in_columns_with_a_width()
    {
        Shows(
            Open(Grid(0, 0, [null, 5], false, ["a", "one two"], ["longer\nbroken", string.Empty])),
            "╭──────┬─────╮",
            "│a     │one  │",
            "│      │two  │",
            "├──────┼─────┤",
            "│longer│     │",
            "│broken│     │",
            "╰──────┴─────╯");
    }

    [Fact]
    public void A_wider_grid_block_pads_the_last_column_and_a_narrower_one_cuts()
    {
        Shows(Open(Grid(0, 0, [2], false, ["a"]) with { Caption = "Name" }), "╭ Name ╮", "│a     │", "╰──────╯");
        Shows(Open(Grid(0, 0, [3, 3], false, ["abc", "def"]) with { Width = 7 }), "╭───┬─╮", "│abc│d│", "╰───┴─╯");
    }

    [Fact]
    public void An_empty_grid_has_one_empty_row()
    {
        Shows(Open(Grid(0, 0, [2, 2], false)), "╭──┬──╮", "│     │", "╰──┴──╯");
    }

    [Fact]
    public void Rows_that_do_not_fit_are_counted_in_the_bottom_border()
    {
        Shows(Open(Text("1\n2\n3\n4\n5", w: 14, h: 4)), "╭────────────╮", "│1           │", "│2           │", "╰ ▾ 3 more ──╯");
        Shows(Open(Text("1\n2\n3\n4\n5", w: 6, h: 4)), "╭────╮", "│1   │", "│2   │", "╰ ▾ 3╯");
        Shows(Open(Text("1\n2\n3\n4\n5", h: 4)), "╭─╮", "│1│", "│2│", "╰▾╯");
    }

    [Fact]
    public void The_block_scrolls_to_the_cursor_inside_and_back_when_it_leaves()
    {
        PadEditor editor = Open(Text("1\n2\n3\n4\n5", w: 22, h: 4, caption: "Numbers")).Into();
        editor.ToEnd();

        Shows(editor, "╭ Numbers ▴ 3 more ──╮", "│4                   │", "│5                   │", "╰────────────────────╯");
        Assert.Equal(new PadPoint(2, 2), editor.Layout.CursorCell);

        editor.Move(PadDirection.Up);
        Shows(editor, "╭ Numbers ▴ 3 more ──╮", "│4                   │", "│5                   │", "╰────────────────────╯");
        editor.Move(PadDirection.Up);
        Shows(editor, "╭ Numbers ▴ 2 more ──╮", "│3                   │", "│4                   │", "╰ ▾ 1 more ──────────╯");

        editor.Esc();
        Shows(editor, "╭ Numbers ───────────╮", "│1                   │", "│2                   │", "╰ ▾ 3 more ──────────╯");
    }

    [Fact]
    public void A_grid_scrolls_sideways_to_the_cell()
    {
        PadEditor editor = Open(Grid(0, 0, [4, 4, 4], false, ["aaaa", "bbbb", "cccc"]) with { Width = 8 }).Into();
        Shows(editor, "╭────┬─╮", "│aaaa│b│", "╰────┴─╯");

        editor.End();
        Shows(editor, "╭─┬────╮", "│b│cccc│", "╰─┴────╯");
    }

    [Fact]
    public void The_text_inside_shows_its_source_and_the_rest_stays_formatted()
    {
        PadEditor editor = Open(List(0, 0, (0, "*one*"), (0, "*two*"))).Into();
        Shows(editor, "╭─────╮", "│• one│", "│• two│", "╰─────╯");

        editor.Enter();
        Shows(editor, "╭────────╮", "│• *one* │", "│• two   │", "╰────────╯");

        PadCell[] row = [.. editor.Layout.Blocks[0].Row(1)];
        Assert.Equal(PadCellKind.Source, row[3].Kind);
        Assert.Equal(PadCellFlags.Current, row[3].Flags);
        Assert.Equal(PadCellKind.Content, editor.Layout.Blocks[0].Row(2)[3].Kind);
    }

    [Fact]
    public void Source_keeps_every_character_and_has_room_for_the_caret()
    {
        PadEditor editor = Open(Text("a  b\tc\0d\u200Be  ")).Into();
        editor.ToEnd();

        Shows(editor, "╭────────────────╮", "│a  b    c␀d \u200Be   │", "╰────────────────╯");
        Assert.Equal(new PadPoint(16, 1), editor.Layout.CursorCell);
    }

    [Fact]
    public void A_blank_at_a_wrap_stays_on_its_row_and_a_full_row_leaves_the_caret_a_new_one()
    {
        PadEditor editor = Open(Text("abc de", w: 6)).Into();
        Shows(editor, "╭────╮", "│abc │", "│de  │", "╰────╯");

        PadEditor full = Open(Text("abcd", w: 6)).Into();
        full.ToEnd();
        Shows(full, "╭────╮", "│abcd│", "│    │", "╰────╯");
        Assert.Equal(new PadPoint(1, 2), full.Layout.CursorCell);
    }

    [Fact]
    public void Wide_characters_are_never_cut()
    {
        Shows(Open(Text("漢字漢", w: 7)), "╭─────╮", "│漢字 │", "│漢   │", "╰─────╯");
        Shows(Open(Text("e\u0301 \U0001F468\u200D\U0001F469\u200D\U0001F467")), "╭────╮", "│e\u0301 \U0001F468\u200D\U0001F469\u200D\U0001F467│", "╰────╯");
        Shows(Open(Grid(0, 0, [3, 3], false, ["abc", "漢字"]) with { Width = 7 }), "╭───┬─╮", "│abc│ │", "│   │ │", "╰───┴─╯");
        Shows(Open(Grid(0, 0, [1], false, ["漢"])), "╭─╮", "│ │", "╰─╯");
    }

    [Fact]
    public void The_header_and_attribute_lines_and_other_blocks_do_not_show()
    {
        Pad pad = PadAssert.Read("= Title\n:termex-scratchpad: 1\n\n[x=0,y=0]\n****\n[source]\nx <<other>>\n****\n");
        var editor = new PadEditor(pad);

        Assert.DoesNotContain("Title", Picture(editor));
        Assert.DoesNotContain("source", Picture(editor));
    }

    [Fact]
    public void Blocks_are_drawn_in_file_order_and_the_current_one_last()
    {
        PadEditor editor = Open(Text("aaaa", 0, 0), Text("bbbb", 3, 1));
        editor.PlaceAt(new PadPoint(0, 10));
        Assert.Equal(Lines("╭────╮", "│aa╭────╮", "╰──│bbbb│", "   ╰────╯"), Picture(editor, 0, 0, 9, 4));

        editor.GoTo(editor.Pad.Blocks[0].Id);
        Assert.Equal(Lines("╭────╮", "│aaaa│──╮", "╰────╯bb│", "   ╰────╯"), Picture(editor, 0, 0, 9, 4));
        Assert.Equal(editor.Pad.Blocks[0].Id, editor.Layout.BlockAt(new PadPoint(3, 1))!.Id);
    }

    [Fact]
    public void The_border_shows_where_the_cursor_is()
    {
        PadEditor editor = Open(Text("ab\ncd"));
        string Coloured() => string.Join('/', Enumerable.Range(0, 4).Select(row => string.Concat(
            editor.Layout.Blocks[0].Row(row).Select(cell => cell.Kind == PadCellKind.CursorBorder ? "#" : "."))));

        editor.PlaceAt(new PadPoint(0, 1));
        Assert.Equal("#.../#.../#.../#...", Coloured());
        editor.PlaceAt(new PadPoint(3, 3));
        Assert.Equal("...#/...#/...#/####", Coloured());
        editor.PlaceAt(new PadPoint(1, 1));
        Assert.Equal("####/#..#/#..#/####", Coloured());
    }

    [Fact]
    public void The_current_item_and_the_selected_cells_are_marked()
    {
        PadEditor editor = Open(Grid(0, 0, [1, 1], true, ["a", "b"], ["c", "d"])).Into();
        editor.Move(PadDirection.Right, extend: true);
        PadBlockView view = editor.Layout.Blocks[0];

        Assert.Equal(PadCellFlags.Selected | PadCellFlags.Header, view.Row(1)[1].Flags);
        Assert.Equal(PadCellFlags.Current | PadCellFlags.Selected | PadCellFlags.Header, view.Row(1)[3].Flags);
        Assert.Equal(PadCellFlags.None, view.Row(3)[1].Flags);
        Assert.Equal(StyleRole.TableBorder, view.Row(1)[2].Style.Role);
    }

    [Fact]
    public void Only_the_changed_text_is_parsed_again()
    {
        PadEditor editor = Open(List(0, 0, (0, "a"), (0, "b"), (0, "c")), Text("other", 20, 0));
        _ = editor.Layout;
        Assert.Equal(4, editor.ParseCount);

        editor.Into().Enter();
        editor.Type("x");
        _ = editor.Layout;
        Assert.Equal(4, editor.ParseCount);

        editor.Esc();
        _ = editor.Layout;
        Assert.Equal(5, editor.ParseCount);
    }
}
