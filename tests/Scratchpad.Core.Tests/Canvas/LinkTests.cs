using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>The links of the texts: the one at the caret, those of an item or cell, the one at a canvas cell, and where a fragment leads.</summary>
public sealed class LinkTests
{
    private const string Plan = "https://example.com/plan";

    // "see " is 4 characters, the macro is 4 to 43 (its shown text "the plan" is 34 to 41), and " now" follows.
    private const string Source = "see link:https://example.com/plan[the plan] now";

    // Puts the cursor in a text block's text at an offset.
    private static PadEditor CaretIn(PadEditor editor, int offset, int block = 0)
    {
        PadBlock owner = editor.Pad.Blocks[block];
        editor.GoTo(owner.Id);
        Assert.True(editor.Enter());
        editor.MoveTo(new TextCursor(owner.Id, TextPlace.Whole, offset, offset, null), new PadPoint(0, 0));
        Assert.True(editor.Cursor is TextCursor { Offset: var at } && at == offset, $"the caret is at {(editor.Cursor as TextCursor)?.Offset}, not {offset}");
        return editor;
    }

    [Fact]
    public void The_caret_is_on_a_link_from_its_first_shown_character_to_its_last_and_not_after_it()
    {
        PadEditor editor = CaretIn(Open(Text(Source)), 34);
        Assert.Equal(Plan, editor.CaretLink());

        CaretIn(editor, 41);
        Assert.Equal(Plan, editor.CaretLink());

        CaretIn(editor, 3);
        Assert.Null(editor.CaretLink());

        CaretIn(editor, 43);
        Assert.Null(editor.CaretLink());
    }

    [Fact]
    public void A_bare_URL_is_a_link_of_its_own_text()
    {
        PadEditor editor = CaretIn(Open(Text("go https://example.org now")), 4);
        Assert.Equal("https://example.org", editor.CaretLink());
    }

    [Fact]
    public void Links_in_the_source_view_are_text_and_have_no_destination()
    {
        PadEditor editor = CaretIn(Open(Text(Source)), 34);
        Assert.Equal(Plan, editor.CaretLink());

        Assert.True(editor.ToggleSource());
        Assert.Null(editor.CaretLink());
        Assert.Empty(editor.ItemOrCellLinks());
    }

    [Fact]
    public void A_whole_text_has_no_item_or_cell_links_even_with_a_link_in_it()
    {
        PadEditor editor = CaretIn(Open(Text(Source)), 0);
        Assert.Empty(editor.ItemOrCellLinks());
    }

    [Fact]
    public void An_item_gives_the_links_of_its_text_in_order()
    {
        PadEditor list = Open(List(0, 0, (0, "link:https://a.example[a] and link:https://b.example[b]"), (0, "none")));
        Assert.True(list.GoTo(list.Pad.Blocks[0].Id));
        Assert.True(list.Enter());
        list.MoveTo(new ItemCursor(list.Pad.Blocks[0].Id, 0, 0), new PadPoint(0, 0));
        Assert.Equal(["https://a.example", "https://b.example"], list.ItemOrCellLinks());

        list.MoveTo(new ItemCursor(list.Pad.Blocks[0].Id, 1, 1), new PadPoint(0, 0));
        Assert.Empty(list.ItemOrCellLinks());
    }

    [Fact]
    public void A_cell_gives_the_links_of_its_text_and_the_caret_in_the_text_finds_the_link_there()
    {
        PadEditor grid = Open(Grid(0, 0, [null, null], false, ["link:https://cell.example[a]", "plain"]));
        Assert.True(grid.GoTo(grid.Pad.Blocks[0].Id));
        Assert.True(grid.Enter());
        grid.MoveTo(new GridCursor(grid.Pad.Blocks[0].Id, 0, 0, 0, 0), new PadPoint(0, 0));
        Assert.Equal(["https://cell.example"], grid.ItemOrCellLinks());
        Assert.Null(grid.CaretLink());

        Assert.True(grid.Enter());
        // Enter puts the caret at the end of the cell, which is after the link.
        Assert.True(grid.Cursor is TextCursor { Place.Kind: TextPlaceKind.Cell, Offset: 28 });
        Assert.Null(grid.CaretLink());

        grid.MoveTo(new TextCursor(grid.Pad.Blocks[0].Id, TextPlace.Cell(0, 0), 27, 27, null), new PadPoint(0, 0));
        Assert.True(grid.Cursor is TextCursor { Offset: 27 }, $"the cursor is {grid.Cursor}");
        Assert.Equal("https://cell.example", grid.CaretLink());
    }

    [Fact]
    public void A_link_shown_at_a_canvas_cell_is_found_on_its_wrapped_second_row_and_not_on_the_border()
    {
        PadEditor editor = Open(Text(Source, w: 12));
        PadBlockView view = editor.Layout.Blocks[0];

        var shown = new List<(PadPoint Cell, string Url)>();
        for (int row = 0; row < view.Rect.Height; row++)
        {
            int x = view.Rect.X;
            foreach (PadCell cell in view.Row(row))
            {
                if (cell.Link is { } url)
                {
                    shown.Add((new PadPoint(x, view.Rect.Y + row), url));
                }

                x += cell.Width;
            }
        }

        Assert.True(shown.Select(entry => entry.Cell.Y).Distinct().Count() >= 2, "the link is on one row only");
        Assert.All(shown, entry => Assert.Equal(Plan, entry.Url));
        Assert.Equal(Plan, editor.LinkAt(shown[^1].Cell));
        Assert.Null(editor.LinkAt(new PadPoint(view.Rect.X, view.Rect.Y)));
    }

    [Fact]
    public void A_link_is_shown_at_a_canvas_cell_in_a_block_the_cursor_is_not_in()
    {
        PadEditor editor = Open(Text("plain", x: 0, y: 0), Text(Source, x: 12, y: 0));
        PadBlockView view = editor.Layout.Blocks.First(block => block.Id == editor.Pad.Blocks[1].Id);
        Assert.Null(editor.LinkAt(new PadPoint(view.Rect.X, view.Rect.Y)));

        string? found = null;
        for (int x = view.Rect.X; x < view.Rect.Right && found is null; x++)
        {
            found = editor.LinkAt(new PadPoint(x, view.Rect.Y + 1));
        }

        Assert.Equal(Plan, found);
    }

    [Fact]
    public void A_link_under_a_block_in_front_of_it_is_not_shown_at_its_cell()
    {
        PadEditor behind = Open(Text(Source, x: 0, y: 0, w: 40, h: 4));
        PadPoint cell = Enumerable.Range(0, 40).SelectMany(x => Enumerable.Range(0, 4).Select(y => new PadPoint(x, y)))
            .First(at => behind.LinkAt(at) == Plan);
        Assert.Equal(Plan, behind.LinkAt(cell));

        PadEditor front = Open(Text(Source, x: 0, y: 0, w: 40, h: 4), Text("front", x: 0, y: 0, w: 40, h: 4));
        Assert.Null(front.LinkAt(cell));
    }

    [Fact]
    public void A_heading_of_a_text_is_an_anchor_too()
    {
        PadEditor editor = Open(Text("Intro\n\n== Parts\n\nBody"), Text("other"));
        Assert.True(editor.GoToFragment("_parts"));
        Assert.True(editor.Cursor is OnBlockCursor { Block: var block } && block == editor.Pad.Blocks[0].Id);
    }

    [Theory]
    [InlineData("xref:other.adoc#plan[Plan]", "other.adoc#plan")]
    [InlineData("<<Parts>>", "#Parts")]
    [InlineData("<<Release plan>>", "#Release plan")]
    [InlineData("<<Parts,the parts>>", "#Parts")]
    public void Cross_references_are_links_with_the_destination_that_the_parser_gives(string reference, string destination)
    {
        PadEditor editor = CaretIn(Open(Text($"see {reference} now")), 6);
        Assert.Equal(destination, editor.CaretLink());
    }

    [Fact]
    public void A_fragment_goes_to_an_anchor_of_a_text_block_as_the_outline_does()
    {
        PadEditor editor = Open(Text("Intro [[parts]]Parts"), Text("other"));
        Assert.True(editor.GoToFragment("parts"));
        Assert.True(editor.Cursor is OnBlockCursor { Block: var block } && block == editor.Pad.Blocks[0].Id);
    }

    [Fact]
    public void A_fragment_goes_into_the_item_that_has_the_anchor()
    {
        PadEditor list = Open(List(0, 0, (0, "first"), (0, "[[sub]]Second")));
        Assert.True(list.GoToFragment("sub"));
        Assert.True(list.Cursor is TextCursor { Place: { Kind: TextPlaceKind.Item, Row: 1 } });
    }

    [Fact]
    public void A_fragment_names_a_caption_with_blanks_and_ignores_case_and_the_ends()
    {
        PadEditor editor = Open(Text("one"), Text("two", x: 12, caption: "Release plan"));
        Assert.True(editor.GoToFragment("Release plan"));
        Assert.True(editor.Cursor is OnBlockCursor { Block: var block } && block == editor.Pad.Blocks[1].Id);

        Assert.True(editor.GoToFragment("  release PLAN "));
        Assert.True(editor.Cursor is OnBlockCursor { Block: var again } && again == editor.Pad.Blocks[1].Id);
    }

    [Fact]
    public void A_cross_reference_to_a_caption_goes_to_that_block()
    {
        PadEditor editor = CaretIn(Open(Text("see <<Parts>> now"), Text("parts", x: 12, caption: "Parts")), 6);
        Assert.Equal("#Parts", editor.CaretLink());
        Assert.True(editor.GoToFragment(editor.CaretLink()![1..]));
        Assert.True(editor.Cursor is OnBlockCursor { Block: var block } && block == editor.Pad.Blocks[1].Id);
    }

    [Fact]
    public void A_fragment_that_nothing_has_is_refused_and_the_cursor_stays()
    {
        PadEditor editor = Open(Text("one", caption: "Parts"));
        Assert.True(editor.GoTo(editor.Pad.Blocks[0].Id));
        PadCursor before = editor.Cursor;

        Assert.False(editor.GoToFragment("missing"));
        Assert.Equal(before, editor.Cursor);
    }
}
