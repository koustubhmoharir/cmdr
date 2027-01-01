using System.Diagnostics;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Core;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>
/// Replace in a scratchpad: the next match and all of them over captions, texts, items and cells; the formatting that stays (bold,
/// italic, code, colour, link labels, headings); the matches that are refused; the cursor; one undo step; the number of parses; the size
/// limit; and the time on a full pad.
/// </summary>
public sealed class ReplaceTests
{
    private static SearchPattern Pattern(string query, bool regex = false) =>
        SearchPattern.Create(new SearchQuery(query, false, false, regex), out string? error)!;

    private static string Content(PadEditor editor, int block) => ((TextBlock)editor.Pad.Blocks[block]).Content;

    // The source range of the only match of a query, as offsets of the text it is in.
    private static (int Start, int End) OnlyMatch(PadEditor editor, string query)
    {
        PadSearchSpace space = editor.SearchSpace();
        PadSearchResult found = editor.FindMatches(Pattern(query), space);
        SourceRange match = Assert.Single(found.Matches);
        PadSearchText text = space.TextAt(match.Start)!;
        return (match.Start - text.Start, match.End - text.Start);
    }

    // A pad with a header that defines product, and a sidebar for each text, with the given includes.
    private static PadEditor Notes(IIncludeSource? includes, params string[] texts)
    {
        var blocks = texts.Select((text, index) => $"[x={index * 20},y=0]\n****\n{text}\n****");
        string pad = ":termex-scratchpad: 1\n:hardbreaks-option:\n:product: Widget\n\n" + string.Join("\n\n", blocks) + "\n";
        return new PadEditor(PadAssert.Read(pad), null, includes);
    }

    private sealed class Included(string target, string text) : IIncludeSource
    {
        public string? Read(string name) => name == target ? text : null;
    }

    [Fact]
    public void Replace_all_replaces_in_captions_texts_items_and_cells_as_one_undo_step()
    {
        PadEditor editor = Open(
            Text("one web", caption: "web caption"),
            List(0, 10, (0, "web item"), (1, "item web")),
            Grid(0, 20, [null, null], false, ["web a1", "b1"], ["c1", "web d2"]));
        string before = editor.Pad.Text;

        Assert.Equal(new PadReplaceResult(6, 6, null), editor.ReplaceAll(Pattern("web"), "net"));

        Assert.Equal("one net", Content(editor, 0));
        Assert.Equal("net caption", editor.Pad.Blocks[0].Caption);
        Assert.Equal(["net item", "item net"], ((ListBlock)editor.Pad.Blocks[1]).Items.Select(item => item.Text));
        GridBlock grid = (GridBlock)editor.Pad.Blocks[2];
        Assert.Equal("net a1", grid.Rows[0][0]);
        Assert.Equal("net d2", grid.Rows[1][1]);
        string after = editor.Pad.Text;
        PadAssert.Read(after);

        Assert.True(editor.Undo());
        Assert.Equal(before, editor.Pad.Text);
        Assert.False(editor.CanUndo);
        Assert.True(editor.Redo());
        Assert.Equal(after, editor.Pad.Text);
    }

    [Fact]
    public void Replace_next_takes_the_first_match_at_or_after_the_cursor_and_the_cursor_goes_after_the_replacement()
    {
        PadEditor editor = Open(Text("web one"), Text("web two"), Text("web three"));
        editor.Into(1);

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceNext(Pattern("web"), "net"));

        Assert.Equal("web one", Content(editor, 0));
        Assert.Equal("net two", Content(editor, 1));
        Assert.Equal("web three", Content(editor, 2));
        var cursor = Assert.IsType<TextCursor>(editor.Cursor);
        Assert.Equal(editor.Pad.Blocks[1].Id, cursor.Block);
        Assert.Equal(3, cursor.Offset);
        Assert.Equal(3, cursor.Anchor);
    }

    [Fact]
    public void Replace_next_after_a_formatted_match_puts_the_caret_after_the_replacement()
    {
        PadEditor editor = Open(Text("Ship *Friday* now")).Into();

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceNext(Pattern("Friday"), "Monday"));

        Assert.Equal("Ship *Monday* now", Content(editor, 0));
        var cursor = Assert.IsType<TextCursor>(editor.Cursor);
        Assert.Equal(12, cursor.Offset);
        Assert.Equal(12, cursor.Anchor);
    }

    [Fact]
    public void Replace_next_with_no_match_after_the_cursor_takes_the_first_one()
    {
        PadEditor editor = Open(Text("web one"), Text("web two"), Text("web three"));
        editor.Into(2);
        Assert.True(editor.MoveTo((TextCursor)editor.Cursor with { Offset = 9, Anchor = 9 }, default));

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceNext(Pattern("web"), "net"));

        Assert.Equal("net one", Content(editor, 0));
        Assert.Equal("web three", Content(editor, 2));
    }

    [Fact]
    public void Replace_next_takes_a_selected_match_at_the_cursor()
    {
        PadEditor editor = Open(Text("web one web"));
        editor.Into();
        Assert.True(editor.MoveTo((TextCursor)editor.Cursor with { Offset = 8, Anchor = 11 }, default));

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceNext(Pattern("web"), "net"));

        Assert.Equal("web one net", Content(editor, 0));
    }

    [Fact]
    public void Replace_next_on_a_caption_puts_the_cursor_on_its_block()
    {
        PadEditor editor = Open(Text("body", caption: "web caption"));

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceNext(Pattern("web"), "net"));

        Assert.Equal("net caption", editor.Pad.Blocks[0].Caption);
        Assert.Equal(editor.Pad.Blocks[0].Id, Assert.IsAssignableFrom<BlockBoundCursor>(editor.Cursor).Block);
        Assert.IsNotType<TextCursor>(editor.Cursor);
    }

    // Where a text sits in a pad: as a text, an item and a cell.
    private enum Place
    {
        Text,
        Item,
        Cell,
    }

    // Opens a pad with the source in the given place, and returns the source of that place after the replacement.
    private static string Replaced(Place place, string source, string query, string replacement)
    {
        PadEditor editor = place switch
        {
            Place.Item => Open(List(0, 0, (0, source))),
            Place.Cell => Open(Grid(0, 0, [null], false, [source])),
            _ => Open(Text(source)),
        };
        PadReplaceResult result = editor.ReplaceAll(Pattern(query), replacement);
        Assert.Equal(1, result.Replaced);
        Assert.Null(result.Refusal);
        PadAssert.Read(editor.Pad.Text);
        return place switch
        {
            Place.Item => ((ListBlock)editor.Pad.Blocks[0]).Items[0].Text,
            Place.Cell => ((GridBlock)editor.Pad.Blocks[0]).Rows[0][0],
            _ => Content(editor, 0),
        };
    }

    [Theory]
    [InlineData("Ship *Friday* now", "Friday", "Monday", "Ship *Monday* now")]
    [InlineData("Ship *Friday night* now", "Friday", "Monday", "Ship *Monday night* now")]
    [InlineData("Ship _Friday_ now", "Friday", "Monday", "Ship _Monday_ now")]
    [InlineData("Run `web` now", "web", "net", "Run `net` now")]
    [InlineData("Ship [.red]#late# now", "late", "net", "Ship [.red]#net# now")]
    [InlineData("see link:https://example.com/a[the plan] now", "the plan", "x", "see link:https://example.com/a[x] now")]
    [InlineData("== Title web", "Title", "x", "== x web")]
    public void A_formatted_match_keeps_its_formatting_in_a_text_an_item_and_a_cell(string source, string query, string replacement, string expected)
    {
        Assert.Equal(expected, Replaced(Place.Text, source, query, replacement));
        Assert.Equal(expected, Replaced(Place.Item, source, query, replacement));
        Assert.Equal(expected, Replaced(Place.Cell, source, query, replacement));
    }

    [Fact]
    public void Emptying_a_whole_bold_text_leaves_no_markup()
    {
        Assert.Equal("Ship  now", Replaced(Place.Text, "Ship *Friday* now", "Friday", string.Empty));
    }

    [Fact]
    public void A_match_that_straddles_the_edge_of_bold_is_replaced_as_a_paste_replaces_it()
    {
        // The bold of "Fri" goes with the match, as a paste over it would: a known loss, reported rather than hidden.
        Assert.Equal("Ship Sunday now", Replaced(Place.Text, "Ship **Fri**day now", "Friday", "Sunday"));
    }

    [Fact]
    public void Emptying_a_whole_link_label_is_refused_and_nothing_changes()
    {
        // The planner leaves "link:" as text, and a label that is empty shows the address; the check refuses both.
        PadEditor editor = Open(Text("see link:https://example.com/a[the plan] now"));
        Pad before = editor.Pad;

        Assert.Equal(new PadReplaceResult(0, 1, EditMessages.CantEdit), editor.ReplaceAll(Pattern("the plan"), string.Empty));
        Assert.Same(before, editor.Pad);
    }

    [Theory]
    [InlineData("Ship Friday now", "Friday", "*x*", "Ship *x* now")]
    [InlineData("web web", "web", "*b*", "*b* *b*")]
    [InlineData("web one", "web", "", " one")]
    [InlineData("one web", "web", "", "one ")]
    [InlineData("x\nweb one\none web\ny", "web", "", "x\n one\none \ny")]
    [InlineData("x *web y* z", "web y", "", "x  z")]
    [InlineData("a \\*web* b", "web", "net", "a \\*net* b")]
    public void A_match_is_replaced_by_source_at_either_end_of_a_line_too(string source, string query, string replacement, string expected)
    {
        foreach (PadBlock block in new PadBlock[] { Text(source), List(0, 0, (0, source)), Grid(0, 0, [null], false, [source]) })
        {
            PadEditor editor = Open(block);
            Assert.Null(editor.ReplaceAll(Pattern(query), replacement).Refusal);
            Assert.Equal(expected, editor.Pad.Blocks[0] switch
            {
                TextBlock text => text.Content,
                ListBlock list => list.Items[0].Text,
                var grid => ((GridBlock)grid).Rows[0][0],
            });
            PadAssert.Read(editor.Pad.Text);
        }
    }

    [Theory]
    [InlineData("* web one\n* [ ] web two", "* net one\n* [ ] net two")]
    [InlineData(". web *web*", ". net *net*")]
    [InlineData("== web\n\n|===\n|web |b\n|===", "== net\n\n|===\n|net |b\n|===")]
    [InlineData("----\nweb\n----", "----\nnet\n----")]
    public void The_structure_of_a_text_block_stays(string source, string expected)
    {
        PadEditor editor = Open(Text(source));
        Assert.Null(editor.ReplaceAll(Pattern("web"), "net").Refusal);
        Assert.Equal(expected, Content(editor, 0));
    }

    [Fact]
    public void A_regular_expression_that_looks_around_its_match_replaces_it()
    {
        PadEditor editor = Open(Text("a web, b web"));
        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceAll(Pattern("(?<=b )web", regex: true), "net"));
        Assert.Equal("a web, b net", Content(editor, 0));
    }

    [Theory]
    [InlineData("a+b", "Ship *Friday* now", "Ship *a+b* now")]
    [InlineData("{x}", "Ship *Friday* now", "Ship *{x}* now")]
    public void A_replacement_with_markup_characters_is_written_as_text_that_shows_them(string replacement, string source, string expected)
    {
        Assert.Equal(expected, Replaced(Place.Text, source, "Friday", replacement));
    }

    [Fact]
    public void Replacing_in_a_text_of_2000_plain_matches_parses_the_text_a_fixed_number_of_times()
    {
        string content = string.Join(" ", Enumerable.Repeat("web text", 2000));
        PadEditor editor = Open(Text(content));
        int parses = editor.ParseCount;

        PadReplaceResult result = editor.ReplaceAll(Pattern("web"), "net");

        Assert.Equal(new PadReplaceResult(2000, 2000, null), result);
        Assert.StartsWith("net text net text", Content(editor, 0), StringComparison.Ordinal);
        Assert.True(editor.ParseCount - parses <= 4, $"the text was parsed {editor.ParseCount - parses} times");
    }

    [Fact]
    public void Replacing_a_whole_generated_reference_replaces_it()
    {
        PadEditor editor = Notes(null, "{product}");

        Assert.Equal(new PadReplaceResult(1, 1, null), editor.ReplaceAll(Pattern("Widget"), "Gadget"));

        Assert.Equal("Gadget", Content(editor, 0));
    }

    [Fact]
    public void A_match_of_part_of_a_generated_reference_is_left_and_the_others_are_replaced()
    {
        PadEditor editor = Notes(null, "Widget one", "Widget two", "Widget three", "Widget four", "{product}");
        PadEditor before = Notes(null, "Widget one", "Widget two", "Widget three", "Widget four", "{product}");

        PadReplaceResult result = editor.ReplaceAll(Pattern("Wid"), "x");

        Assert.Equal(new PadReplaceResult(4, 5, PadEditor.PartOfGenerated), result);
        Assert.Equal("{product}", Content(editor, 4));
        Assert.Equal("xget one", Content(editor, 0));
        PadAssert.Read(editor.Pad.Text);
        Assert.NotEqual(before.Pad.Text, editor.Pad.Text);
    }

    [Fact]
    public void Only_a_part_of_a_generated_reference_is_refused_and_nothing_changes()
    {
        PadEditor editor = Notes(null, "{product}");
        Pad before = editor.Pad;

        PadReplaceResult result = editor.ReplaceAll(Pattern("Wid"), "x");

        Assert.Equal(new PadReplaceResult(0, 1, PadEditor.PartOfGenerated), result);
        Assert.Same(before, editor.Pad);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void A_match_in_an_include_line_is_left_and_the_others_are_replaced()
    {
        PadEditor editor = Notes(null, "include::missing.adoc[]", "missing outside");

        PadReplaceResult result = editor.ReplaceAll(Pattern("missing"), "net");

        Assert.Equal(new PadReplaceResult(1, 2, PadEditor.IncludedText), result);
        Assert.Equal("include::missing.adoc[]", Content(editor, 0));
        Assert.Equal("net outside", Content(editor, 1));
    }

    [Fact]
    public void Replace_next_on_a_refused_match_says_why_and_changes_nothing()
    {
        PadEditor editor = Notes(null, "{product}");
        Pad before = editor.Pad;

        PadReplaceResult result = editor.ReplaceNext(Pattern("Wid"), "x");

        Assert.Equal(new PadReplaceResult(0, 1, PadEditor.PartOfGenerated), result);
        Assert.Same(before, editor.Pad);
    }

    [Fact]
    public void A_replacement_that_contains_the_query_is_not_searched_again()
    {
        PadEditor editor = Open(Text("web web"));

        Assert.Equal(new PadReplaceResult(2, 2, null), editor.ReplaceAll(Pattern("web"), "web web"));

        Assert.Equal("web web web web", Content(editor, 0));
    }

    [Fact]
    public void An_empty_replacement_deletes_the_matches()
    {
        PadEditor editor = Open(Text("one web here"), Text("web"));

        Assert.Equal(new PadReplaceResult(2, 2, null), editor.ReplaceAll(Pattern("web"), string.Empty));

        Assert.Equal("one  here", Content(editor, 0));
        Assert.Equal(string.Empty, Content(editor, 1));
    }

    [Fact]
    public void A_cursor_in_the_text_keeps_its_offset_and_one_past_the_end_is_clamped()
    {
        PadEditor inside = Open(Text("web and web")).Into();
        Assert.True(inside.MoveTo((TextCursor)inside.Cursor with { Offset = 5, Anchor = 5 }, default));
        inside.ReplaceAll(Pattern("web"), "network");
        Assert.Equal(5, ((TextCursor)inside.Cursor).Offset);

        PadEditor clamped = Open(Text("aaa web")).Into();
        Assert.True(clamped.MoveTo((TextCursor)clamped.Cursor with { Offset = 7, Anchor = 7 }, default));
        clamped.ReplaceAll(Pattern("web"), "x");
        var cursor = Assert.IsType<TextCursor>(clamped.Cursor);
        Assert.Equal("aaa x", Content(clamped, 0));
        Assert.Equal(5, cursor.Offset);
        Assert.Equal(5, cursor.Anchor);
    }

    [Fact]
    public void A_cursor_off_the_text_stays_where_it_is()
    {
        PadEditor editor = Open(Text("web"), Text("web"));
        PadCursor before = editor.Cursor;

        editor.ReplaceAll(Pattern("web"), "net");

        Assert.Equal(before, editor.Cursor);
    }

    [Fact]
    public void A_replacement_that_makes_the_pad_too_large_changes_nothing()
    {
        string filler = new('a', PadLimits.MaxBytes - 2000);
        PadEditor editor = Open(Text("web " + filler));
        Pad before = editor.Pad;

        PadReplaceResult result = editor.ReplaceAll(Pattern("web"), new string('b', 4000));

        Assert.True(result.TooLarge);
        Assert.Same(before, editor.Pad);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Replacing_in_a_full_pad_takes_near_linear_time_over_many_matches()
    {
        // About 1 MB of texts, each with a match: the count and a generous time bound, for a pad at its limit.
        var blocks = new List<PadBlock>();
        for (int index = 0; blocks.Count < 2500; index++)
        {
            blocks.Add(Text($"web {index} " + new string('x', 380), x: index % 50 * 12, y: index / 50 * 12));
        }

        PadEditor editor = Open([.. blocks]);
        Assert.True(editor.Pad.Text.Length > 900_000, "the pad is about 1 MB");
        var clock = Stopwatch.StartNew();

        PadReplaceResult result = editor.ReplaceAll(Pattern("web"), "net");

        clock.Stop();
        Assert.Equal(2500, result.Replaced);
        Assert.Null(result.Refusal);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"replacing took {clock.Elapsed}");
        Assert.StartsWith("net 0 ", Content(editor, 0), StringComparison.Ordinal);
    }
}
