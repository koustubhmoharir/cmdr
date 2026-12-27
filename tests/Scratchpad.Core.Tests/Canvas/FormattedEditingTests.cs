using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class FormattedEditingTests
{
    [Theory]
    [InlineData(false, "*one  x*")]
    [InlineData(true, "*one*  x")]
    public void Only_explicit_save_commits_live_formatting(bool explicitSave, string expected)
    {
        PadEditor editor = Open(Text("*one*", w: 20)).Into();
        editor.ToStart();
        for (int i = 0; i < 4; i++) Assert.True(editor.Move(PadDirection.Right));
        Assert.True(editor.Type(" "));
        Assert.Contains("*one* ", editor.Pad.Text);
        Assert.True(editor.Type(" "));
        Assert.Contains("Bold", editor.TypingIndicator);
        if (explicitSave) editor.NormalizeText();
        Assert.True(editor.Type("x"));
        Assert.Equal(expected, ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Source_view_can_be_toggled_without_changing_the_pad()
    {
        PadEditor editor = Open(Text("*bold*", w: 20)).Into();
        string before = editor.Pad.Text;
        Assert.False(editor.IsSource);
        Assert.True(editor.ToggleSource());
        Assert.True(editor.IsSource);
        Assert.Contains("*bold*", Picture(editor));
        Assert.True(editor.ToggleSource());
        Assert.False(editor.IsSource);
        Assert.Equal(before, editor.Pad.Text);
    }

    [Fact]
    public void Typing_style_is_a_pending_state_and_can_be_undone()
    {
        PadEditor editor = Open(Text("", w: 20)).Into();
        Assert.Null(editor.ToggleBold());
        Assert.Contains("Bold", editor.TypingIndicator);
        Assert.True(editor.Type("hello"));
        Assert.Equal("*hello*", ((TextBlock)editor.Pad.Blocks[0]).Content);
        Assert.True(editor.Undo());
        Assert.Equal("", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }
    [Fact]
    public void Arrow_stops_on_both_sides_of_inline_markup_and_delete_removes_visible_text()
    {
        PadEditor editor = Open(Text("*abc*", w: 20)).Into();
        editor.ToStart();
        Assert.True(editor.Move(PadDirection.Right));
        Assert.Equal(1, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Move(PadDirection.Right));
        Assert.Equal(2, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Backspace());
        Assert.Equal("*bc*", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Typing_with_pending_bold_keeps_spaces_between_words()
    {
        PadEditor editor = Open(Text("", w: 20)).Into();
        editor.ToggleBold();
        editor.Type("hello");
        editor.Type(" ");
        editor.Type("world");
        string content = ((TextBlock)editor.Pad.Blocks[0]).Content;
        Assert.Equal("*hello world*", content);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Toggling_bold_off_after_a_deferred_space_types_plain_text(bool explicitBold)
    {
        PadEditor editor = Open(Text(explicitBold ? "" : "*hello*", w: 20)).Into();
        if (explicitBold)
        {
            editor.ToggleBold();
            editor.Type("hello");
        }
        else
        {
            editor.ToStart();
            for (int i = 0; i < 6; i++) Assert.True(editor.Move(PadDirection.Right));
        }
        Assert.True(editor.Type(" "));
        Assert.Null(editor.ToggleBold());
        Assert.True(editor.Type("world"));
        Assert.Equal("*hello* world", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Theory]
    [InlineData("*one*", "*one  two*")]
    [InlineData("_one_", "_one  two_")]
    [InlineData("[.red]#one#", "[.red]#one  two#")]
    public void Typing_continues_inherited_format_across_spaces(string source, string expected)
    {
        PadEditor editor = Open(Text(source, w: 20)).Into();
        editor.ToStart();
        while (((TextCursor)editor.Cursor).Offset < source.Length - 1)
            Assert.True(editor.Move(PadDirection.Right));
        Assert.True(editor.Type(" "));
        Assert.True(editor.Type(" "));
        Assert.True(editor.Type("two"));
        Assert.Equal(expected, ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Backspace_and_undo_preserve_active_space_for_next_key()
    {
        PadEditor editor = Open(Text("*one*", w: 20)).Into();
        editor.ToStart();
        for (int i = 0; i < 4; i++) Assert.True(editor.Move(PadDirection.Right));
        Assert.True(editor.Type(" "));
        Assert.True(editor.Type(" "));
        Assert.True(editor.Backspace());
        Assert.True(editor.Undo());
        Assert.True(editor.Type("two"));
        Assert.Equal("*one  two*", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Edits_list_items_and_grid_cells()
    {
        foreach (PadBlock block in new PadBlock[] { List(0, 0, (0, "one"), (0, "two")), Grid(0, 0, [10], false, ["one"], ["two"]) })
        {
            PadEditor editor = Open(block).Into();
            editor.Enter();
            editor.Type("!");
            editor.Esc();
            editor.Move(PadDirection.Down);
            editor.Enter();
            editor.Type("?");
            Assert.Contains("one!", editor.Pad.Text);
            Assert.Contains("two?", editor.Pad.Text);
        }
    }

    [Fact]
    public void Selection_can_delete_a_formatted_span_to_empty()
    {
        PadEditor editor = Open(Text("*abc*", w: 20)).Into();
        editor.SelectAll();
        Assert.True(editor.Delete());
        Assert.Equal("", ((TextBlock)editor.Pad.Blocks[0]).Content);
        Assert.Equal(0, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Type("x"));
        Assert.Contains("x", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void Completed_inline_format_has_a_literal_undo_state()
    {
        PadEditor editor = Open(Text("", w: 20)).Into();
        foreach (char c in "*bold*") editor.Type(c.ToString());
        Assert.Equal("*bold*", ((TextBlock)editor.Pad.Blocks[0]).Content);
        Assert.True(editor.Undo());
        string literal = ((TextBlock)editor.Pad.Blocks[0]).Content;
        Assert.StartsWith("\\*", literal);
        Assert.Equal("*bold*", literal.Replace("\\", string.Empty));
        Assert.True(editor.Redo());
        Assert.Equal("*bold*", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }
    [Fact]
    public void Attribute_expansion_is_one_source_boundary()
    {
        Pad pad = PadAssert.Read(":termex-scratchpad: 1\n:name: hello\n\n[x=0,y=0,w=20]\n****\n{name} world\n****\n");
        var editor = new PadEditor(pad);
        editor.Into();
        editor.ToStart();
        Assert.True(editor.Move(PadDirection.Right));
        Assert.Equal(6, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Backspace());
        Assert.Equal(" world", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }
    [Fact]
    public void Shift_arrows_select_visible_characters_across_nested_markup()
    {
        PadEditor editor = Open(Text("*_ab_*", w: 20)).Into();
        editor.ToStart();
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal((3, 0), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal((4, 0), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));
        Assert.True(editor.Move(PadDirection.Left, extend: true));
        Assert.Equal(3, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Move(PadDirection.Left, extend: true));
        Assert.Equal((0, 0), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));

        editor.ToEnd();
        Assert.True(editor.Move(PadDirection.Left, extend: true));
        Assert.Equal((3, 6), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal((6, 6), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));
    }

    [Fact]
    public void Plain_arrows_keep_all_nested_inline_boundaries()
    {
        PadEditor editor = Open(Text("*_ab_*", w: 20)).Into();
        editor.ToStart();
        for (int expected = 1; expected <= 6; expected++)
        {
            Assert.True(editor.Move(PadDirection.Right));
            Assert.Equal(expected, ((TextCursor)editor.Cursor).Offset);
        }

        for (int expected = 5; expected >= 0; expected--)
        {
            Assert.True(editor.Move(PadDirection.Left));
            Assert.Equal(expected, ((TextCursor)editor.Cursor).Offset);
        }
    }

    [Fact]
    public void Source_selection_keeps_source_character_steps()
    {
        PadEditor editor = Open(Text("*_ab_*", w: 20)).Into();
        editor.ToggleSource();
        editor.ToStart();
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal((1, 0), (((TextCursor)editor.Cursor).Offset, ((TextCursor)editor.Cursor).Anchor));
    }

    [Fact]
    public void Shift_arrows_treat_a_line_break_as_one_character()
    {
        PadEditor editor = Open(Text("a\nb", w: 20)).Into();
        editor.ToStart();
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal(1, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal(2, ((TextCursor)editor.Cursor).Offset);
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.Equal(3, ((TextCursor)editor.Cursor).Offset);
    }

    [Fact]
    public void Word_deletion_takes_a_line_break_as_a_stop_of_its_own()
    {
        PadEditor editor = Open(Text("one\ntwo", w: 20)).Into();
        PlaceCaret(editor, 7);
        foreach (string expected in new[] { "one\n¦", "one¦", "¦" })
        {
            Assert.True(editor.DeleteWordLeft());
            Assert.Equal(expected, Marked(editor));
        }
    }

    [Theory]
    [InlineData("one\n¦two", "DeleteWordLeft", "one¦two")]
    [InlineData("one¦\ntwo", "DeleteWordRight", "one¦two")]
    [InlineData("one two\n\nthree¦", "DeleteWordLeft", "one two\n\n¦")]
    [InlineData("one\n¦two", "Backspace", "one¦two")]
    [InlineData("one¦\ntwo", "Delete", "one¦two")]
    [InlineData("one\n\n¦two", "Backspace", "one\n¦two")]
    [InlineData("one +\n¦two", "Backspace", "one¦two")]
    [InlineData("one +\n¦two", "DeleteWordLeft", "one¦two")]
    [InlineData("one¦ +\ntwo", "Delete", "one¦two")]
    [InlineData("one¦ +\ntwo", "DeleteWordRight", "one¦two")]
    [InlineData("one +¦\ntwo", "Delete", "one¦two")]
    [InlineData("*one*\n*¦two*", "Backspace", "**one**¦**two**")]
    [InlineData("*one*\n*¦two*", "DeleteWordLeft", "**one**¦**two**")]
    [InlineData("*one¦*\ntwo", "Delete", "**one¦**two")]
    [InlineData("*one¦*\ntwo", "DeleteWordRight", "**one¦**two")]
    [InlineData("one\n¦\\*two*", "Backspace", "one¦\\*two*")]
    [InlineData("one\n\\¦*two*", "Backspace", "one¦\\*two*")]
    [InlineData("one\n¦{empty}two", "Backspace", "one¦{empty}two")]
    [InlineData("one\n{empty}¦two", "Backspace", "one¦{empty}two")]
    [InlineData("one\n¦{nbsp}two", "Backspace", "one¦{nbsp}two")]
    [InlineData("one\n¦link:x[two]", "Backspace", "one¦link:x[two]")]
    [InlineData("one\nlink:x[¦two]", "Backspace", "one¦link:x[two]")]
    [InlineData("one\n¦[.red]#two#", "Backspace", "one¦[.red]##two##")]
    [InlineData("one\n[.red]#¦two#", "Backspace", "one¦[.red]##two##")]
    public void Deleting_at_a_line_break_takes_just_the_break(string before, string command, string after)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        Assert.True(Run(editor, command));
        Assert.Equal(after, Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal(before, Marked(editor));
    }

    [Theory]
    [InlineData("one\n\n== ¦two", "one\n\n¦two")]
    [InlineData("== *¦two*", "¦*two*")]
    [InlineData("== ¦two\nthree", "¦two\n\nthree")]
    public void Deleting_back_over_a_heading_marker_makes_it_a_paragraph(string before, string after)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        Assert.True(editor.Backspace());
        Assert.Equal(after, Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal(before, Marked(editor));
    }

    [Theory]
    [InlineData("one\n¦\n* two", "Backspace")]
    [InlineData("one\n¦\n== two", "Backspace")]
    [InlineData("* one\n\n¦two", "Backspace")]
    [InlineData("* one\n¦\ntwo", "Backspace")]
    [InlineData("* one¦\n\ntwo", "Delete")]
    [InlineData("* one¦\n\n\ntwo", "Delete")]
    [InlineData("* one\n¦\ntwo", "Delete")]
    [InlineData("* one¦\n\ntwo", "DeleteWordRight")]
    public void A_blank_line_that_keeps_a_block_apart_is_not_deleted(string before, string command)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        Assert.False(Run(editor, command));
        Assert.Equal(before, Marked(editor));
    }

    [Theory]
    [InlineData("one\n\n¦\n* two", "one\n¦\n* two")]
    [InlineData("* one\n\n\n¦two", "* one\n\n¦two")]
    public void A_blank_line_beyond_the_one_that_keeps_a_block_apart_is_deleted(string before, string after)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        Assert.True(editor.Backspace());
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("one\n\n|===\n|¦a |b\n|===", false)]
    [InlineData("|===\n|a |b¦\n|===", true)]
    [InlineData("one\n\n----\n¦code\n----", false)]
    [InlineData("----\ncode¦\n----", true)]
    [InlineData("....\n¦code\n....", false)]
    [InlineData("....\ncode¦\n....", true)]
    [InlineData("====\n¦text\n====", false)]
    [InlineData("====\ntext¦\n====", true)]
    [InlineData("****\n¦text\n****", false)]
    [InlineData("****\ntext¦\n****", true)]
    [InlineData("--\n¦text\n--", false)]
    [InlineData("--\ntext¦\n--", true)]
    [InlineData("* one¦\n* two", true)]
    [InlineData("one\n¦\n* two", true)]
    [InlineData("one\n¦\n== two", true)]
    public void A_line_break_that_holds_structure_is_not_deleted(string before, bool forward)
    {
        foreach (string command in forward ? new[] { "Delete", "DeleteWordRight" } : ["Backspace", "DeleteWordLeft"])
        {
            PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
            PlaceCaret(editor, before.IndexOf('¦'));
            Assert.False(Run(editor, command));
            Assert.Equal(before, Marked(editor));
        }
    }

    [Theory]
    [InlineData("----\nco\n¦de\n----", "Backspace", "----\nco¦de\n----")]
    [InlineData("----\nco¦\nde\n----", "Delete", "----\nco¦de\n----")]
    [InlineData("----\nco\n\n¦de\n----", "Backspace", "----\nco\n¦de\n----")]
    [InlineData("====\none\n¦two\n====", "Backspace", "====\none¦two\n====")]
    [InlineData("one\n¦\ntwo", "Delete", "one\n¦two")]
    [InlineData("one¦\n// c\ntwo", "Delete", "one¦// c\ntwo")]
    public void Lines_inside_a_block_and_prose_lines_still_join(string before, string command, string after)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        Assert.True(Run(editor, command));
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Word_moves_stop_at_line_breaks_as_in_source(bool forward)
    {
        const string content = "one two\n\nthree";
        List<int> Offsets(bool source)
        {
            PadEditor editor = Open(Text(content, w: 20)).Into();
            if (source) Assert.True(editor.ToggleSource());
            PlaceCaret(editor, forward ? 0 : content.Length);
            var offsets = new List<int>();
            while (editor.Jump(forward ? PadDirection.Right : PadDirection.Left))
                offsets.Add(((TextCursor)editor.Cursor).Offset);
            return offsets;
        }

        Assert.Equal(Offsets(source: true), Offsets(source: false));
    }

    [Fact]
    public void Word_deletion_is_an_undo_step_of_its_own()
    {
        PadEditor editor = Open(Text("one two", w: 20)).Into();
        PlaceCaret(editor, 7);
        Assert.True(editor.Backspace());
        Assert.True(editor.DeleteWordLeft());
        Assert.True(editor.Backspace());
        Assert.True(editor.Backspace());
        Assert.Equal("on¦", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("one ¦", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("one tw¦", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("one two¦", Marked(editor));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Line_breaks_in_items_and_cells_are_deleted_like_those_in_text(bool grid)
    {
        PadEditor editor = Open(grid ? Grid(0, 0, [10], false, ["one\ntwo"]) : List(0, 0, (0, "one\ntwo"))).Into();
        editor.IntoText();
        string Value() => editor.Pad.Blocks[0] is GridBlock cells ? cells.Rows[0][0] : ((ListBlock)editor.Pad.Blocks[0]).Items[0].Text;

        foreach (string expected in new[] { "one\n", "one", "" })
        {
            Assert.True(editor.DeleteWordLeft());
            Assert.Equal(expected, Value());
        }

        Assert.True(editor.Undo());
        Assert.True(editor.Undo());
        Assert.True(editor.Undo());
        Assert.Equal("one\ntwo", Value());
        PlaceCaret(editor, 4);
        Assert.True(editor.Backspace());
        Assert.Equal("onetwo", Value());
        Assert.True(editor.Undo());
        PlaceCaret(editor, 3);
        Assert.True(editor.DeleteWordRight());
        Assert.Equal("onetwo", Value());
    }

    // A command of one character types it.
    [Theory]
    [InlineData("x ¦*a*", "Backspace", "x¦**a**")]
    [InlineData("*one* ¦two", "Backspace", "**one**¦two")]
    [InlineData("¦`e`", "x", "x¦``e``")]
    [InlineData("`a¦b`", "`", "`a`¦b`")]
    [InlineData("\\¦*b*", "q", "q¦\\*b*")]
    [InlineData("o ¦*a*", " q", "o  q¦**a**")]
    public void Edits_keep_neighbouring_marks_escapes_and_code(string before, string command, string after)
    {
        PadEditor editor = Open(Text(before.Replace("¦", ""), w: 20)).Into();
        PlaceCaret(editor, before.IndexOf('¦'));
        if (command == "Backspace") Assert.True(editor.Backspace());
        else foreach (char key in command) Assert.True(editor.Type(key.ToString()));
        Assert.Equal(after, Marked(editor));
        Assert.True(editor.Type("z"));
        Assert.Equal(after.Replace("¦", "z¦"), Marked(editor));
        while (((TextBlock)editor.Pad.Blocks[0]).Content != before.Replace("¦", "")) Assert.True(editor.Undo());
    }

    [Fact]
    public void A_space_that_completes_a_construct_has_a_literal_undo_state()
    {
        PadEditor editor = Open(Text("*b*word", w: 20)).Into();
        PlaceCaret(editor, 3);
        Assert.True(editor.Type(" "));
        Assert.Equal("*b* ¦word", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("\\*b* ¦word", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("*b*¦word", Marked(editor));
    }

    [Fact]
    public void A_style_that_widens_over_code_leaves_the_caret_after_the_typed_character()
    {
        PadEditor editor = Open(Text("`e`", w: 20)).Into();
        PlaceCaret(editor, 1);
        Assert.Null(editor.ToggleBold());
        Assert.True(editor.Type("j"));
        Assert.Equal("*`j¦e`*", Marked(editor));
        Assert.True(editor.Type("k"));
        Assert.Equal("*`jk¦e`*", Marked(editor));
        Assert.True(editor.Undo());
        Assert.Equal("`¦e`", Marked(editor));
    }

    private static void PlaceCaret(PadEditor editor, int offset)
    {
        var cursor = (TextCursor)editor.Cursor;
        if (cursor.Offset != offset || cursor.Anchor != offset)
        {
            Assert.True(editor.MoveTo(cursor with { Offset = offset, Anchor = offset }, default));
        }
    }

    private static string Marked(PadEditor editor) =>
        ((TextBlock)editor.Pad.Blocks[0]).Content.Insert(((TextCursor)editor.Cursor).Offset, "¦");

    private static bool Run(PadEditor editor, string command) => command switch
    {
        "Backspace" => editor.Backspace(),
        "Delete" => editor.Delete(),
        "DeleteWordLeft" => editor.DeleteWordLeft(),
        _ => editor.DeleteWordRight(),
    };
}
