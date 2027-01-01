using Mdedit.Core.Editing;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Inline code in a text, an item and a cell. <c>¦</c> is the caret and <c>«</c> the other end of a selection.</summary>
public class InlineCodeTests
{
    /// <summary>The editor with the cursor where the mark says, in the formatted view unless <paramref name="source"/>.</summary>
    private static PadEditor Place(PadBlock block, string marked, int item = 0, bool source = false)
    {
        int caret = marked.Replace("«", string.Empty).IndexOf('¦');
        int anchor = marked.Replace("¦", string.Empty).IndexOf('«');
        PadEditor editor = Open(block).Into();
        if (block is not TextBlock)
        {
            for (int step = 0; step < item; step++)
            {
                editor.Move(PadDirection.Down);
            }

            editor.Enter();
        }

        if (source)
        {
            editor.ToggleSource();
        }

        var cursor = (TextCursor)editor.Cursor;
        editor.MoveTo(cursor with { Offset = caret, Anchor = anchor < 0 ? caret : anchor, Wanted = null, Editing = null }, default);
        return editor;
    }

    private static string Plain(string marked) => marked.Replace("«", string.Empty).Replace("¦", string.Empty);

    private static string Raw(PadEditor editor)
    {
        var cursor = (TextCursor)editor.Cursor;
        PadBlock block = editor.Pad.Blocks.First(candidate => candidate.Id == cursor.Block);
        return block switch
        {
            TextBlock text => text.Content,
            ListBlock list => list.Items[cursor.Place.Row].Text,
            _ => ((GridBlock)block).Rows[cursor.Place.Row][cursor.Place.Column],
        };
    }

    /// <summary>The text that the caret is in, with the caret and the other end of a selection marked.</summary>
    private static string Marked(PadEditor editor)
    {
        var cursor = (TextCursor)editor.Cursor;
        string text = Raw(editor).Insert(cursor.Offset, "¦");
        return cursor.Offset == cursor.Anchor ? text : text.Insert(cursor.Anchor + (cursor.Anchor > cursor.Offset ? 1 : 0), "«");
    }

    private static string Items(PadEditor editor) => string.Join('/', ((ListBlock)editor.Pad.Blocks[0]).Items.Select(item => item.Text));

    private static string Cells(PadEditor editor) => string.Join(';', ((GridBlock)editor.Pad.Blocks[0]).Rows.Select(row => string.Join(',', row)));

    [Theory]
    [InlineData("one «two¦ three", "one `two`¦ three")]
    [InlineData("one ¦two« three", "one `two`¦ three")]
    [InlineData("one t«wo¦ three", "one t``wo``¦ three")]
    [InlineData("one t¦wo« three", "one t``wo``¦ three")]
    [InlineData("one «two¦", "one `two`¦")]
    public void A_selection_in_a_text_becomes_code_and_the_caret_goes_after_it(string before, string after)
    {
        PadEditor editor = Place(Text(Plain(before), w: 30, h: 5), before);
        Assert.Equal(before, Marked(editor));
        Assert.Null(editor.WriteInlineCode());
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("one «two¦ three")]
    [InlineData("one ¦two« three")]
    public void The_same_selection_in_an_item_and_a_cell_gives_the_same_text(string before)
    {
        PadEditor item = Place(List(0, 0, (0, Plain(before))), before);
        Assert.Null(item.WriteInlineCode());
        Assert.Equal("one `two`¦ three", Marked(item));

        PadEditor cell = Place(Grid(0, 0, [20], false, [Plain(before)]), before);
        Assert.Null(cell.WriteInlineCode());
        Assert.Equal("one `two`¦ three", Marked(cell));
    }

    [Theory]
    [InlineData("one «two¦ three", "one `two` three")]
    [InlineData("one ¦two« three", "one `two` three")]
    public void In_source_the_selected_text_becomes_code(string before, string after)
    {
        PadEditor editor = Place(Text(Plain(before), w: 30, h: 5), before, source: true);
        Assert.Null(editor.WriteInlineCode());
        Assert.Equal(after, Raw(editor));
    }

    [Theory]
    [InlineData("{name}", "`+{name}+`")]
    [InlineData("a+b", "`a+b`")]
    [InlineData("a`b", "`a`b`")]
    [InlineData("a|b", "`a|b`")]
    [InlineData("(C)", "`+(C)+`")]
    [InlineData("]", "`]`")]
    public void Text_that_needs_markup_is_written_so_that_the_code_shows_the_text(string code, string written)
    {
        foreach (PadBlock block in Kinds(code))
        {
            PadEditor editor = Place(block, "«" + code + "¦");
            Assert.Null(editor.WriteInlineCode());
            Assert.Equal(written, Raw(editor));
            PadEditor read = Place(PadReader.Read(editor.Pad.Text).Pad!.Blocks[0], "¦" + written);
            Assert.Equal(written, Raw(read));
        }
    }

    [Theory]
    [InlineData("one ¦", "one `two`¦", "one ``two``x")]
    [InlineData("¦", "`two`¦", "``two``x")]
    [InlineData("first\none ¦", "first\none `two`¦", "first\none ``two``x")]
    [InlineData("on¦e", "on``two``¦e", "on``two``xe")]
    [InlineData("a `c¦d` e", "a `two`¦ e", "a ``two``x e")]
    public void In_every_kind_of_text_the_caret_goes_after_the_code_and_plain_text_follows(string before, string after, string typed)
    {
        foreach (PadBlock block in Kinds(Plain(before)))
        {
            PadEditor editor = Place(block, before);
            Assert.Null(editor.WriteInlineCodeAtCaret("two"));
            Assert.Equal(after, Marked(editor));
            Assert.True(editor.Type("x"));
            Assert.Equal(typed, Raw(editor));
            editor.Undo();
            editor.Undo();
            Assert.Equal(Plain(before), Raw(editor));
        }
    }

    // A text block, a list of one item and a grid of one cell with the text.
    private static PadBlock[] Kinds(string text) =>
        [Text(text, w: 30, h: 5), List(0, 0, (0, text)), Grid(0, 0, [20], false, [text])];

    [Fact]
    public void A_selection_over_two_lines_is_refused_and_changes_nothing()
    {
        PadEditor editor = Place(Text("one\ntwo", w: 30, h: 5), "o«ne\nt¦wo");
        Assert.Equal(InlineCode.OneLine, editor.WriteInlineCode());
        Assert.Equal("one\ntwo", Raw(editor));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void The_second_line_of_a_multi_line_item_and_cell_takes_the_code()
    {
        PadEditor item = Place(List(0, 0, (0, "one\ntwo three")), "one\n«two¦ three");
        Assert.Null(item.WriteInlineCode());
        Assert.Equal("one\n`two`¦ three", Marked(item));

        PadEditor cell = Place(Grid(0, 0, [20], false, ["one\ntwo three"]), "one\n«two¦ three");
        Assert.Null(cell.WriteInlineCode());
        Assert.Equal("one\n`two`¦ three", Marked(cell));
    }

    [Fact]
    public void A_selection_with_bold_inside_takes_the_bold_into_the_code()
    {
        PadEditor editor = Place(Text("one *two* three", w: 30, h: 5), "«one *two* three¦");
        Assert.Null(editor.WriteInlineCode());
        Assert.Equal("`one two three`", Raw(editor));
    }

    [Fact]
    public void A_selection_inside_code_is_already_code()
    {
        PadEditor inside = Place(Text("one `two` three", w: 30, h: 5), "one `t«w¦o` three");
        Assert.Equal(InlineCode.AlreadyCode, inside.WriteInlineCode());
        Assert.Equal("one `two` three", Raw(inside));

        PadEditor whole = Place(Text("one `two` three", w: 30, h: 5), "one «`two`¦ three");
        Assert.Equal(InlineCode.AlreadyCode, whole.WriteInlineCode());
        Assert.Equal("one `two` three", Raw(whole));
        Assert.False(whole.CanUndo);
    }

    [Fact]
    public void An_item_that_is_inline_code_already_is_left_as_it_is_and_the_others_are_coded()
    {
        PadEditor items = Open(List(0, 0, (0, "`one`"), (0, "two"))).Into();
        items.Move(PadDirection.Down, extend: true);
        Assert.Null(items.WriteInlineCode());
        Assert.Equal("`one`/`two`", Items(items));
        items.Undo();
        Assert.Equal("`one`/two", Items(items));
    }

    [Fact]
    public void Items_and_cells_that_are_selected_are_coded_as_a_whole_and_one_step_undoes_them()
    {
        PadEditor items = Open(List(0, 0, (0, "one"), (0, "two"), (0, "three"))).Into();
        items.Move(PadDirection.Down, extend: true);
        Assert.Null(items.WriteInlineCode());
        Assert.Equal("`one`/`two`/three", Items(items));
        items.Undo();
        Assert.Equal("one/two/three", Items(items));
        items.Redo();
        Assert.Equal("`one`/`two`/three", Items(items));

        PadEditor cells = Open(Grid(0, 0, [5, 5], false, ["a", ""], ["b c", "d"])).Into();
        cells.Move(PadDirection.Right, extend: true);
        cells.Move(PadDirection.Down, extend: true);
        Assert.Null(cells.WriteInlineCode());
        Assert.Equal("`a`,;`b c`,`d`", Cells(cells));
        Assert.Equal(PadReader.Read(cells.Pad.Text).Pad!.Text, cells.Pad.Text);
        cells.Undo();
        Assert.Equal("a,;b c,d", Cells(cells));
    }

    [Theory]
    [InlineData("one ¦", "one `two`")]
    [InlineData("¦", "`two`")]
    [InlineData("one  ¦", "one  `two`")]
    public void Typed_text_is_written_as_code_at_the_caret_and_the_spaces_stay(string before, string after)
    {
        PadEditor editor = Place(Text(Plain(before), w: 30, h: 5), before);
        Assert.Null(editor.InlineCodeAtCaret());
        Assert.Null(editor.WriteInlineCodeAtCaret("two"));
        Assert.Equal(after, Raw(editor));
        Assert.Equal(Plain(after).Length, ((TextCursor)editor.Cursor).Offset);
    }

    [Theory]
    [InlineData("one ¦three", "one ``two``three")]
    [InlineData("on¦e", "on``two``e")]
    public void Inside_a_word_the_code_is_written_with_the_unconstrained_marks(string before, string after)
    {
        PadEditor editor = Place(Text(Plain(before), w: 30, h: 5), before);
        Assert.Null(editor.WriteInlineCodeAtCaret("two"));
        Assert.Equal(after, Raw(editor));
    }

    [Fact]
    public void Code_at_the_caret_is_replaced_and_plain_text_follows()
    {
        PadEditor editor = Place(Text("one `two`", w: 30, h: 5), "one `t¦wo`");
        Assert.Equal("two", editor.InlineCodeAtCaret());
        Assert.Null(editor.WriteInlineCodeAtCaret("three"));
        Assert.Equal("one `three`", Raw(editor));
        Assert.Equal(11, ((TextCursor)editor.Cursor).Offset);

        // The typed letter is plain text: the code is written again with marks that do not take it in.
        Assert.True(editor.Type("x"));
        Assert.Equal("one ``three``x", Raw(editor));
        Assert.Null(editor.InlineCodeAtCaret());
    }

    [Fact]
    public void In_an_empty_text_the_code_is_the_whole_text()
    {
        PadEditor editor = Place(Text(string.Empty, w: 30, h: 5), "¦");
        Assert.Null(editor.WriteInlineCodeAtCaret("two"));
        Assert.Equal("`two`", Raw(editor));
        Assert.Null(editor.InlineCodeAtCaret());
    }

    [Fact]
    public void In_source_the_code_at_the_caret_is_written_over_the_raw_text()
    {
        PadEditor editor = Place(Text("one `two`", w: 30, h: 5), "one `t¦wo`", source: true);
        Assert.Equal("two", editor.InlineCodeAtCaret());
        Assert.Null(editor.WriteInlineCodeAtCaret("three"));
        Assert.Equal("one `three`", Raw(editor));
    }

    [Fact]
    public void Where_there_is_no_text_the_formatting_says_so()
    {
        PadEditor canvas = Open(Text("one", x: 10, y: 10, w: 10, h: 3));
        Assert.Equal(InlineFormatter.NothingToFormat, canvas.WriteInlineCode());
        Assert.False(canvas.CanUndo);
    }
}
