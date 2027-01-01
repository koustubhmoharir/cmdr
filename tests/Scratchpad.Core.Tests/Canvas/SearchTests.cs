using Mdedit.Core.Render;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Core;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>
/// The search of a pad: the order of its texts, what it finds in them, the cache of the texts, the highlights of the matches, and
/// the moves to them.
/// </summary>
public sealed class SearchTests
{
    // A match found in the pad: its text, and its offsets in that text.
    private sealed record Hit(PadSearchText Text, int Start, int End)
    {
        public string Shown => Text.Text[Start..End];
    }

    private static List<Hit> Found(PadEditor editor, string query, bool regex = false, bool whole = false)
    {
        PadSearchSpace space = editor.SearchSpace();
        SearchPattern pattern = SearchPattern.Create(new SearchQuery(query, false, whole, regex), out string? error)!;
        Assert.Null(error);
        PadSearchResult result = editor.FindMatches(pattern, space);
        Assert.False(result.TimedOut);
        return [.. result.Matches.Select(range =>
        {
            PadSearchText text = space.TextAt(range.Start)!;
            Assert.True(range.End <= text.End, "a match lies inside one text");
            return new Hit(text, range.Start - text.Start, range.End - text.Start);
        })];
    }

    private static string Notes(params string[] blocks) =>
        ":termex-scratchpad: 1\n:hardbreaks-option:\n:product: Widget\n\n" + string.Join("\n\n", blocks) + "\n";

    [Fact]
    public void The_texts_are_searched_in_tab_order_over_blocks_items_and_cells()
    {
        PadEditor editor = Open(
            Text("one alpha", x: 0, y: 0),
            List(0, 10, (0, "alpha item"), (1, "item alpha")),
            Grid(0, 20, [null, null], false, ["alpha a1", "b1"], ["c1", "alpha d2"]),
            Text("alpha right", x: 30, y: 0));

        List<Hit> hits = Found(editor, "alpha");

        Assert.Equal(
            [TextPlace.Whole, TextPlace.Whole, TextPlace.Item(0), TextPlace.Item(1), TextPlace.Cell(0, 0), TextPlace.Cell(1, 1)],
            hits.Select(hit => hit.Text.Place));
    }

    [Fact]
    public void The_shown_text_is_searched_not_the_markup()
    {
        PadEditor editor = Open(Text("Ship *Friday* and `code` see link:https://example.com/plan[the plan] now"));

        Hit friday = Assert.Single(Found(editor, "Friday"));
        Assert.Equal("Friday", friday.Shown);

        Assert.Empty(Found(editor, "*Friday"));
        Assert.Empty(Found(editor, "Friday*"));

        Assert.Equal("code", Assert.Single(Found(editor, "code")).Shown);
        Assert.Equal("the plan", Assert.Single(Found(editor, "the plan")).Shown);
        Assert.Empty(Found(editor, "example.com"));
    }

    [Fact]
    public void A_match_across_bold_text_covers_the_markup_between_its_shown_characters()
    {
        // The unconstrained form (two stars) makes bold inside a word; the single star needs a non-word character after it.
        PadEditor editor = Open(Text("ship **Fri**day now"));

        Assert.Equal("Fri**day", Assert.Single(Found(editor, "Friday")).Shown);
    }

    [Fact]
    public void The_rows_of_a_wrapped_text_show_the_match_on_each_row_it_is_on()
    {
        PadEditor editor = Open(Text("alpha beta gamma", x: 10, y: 0, w: 8));
        PadSearchSpace space = editor.SearchSpace();
        PadSearchResult result = editor.FindMatches(SearchPattern.Create(new SearchQuery("gamma", false, false, false), out _)!, space);
        editor.ShowSearch(space, result.Matches, active: 0);

        PadBlockView block = editor.Layout.Block(editor.Pad.Blocks[0].Id)!;
        Assert.Equal("gamma", Flagged(block, PadCellFlags.ActiveMatch));
        Assert.Empty(Flagged(block, PadCellFlags.Match));
    }

    [Fact]
    public void A_match_of_an_attribute_is_the_reference_in_the_source()
    {
        PadEditor editor = new(PadAssert.Read(Notes("[x=0,y=0]\n****\nUse {product} here.\n****")));

        Hit hit = Assert.Single(Found(editor, "Widget"));

        Assert.Equal("{product}", hit.Shown);
    }

    [Fact]
    public void A_match_does_not_span_a_hard_break_or_two_texts()
    {
        PadEditor editor = Open(
            Text("first line\nsecond line", x: 0, y: 0),
            Text("beta", x: 0, y: 10),
            Text("alpha", x: 0, y: 20),
            Text("gamma", x: 0, y: 30));

        Assert.Equal("second line", Assert.Single(Found(editor, "second line")).Shown);
        Assert.Empty(Found(editor, "line second"));
        Assert.Empty(Found(editor, "beta alpha"));
    }

    [Fact]
    public void A_caption_is_searched_as_plain_text_and_its_match_is_on_the_block()
    {
        PadEditor editor = Open(Text("body", x: 0, y: 0, caption: "Release plan"));

        Hit hit = Assert.Single(Found(editor, "plan"));

        Assert.True(hit.Text.Caption);
        Assert.Equal(editor.Pad.Blocks[0].Id, hit.Text.Block);
        Assert.Equal("plan", hit.Shown);
    }

    [Fact]
    public void The_header_of_the_pad_is_not_searched()
    {
        PadEditor editor = Open(Text("body", x: 0, y: 0));

        Assert.Empty(Found(editor, "termex"));
        Assert.Empty(Found(editor, "hardbreaks"));
    }

    [Fact]
    public void A_search_reads_a_text_again_only_when_the_text_changed()
    {
        PadEditor editor = Open(
            Text("one alpha", x: 10, y: 0),
            Text("two alpha", x: 10, y: 5),
            Text("three", x: 10, y: 10));
        Assert.Equal(2, Found(editor, "alpha").Count);

        int parsed = editor.ParseCount;
        Assert.Equal(2, Found(editor, "alpha").Count);
        Assert.Equal(parsed, editor.ParseCount);

        // Only the changed text is parsed again, as the canvas lays it out and the search reads it.
        var changed = (TextBlock)editor.Pad.Blocks[1];
        int before = editor.ParseCount;
        Assert.True(editor.Replace(editor.Pad.With(changed with { Content = "two beta" })));
        Assert.Equal(["alpha"], Found(editor, "alpha").Select(hit => hit.Shown));
        Assert.Equal(before + 1, editor.ParseCount);
    }

    [Fact]
    public void A_large_pad_is_parsed_once_per_text_and_searched_in_full()
    {
        string content = string.Concat(Enumerable.Repeat("alpha beta gamma ", 300));
        PadEditor editor = Open([.. Enumerable.Range(0, 200).Select(index => Text(content, x: 0, y: index * 40))]);
        Assert.True(editor.Pad.Text.Length > 900_000);

        int parsed = editor.ParseCount;
        Assert.Equal(200 * 300, Found(editor, "gamma").Count);
        Assert.Equal(200 * 300, Found(editor, "alpha beta gamma").Count);
        Assert.Equal(parsed, editor.ParseCount);
    }

    [Fact]
    public void The_matches_are_highlighted_in_the_rows_and_the_active_one_differently()
    {
        PadEditor editor = Open(Text("alpha beta alpha", x: 10, y: 0));
        PadSearchSpace space = editor.SearchSpace();
        PadSearchResult result = editor.FindMatches(SearchPattern.Create(new SearchQuery("alpha", false, false, false), out _)!, space);

        editor.ShowSearch(space, result.Matches, active: 1);

        PadBlockView block = editor.Layout.Block(editor.Pad.Blocks[0].Id)!;
        Assert.Equal(".mmmmm......aaaaa.", Marks(block, 1));
    }

    [Fact]
    public void The_matches_of_a_source_row_and_of_a_caption_are_highlighted()
    {
        PadEditor editor = Open(Text("alpha beta", x: 10, y: 0, caption: "the plan"));
        int id = editor.Pad.Blocks[0].Id;
        Assert.True(editor.GoTo(id));
        Assert.True(editor.Enter());
        Assert.True(editor.ToggleSource());

        // The source row shows the text as written; the match is the word beta, in the source as in the shown text.
        PadSearchSpace space = editor.SearchSpace();
        PadSearchResult beta = editor.FindMatches(SearchPattern.Create(new SearchQuery("beta", false, false, false), out _)!, space);
        editor.ShowSearch(space, beta.Matches, active: -1);
        // The block is 13 columns wide in source: the text, the caret's room and the two sides.
        Assert.Equal(".......mmmm..", Marks(editor.Layout.Block(id)!, 1));

        // The caption is in the top border, from the third column of the block.
        PadSearchResult plan = editor.FindMatches(SearchPattern.Create(new SearchQuery("plan", false, false, false), out _)!, space);
        editor.ShowSearch(space, plan.Matches, active: 0);
        Assert.Equal("......aaaa...", Marks(editor.Layout.Block(id)!, 0));
        Assert.Equal(new string('.', 13), Marks(editor.Layout.Block(id)!, 1));
    }

    [Fact]
    public void A_move_to_a_match_puts_the_caret_at_its_start_with_the_match_selected()
    {
        PadEditor editor = Open(Text("one alpha two", x: 10, y: 0), Text("alpha", x: 10, y: 10));
        PadSearchSpace space = editor.SearchSpace();
        Hit second = Found(editor, "alpha")[1];
        SourceRange range = new(second.Text.Start + second.Start, second.Text.Start + second.End);

        Assert.True(editor.SelectMatch(space, range));

        var caret = Assert.IsType<TextCursor>(editor.Cursor);
        Assert.Equal(editor.Pad.Blocks[1].Id, caret.Block);
        Assert.Equal(0, caret.Offset);
        Assert.Equal(5, caret.Anchor);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void A_match_in_a_caption_puts_the_cursor_on_its_block()
    {
        PadEditor editor = Open(Text("body", x: 10, y: 0, caption: "the plan"));
        PadSearchSpace space = editor.SearchSpace();
        Hit hit = Found(editor, "plan").Single();

        Assert.True(editor.SelectMatch(space, new SourceRange(hit.Text.Start + hit.Start, hit.Text.Start + hit.End)));

        var on = Assert.IsType<OnBlockCursor>(editor.Cursor);
        Assert.Equal(editor.Pad.Blocks[0].Id, on.Block);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void From_the_canvas_the_search_starts_before_the_next_block_in_order()
    {
        PadEditor editor = Open(Text("alpha one", x: 10, y: 0), Text("alpha two", x: 0, y: 10));
        PadSearchSpace space = editor.SearchSpace();
        Assert.Equal(["alpha one", "alpha two"], space.Texts.Select(text => text.Text));

        // The canvas cell (0, 0) comes before the first block in Tab order, so the search starts in front of its first text.
        Assert.Equal(space.Texts[0].Start - 1, editor.SearchCursor(space));
        Assert.Equal("alpha one", Found(editor, "alpha")[0].Text.Text);
    }

    [Fact]
    public void The_cursor_in_a_text_is_its_offset_in_the_space()
    {
        PadEditor editor = Open(Text("one alpha", x: 10, y: 0), Text("two alpha", x: 10, y: 5));
        Assert.True(editor.GoTo(editor.Pad.Blocks[1].Id));
        Assert.True(editor.Enter());
        editor.MoveTo(new TextCursor(editor.Pad.Blocks[1].Id, TextPlace.Whole, 4, 4, null), new PadPoint(0, 0));

        PadSearchSpace space = editor.SearchSpace();
        Assert.Equal(space.Texts[1].Start + 4, editor.SearchCursor(space));
    }

    // The shown characters of all rows of a block that have the flag.
    private static string Flagged(PadBlockView block, PadCellFlags flag)
    {
        var text = new System.Text.StringBuilder();
        for (int row = 0; row < block.Rect.Height; row++)
        {
            foreach (PadCell cell in block.Row(row).Where(cell => (cell.Flags & flag) != 0))
            {
                text.Append(cell.Text);
            }
        }

        return text.ToString();
    }

    private static string Marks(PadBlockView block, int row)
    {
        var text = new System.Text.StringBuilder();
        foreach (PadCell cell in block.Row(row))
        {
            text.Append(
                (cell.Flags & PadCellFlags.ActiveMatch) != 0 ? 'a'
                : (cell.Flags & PadCellFlags.Match) != 0 ? 'm'
                : '.');
        }

        return text.ToString();
    }
}
