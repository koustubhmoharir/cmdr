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
        Shows(editor, "╭┸Numbers ───────────╮", "┥1                   ┝", "│2                   │", "╰┰▾ 3 more ──────────╯");
    }

    [Fact]
    public void A_grid_scrolls_sideways_to_the_cell()
    {
        PadEditor editor = Open(Grid(0, 0, [4, 4, 4], false, ["aaaa", "bbbb", "cccc"]) with { Width = 8 }).Into();
        Shows(editor, "╭━━━━┬─╮", "┃aaaa┃b│", "╰━━━━┴─╯");

        editor.End();
        Shows(editor, "╭─┬━━━━╮", "│b┃cccc┃", "╰─┴━━━━╯");
    }

    [Fact]
    public void The_text_inside_shows_its_source_and_the_rest_stays_formatted()
    {
        PadEditor editor = Open(List(0, 0, (0, "*one*"), (0, "*two*"))).Into();
        Shows(editor, "╭─────╮", "│• one│", "│• two│", "╰─────╯");

        editor.Enter();
        editor.ToggleSource();
        Shows(editor, "╭────────╮", "│• *one* │", "│• two   │", "╰────────╯");

        PadCell[] row = [.. editor.Layout.Blocks[0].Row(1)];
        Assert.Equal(PadCellKind.Source, row[3].Kind);
        Assert.Equal(PadCellFlags.None, row[3].Flags);
        Assert.Equal(PadCellKind.Content, editor.Layout.Blocks[0].Row(2)[3].Kind);
    }

    [Fact]
    public void Source_keeps_every_character_and_has_room_for_the_caret()
    {
        PadEditor editor = Open(Text("a  b\tc\0d\u200Be  ")).Into();
        editor.ToggleSource();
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
        Assert.Equal(Lines("╭┸───╮", "┥aaaa┝──╮", "╰┰───╯bb│", "   ╰────╯"), Picture(editor, 0, 0, 9, 4));
        Assert.Equal(editor.Pad.Blocks[0].Id, editor.Layout.BlockAt(new PadPoint(3, 1))!.Id);
    }

    [Fact]
    public void The_border_shows_where_the_cursor_is()
    {
        PadEditor editor = Open(Text("ab\ncd"));
        string Coloured() => string.Join('/', Enumerable.Range(0, 4).Select(row => string.Concat(
            editor.Layout.Blocks[0].Row(row).Select(cell => cell.Kind switch { PadCellKind.CursorBorder => "#", PadCellKind.CursorLine => "*", _ => "." }))));

        editor.PlaceAt(new PadPoint(0, 1));
        Assert.Equal("*.../*.../*.../*...", Coloured());
        editor.PlaceAt(new PadPoint(3, 3));
        Assert.Equal("...*/...*/...*/****", Coloured());
        editor.PlaceAt(new PadPoint(1, 1));
        Assert.Equal("#*##/*..*/#..#/#*##", Coloured());
    }

    [Fact]
    public void Notches_show_the_cells_that_the_arrows_lead_to()
    {
        PadEditor editor = Open(Text("abc\ndef\nghi"));
        editor.PlaceAt(new PadPoint(2, 2));

        Shows(editor, "╭─┸─╮", "│abc│", "┥def┝", "│ghi│", "╰─┰─╯");
        Assert.Equal(PadCellKind.CursorLine, editor.Layout.Blocks[0].Row(2)[0].Kind);
    }

    [Fact]
    public void A_notch_where_a_line_of_a_grid_meets_the_edge_keeps_the_junction()
    {
        PadEditor editor = Open(Grid(0, 0, [1, 1], false, ["a", "b"], ["c", "d"]));
        editor.PlaceAt(new PadPoint(2, 2));

        Shows(editor, "╭─╀─╮", "│a│b│", "┽─┼─┾", "│c│d│", "╰─╁─╯");
    }

    [Fact]
    public void A_character_of_the_caption_or_the_overflow_mark_stays_under_a_notch()
    {
        static PadBlockView On(PadEditor editor, int x, int y)
        {
            editor.PlaceAt(new PadPoint(x, y));
            return editor.Layout.Blocks[0];
        }

        PadEditor titled = Open(Text("abcdef", caption: "Title"));
        PadBlockView view = On(titled, 2, 1);
        Shows(titled, "╭ Title ╮", "┥abcdef ┝", "╰─┰─────╯");
        Assert.Equal(PadCellFlags.Notch, view.Row(0)[2].Flags);
        Assert.Equal(PadCellFlags.None, view.Row(0)[3].Flags);

        // A blank beside the caption is border.
        On(titled, 1, 1);
        Shows(titled, "╭┸Title ╮", "┥abcdef ┝", "╰┰──────╯");

        // The second column of a wide character belongs to it.
        PadEditor wide = Open(Text("a", caption: "漢字"));
        view = On(wide, 3, 1);
        Shows(wide, "╭ 漢字 ╮", "┥a     ┝", "╰──┰───╯");
        Assert.Equal(PadCellFlags.Notch, view.Row(0)[2].Flags);
        Assert.Equal(PadCellFlags.None, view.Row(0)[3].Flags);

        PadEditor cut = Open(Text("1\n2\n3\n4\n5", w: 14, h: 4));
        view = On(cut, 2, 1);
        Shows(cut, "╭─┸──────────╮", "┥1           ┝", "│2           │", "╰ ▾ 3 more ──╯");
        Assert.Equal(PadCellFlags.Notch, view.Row(3)[2].Flags);
        Assert.Equal(PadCellKind.Marker, view.Row(3)[2].Kind);
    }

    [Fact]
    public void Ticks_beside_the_block_lengthen_the_side_notches()
    {
        PadEditor editor = Open(Text("abc\ndef"));
        editor.PlaceAt(new PadPoint(1, 2));

        PadTick[] ticks = [.. editor.Layout.Blocks[0].Ticks];
        Assert.Equal([new PadPoint(-1, 2), new PadPoint(5, 2)], ticks.Select(tick => tick.Cell));
        Assert.Equal(["╺", "╸"], ticks.Select(tick => tick.Drawn.Text));
        Assert.All(ticks, tick => Assert.Equal((PadCellKind.CursorLine, PadCellFlags.None), (tick.Drawn.Kind, tick.Drawn.Flags)));

        // They are drawing only.
        Assert.Equal(5, editor.Layout.Blocks[0].Rect.Width);
        Assert.Null(editor.Layout.BlockAt(new PadPoint(5, 2)));
    }

    [Fact]
    public void Only_the_cursor_on_a_block_has_notches()
    {
        static void Plain(PadEditor editor)
        {
            foreach (PadBlockView view in editor.Layout.Blocks)
            {
                Assert.Empty(view.Ticks);
                for (int row = 0; row < view.Rect.Height; row++)
                {
                    Assert.All(view.Row(row), cell =>
                    {
                        Assert.DoesNotContain(cell.Text, "┥┝┸┰┽┾╀╁");
                        Assert.False(cell.Flags.HasFlag(PadCellFlags.Notch));
                    });
                }
            }
        }

        PadEditor list = Open(List(0, 0, (0, "a"), (0, "b")));
        list.PlaceAt(new PadPoint(0, 1));
        Plain(list);
        list.PlaceAt(new PadPoint(0, 10));
        Plain(list);
        list.Into();
        Plain(list);
        list.Enter();
        Plain(list);

        PadEditor grid = Open(Grid(0, 0, [1, 1], false, ["a", "b"])).Into();
        Plain(grid);
    }

    [Fact]
    public void The_bullet_alone_marks_the_current_and_the_selected_items()
    {
        ListBlock list = List(0, 0, (0, "alpha beta gamma"), (0, "two"), (0, "three")) with { Width = 14 };
        PadEditor editor = Open(list).Into();
        string[] Marked()
        {
            PadBlockView view = editor.Layout.Blocks[0];
            return [.. Enumerable.Range(0, view.Rect.Height).SelectMany(row => view.Row(row)
                .Select((cell, column) => (cell, column))
                .Where(drawn => drawn.cell.Flags != PadCellFlags.None)
                .Select(drawn => $"{row},{drawn.column} {drawn.cell.Text} {drawn.cell.Flags}"))];
        }

        // The item wraps: its second row has no mark.
        Assert.Equal(["1,1 • Current"], Marked());
        editor.Move(PadDirection.Down);
        Assert.Equal(["3,1 • Current"], Marked());
        editor.Move(PadDirection.Down, extend: true);
        Assert.Equal(["3,1 • Selected", "4,1 • Current, Selected"], Marked());
    }

    // The lines of the cursor's block as #, those at the cursor itself as *, all other cells as dots.
    private static string Accented(PadEditor editor)
    {
        PadBlockView view = editor.Layout.Blocks[0];
        return Lines([.. Enumerable.Range(0, view.Rect.Height).Select(row => string.Concat(
            view.Row(row).Select(cell => cell.Kind switch { PadCellKind.CursorBorder => "#", PadCellKind.CursorLine => "*", _ => "." })))]);
    }

    private static PadEditor Square() =>
        Open(Grid(0, 0, [1, 1, 1], false, ["a", "b", "c"], ["d", "e", "f"], ["g", "h", "i"]));

    [Fact]
    public void On_a_grid_all_its_lines_show_the_cursor_and_on_an_edge_only_that_side()
    {
        PadEditor editor = Square();
        editor.PlaceAt(new PadPoint(1, 1));

        Assert.Equal(Lines("#*#####", "*.#.#.*", "#######", "#.#.#.#", "#######", "#.#.#.#", "#*#####"), Accented(editor));

        editor.PlaceAt(new PadPoint(0, 1));
        Assert.Equal(Lines("*......", "*......", "*......", "*......", "*......", "*......", "*......"), Accented(editor));
    }

    [Fact]
    public void On_a_cell_all_lines_show_the_cursor_and_those_around_it_are_strong_and_heavy_up_to_the_junctions()
    {
        PadEditor editor = Square().Into();
        Assert.Equal(Lines("#*#####", "*.*.#.#", "#*#####", "#.#.#.#", "#######", "#.#.#.#", "#######"), Accented(editor));
        Shows(editor, "╭━┬─┬─╮", "┃a┃b│c│", "├━┼─┼─┤", "│d│e│f│", "├─┼─┼─┤", "│g│h│i│", "╰─┴─┴─╯");

        editor.Move(PadDirection.Right);
        editor.Move(PadDirection.Down);
        Shows(editor, "╭─┬─┬─╮", "│a│b│c│", "├─┼━┼─┤", "│d┃e┃f│", "├─┼━┼─┤", "│g│h│i│", "╰─┴─┴─╯");
        Assert.Equal(Lines("#######", "#.#.#.#", "###*###", "#.*.*.#", "###*###", "#.#.#.#", "#######"), Accented(editor));

        editor.Enter();
        Assert.IsType<TextCursor>(editor.Cursor);
        Assert.Contains("┃e", Picture(editor), StringComparison.Ordinal);
    }

    [Fact]
    public void The_heavy_lines_of_a_cell_follow_the_size_of_the_block_and_its_scrolling()
    {
        // The last column is padded to the block's width.
        PadEditor wide = Open(Grid(0, 0, [1, 1], false, ["a", "b"], ["c", "d"]) with { Width = 9 }).Into();
        wide.Move(PadDirection.Right);
        Shows(wide, "╭─┬━━━━━╮", "│a┃b    ┃", "├─┼━━━━━┤", "│c│d    │", "╰─┴─────╯");

        PadEditor sideways = Open(Grid(0, 0, [4, 4, 4], false, ["aaaa", "bbbb", "cccc"], ["d", "e", "f"]) with { Width = 8 }).Into();
        sideways.Move(PadDirection.Right);
        Shows(sideways, "╭─┬━━━━╮", "│a┃bbbb┃", "├─┼━━━━┤", "│ │e   │", "╰─┴────╯");

        // The border is the line of a cell that is scrolled to it.
        PadEditor down = Open(Grid(0, 0, [9], false, ["a"], ["b"], ["c"]) with { Height = 3 }).Into();
        down.Move(PadDirection.Down);
        Shows(down, "╭ ▴ 2 ━━━━╮", "┃b        ┃", "╰ ▾ 2 ━━━━╯");
    }

    [Fact]
    public void The_lines_around_the_selected_cells_and_around_the_current_one_are_thick()
    {
        string[][] rows = [["a", "b", "c", "d"], ["e", "f", "g", "h"], ["i", "j", "k", "l"], ["m", "n", "o", "p"]];
        PadEditor inner = Open(Grid(0, 0, [1, 1, 1, 1], false, rows)).Into();
        inner.Move(PadDirection.Right);
        inner.Move(PadDirection.Down);
        inner.Move(PadDirection.Right, extend: true);
        inner.Move(PadDirection.Down, extend: true);
        Shows(inner,
            "╭─┬─┬─┬─╮", "│a│b│c│d│", "├─┼━┼━┼─┤", "│e┃f┃g┃h│", "├─┼━┼─┼─┤", "│i┃j│k┃l│", "├─┼━┼━┼─┤", "│m│n│o│p│", "╰─┴─┴─┴─╯");

        inner.SelectAll();
        Shows(inner,
            "╭━┬━┬━┬━╮", "┃a│b│c│d┃", "├─┼━┼─┼─┤", "┃e┃f┃g│h┃", "├─┼━┼─┼─┤", "┃i│j│k│l┃", "├─┼─┼─┼─┤", "┃m│n│o│p┃", "╰━┴━┴━┴━╯");
    }

    [Fact]
    public void Of_a_selection_the_lines_around_the_current_cell_are_in_the_full_colour_and_no_cell_is_marked()
    {
        PadEditor editor = Open(Grid(0, 0, [1, 1], true, ["a", "b"], ["c", "d"])).Into();
        editor.Move(PadDirection.Right, extend: true);
        editor.Move(PadDirection.Down, extend: true);
        PadBlockView view = editor.Layout.Blocks[0];

        Shows(editor, "╭━┬━╮", "┃a┃b┃", "├━┼─┤", "┃c│d┃", "╰━┴━╯");
        string full = string.Join('|', Enumerable.Range(0, 5).Select(
            row => string.Concat(view.Row(row).Select(cell => cell.Kind == PadCellKind.CursorLine ? cell.Text : " "))));
        Assert.Equal(" ━   |┃ ┃  | ━   |     |     ", full);
        string outline = string.Join('|', Enumerable.Range(0, 5).Select(
            row => string.Concat(view.Row(row).Select(cell => cell.Kind == PadCellKind.SelectionLine ? cell.Text : " "))));
        Assert.Equal("   ━ |    ┃|     |┃   ┃| ━ ━ ", outline);
        Assert.Equal(PadCellFlags.Header, view.Row(1)[1].Flags);
        Assert.Equal(PadCellFlags.Header, view.Row(1)[3].Flags);
        Assert.Equal(PadCellFlags.None, view.Row(3)[1].Flags);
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
        Assert.Equal(5, editor.ParseCount);

        editor.Esc();
        _ = editor.Layout;
        Assert.Equal(5, editor.ParseCount);
    }
}
