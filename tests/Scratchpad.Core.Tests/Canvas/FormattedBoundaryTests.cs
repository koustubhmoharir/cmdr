using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Keys at the edges of markers, formats and blocks in a note's formatted text.</summary>
public class FormattedBoundaryTests
{
    [Theory]
    [InlineData("* ¦b", "* {empty}\n¦b", "* {empty}\nx¦b")]
    [InlineData("- a\n- ¦b", "- a\n- {empty}\n¦b", "- a\n- {empty}\nx¦b")]
    public void A_new_line_at_the_start_of_an_item_keeps_its_marker(string before, string after, string typed)
    {
        PadEditor editor = Note(before);
        Assert.True(editor.NewLine());
        Assert.Equal(after, Marked(editor));
        Assert.True(editor.Type("x"));
        Assert.Equal(typed, Marked(editor));
    }

    [Fact]
    public void Deleting_that_new_line_takes_its_placeholder()
    {
        PadEditor editor = Note("* ¦b");
        Assert.True(editor.NewLine());
        Assert.True(editor.Backspace());
        Assert.Equal("* ¦b", Marked(editor));
    }

    [Theory]
    [InlineData("* [ ] ¦t", "¦t")]
    [InlineData("* a\n* [ ] ¦t", "* a¦t")]
    public void A_task_box_is_no_part_of_the_text(string before, string after)
    {
        PadEditor editor = Note(before);
        editor.Move(PadDirection.Left, extend: true);
        editor.Backspace();
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("* {empty}\n¦t")]
    public void A_line_after_an_item_without_text_on_its_first_keeps_the_caret(string marked)
    {
        PadEditor editor = Note(marked);
        Assert.Equal(marked, Marked(editor));
    }

    [Fact]
    public void Deleting_a_blank_line_before_a_list_keeps_its_marker()
    {
        PadEditor editor = Note("\n. ¦o\n. t");
        Assert.True(editor.Move(PadDirection.Left, extend: true));
        Assert.True(editor.Backspace());
        Assert.Equal(". ¦o\n. t", Marked(editor));
    }

    [Theory]
    [InlineData("*b¦d*", "*b*\n*¦d*")]
    [InlineData("_b¦d_", "_b_\n_¦d_")]
    [InlineData("`b¦d`", "`b`\n`¦d`")]
    [InlineData("[.red]#b¦d#", "[.red]#b#\n[.red]#¦d#")]
    [InlineData("*a ¦b*", "*a* \n*¦b*")]
    [InlineData("x ¦y", "x \n¦y")]
    public void A_line_break_in_a_format_leaves_two_formatted_parts(string before, string after)
    {
        foreach (bool hard in new[] { false, true })
        {
            PadEditor editor = Note(before);
            Assert.True(hard ? editor.NewLine() : editor.Enter());
            Assert.Equal(after, Marked(editor));
        }
    }

    [Theory]
    [InlineData("*b¦d*", "*b*\n\n*¦d*")]
    public void A_second_line_break_stays_outside_the_parts(string before, string after)
    {
        PadEditor editor = Note(before);
        Assert.True(editor.Enter());
        Assert.True(editor.Enter());
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("¦* b\nc", "* ¦b\nc")]
    [InlineData("¦== T", "== ¦T")]
    [InlineData("¦*b*", "¦*b*")]
    public void Entering_a_note_lands_on_text(string content, string expected)
    {
        PadEditor editor = Open(Text(content.Replace("¦", ""), w: 20)).Into();
        Assert.Equal(expected, Marked(editor));
    }

    [Theory]
    [InlineData("= T¦e", "= T\n\n= ¦e")]
    [InlineData("== T¦e", "== T\n\n== ¦e")]
    public void Enter_in_a_heading_splits_it(string before, string after)
    {
        PadEditor editor = Note(before);
        Assert.True(editor.Enter());
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("`c¦` x", "DeleteWordRight", "``c¦``x")]
    [InlineData("*b¦* e", "DeleteWordRight", "**b¦**e")]
    [InlineData("*n*¦t", "Delete", "\\*n*¦")]
    [InlineData("\\*n*¦", "Backspace", "*n¦")]
    [InlineData("\\*n*¦", "q", "*n*q¦")]
    public void Literal_marks_stay_literal_and_formats_stay_formats(string before, string key, string after)
    {
        PadEditor editor = Note(before);
        Assert.True(key switch
        {
            "Delete" => editor.Delete(),
            "Backspace" => editor.Backspace(),
            "DeleteWordRight" => editor.DeleteWordRight(),
            _ => editor.Type(key),
        });
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("= ¦A b", "= {empty}¦ b")]
    [InlineData("* ¦A b", "* {empty}¦ b")]
    [InlineData("* A¦\nb", "* ¦{empty}\nb")]
    [InlineData("* t¦\n\\", "* ¦{empty}\n\\")]
    public void A_marker_stays_one_when_its_first_line_loses_its_text(string before, string after)
    {
        PadEditor editor = Note(before);
        Assert.True(before.Contains("A¦", StringComparison.Ordinal) || before.Contains("t¦", StringComparison.Ordinal)
            ? editor.Backspace() : editor.Delete());
        Assert.Equal(after.Replace("¦", ""), ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Theory]
    [InlineData("\\*¦n*", "*\n¦n*")]
    [InlineData("\\*n¦*", "*n\n¦*")]
    [InlineData("\\¦*n*", "\n¦\\*n*")]
    [InlineData("_i_¦w", "\\_i_\n¦w")]
    public void A_line_break_leaves_literal_marks_literal(string before, string after)
    {
        foreach (bool hard in new[] { false, true })
        {
            PadEditor editor = Note(before);
            Assert.True(hard ? editor.NewLine() : editor.Enter());
            Assert.Equal(after, Marked(editor));
        }
    }

    [Fact]
    public void An_emptied_item_leaves_the_literal_marks_of_its_next_line()
    {
        PadEditor editor = Note("** b¦\n\\*n*");
        Assert.True(editor.Backspace());
        Assert.Equal("** {empty}\n\\*n*", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Fact]
    public void A_line_break_over_a_selection_in_a_format_keeps_it()
    {
        PadEditor editor = Note("`¦qcode` x");
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        Assert.True(editor.NewLine());
        Assert.DoesNotContain("`\n", ((TextBlock)editor.Pad.Blocks[0]).Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Typing_takes_the_place_of_a_placeholder_that_has_text_behind_it()
    {
        PadEditor editor = Note("== ¦A b");
        Assert.True(editor.Delete());
        Assert.True(editor.Type("z"));
        Assert.Equal("== z¦ b", Marked(editor));
    }

    [Fact]
    public void Backspace_takes_back_the_format_that_the_typed_character_brought()
    {
        PadEditor editor = Note("`¦c`");
        Assert.Null(editor.ToggleBold());
        Assert.True(editor.Type("q"));
        Assert.Equal("*`q¦c`*", Marked(editor));
        Assert.True(editor.Backspace());
        Assert.Equal("`¦c`", Marked(editor));
        Assert.True(editor.Type("q"));
        Assert.Equal("*`q¦c`*", Marked(editor));
    }

    [Theory]
    [InlineData("== ¦T", "Delete")]
    [InlineData("== T¦", "Backspace")]
    public void A_heading_that_loses_its_text_stays_a_heading(string before, string key)
    {
        PadEditor editor = Note(before);
        Assert.True(key == "Delete" ? editor.Delete() : editor.Backspace());
        Assert.Equal("== {empty}¦", Marked(editor));
        Assert.True(editor.Type("q"));
        Assert.Equal("== q¦", Marked(editor));
        Assert.True(editor.Undo());
        Assert.True(editor.Backspace());
        Assert.Equal("¦", Marked(editor));
    }

    [Theory]
    [InlineData("----\n¦c\n----")]
    [InlineData("|===\n|¦a |b\n\n|c |d\n|===")]
    public void The_caret_does_not_stop_on_delimiters(string before)
    {
        PadEditor editor = Note(before);
        editor.Move(PadDirection.Left);
        Assert.Equal(before, Marked(editor));
        editor.ToStart();
        Assert.Equal(before, Marked(editor));
        editor.ToEnd();
        Assert.True(((TextCursor)editor.Cursor).Offset < before.LastIndexOf('\n'));
    }

    [Theory]
    [InlineData("|===\n|a¦ |b\n\n|c |d\n|===", "Delete")]
    [InlineData("|===\n|¦a |b\n\n|c |d\n|===", "Backspace")]
    [InlineData("|===\n|a¦ |b\n\n|c |d\n|===", "Enter")]
    [InlineData("|===\n|a¦ |b\n\n|c |d\n|===", "|")]
    [InlineData("|===\n|a |b¦\n\n|c |d\n|===", "Delete")]
    public void A_key_that_would_change_a_tables_shape_does_nothing(string before, string key)
    {
        PadEditor editor = Note(before);
        _ = key switch
        {
            "Delete" => editor.Delete(),
            "Backspace" => editor.Backspace(),
            "Enter" => editor.Enter(),
            _ => editor.Type(key),
        };
        Assert.Equal(before, Marked(editor));
        Assert.True(editor.Type("x"));
        Assert.Equal(before.Replace("¦", "x¦"), Marked(editor));
    }

    [Fact]
    public void A_removal_does_not_leave_the_caret_on_a_delimiter_line()
    {
        PadEditor editor = Note("|===\na\n\n|===\n* {empty}¦");
        Assert.True(editor.Backspace());
        Assert.Equal("|===\na¦\n\n|===", Marked(editor));
    }

    [Fact]
    public void A_new_line_after_only_opening_marks_keeps_the_marker()
    {
        PadEditor editor = Note("* *¦b*");
        Assert.True(editor.NewLine());
        Assert.Equal("* {empty}\n¦*b*", Marked(editor));
    }

    [Theory]
    [InlineData("> ab¦cd")]
    [InlineData("term:: de¦f")]
    [InlineData("one¦ two")]
    [InlineData("* ab¦cd")]
    [InlineData("* o¦n")]
    [InlineData("= T¦e")]
    public void Backspace_right_after_a_line_break_takes_it_back(string marked)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.NewLine());
        Assert.True(editor.Backspace());
        Assert.Equal(marked, Marked(editor));
    }

    [Theory]
    [InlineData("¦:n: Al")]
    public void Backspace_right_after_a_letter_gives_back_what_was_there(string marked)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.Type("q"));
        Assert.True(editor.Backspace());
        Assert.Equal(marked, Marked(editor));
    }

    [Fact]
    public void A_letter_above_a_delimiter_makes_no_title()
    {
        PadEditor editor = Note("x\n\n1z¦\n----\ncode\n----");
        Assert.True(editor.Type("z"));
        Assert.Equal("x\n\n1zz¦\n\n----\ncode\n----", Marked(editor));
    }

    // A space inside the closing marks is removed by itself, never a mark.
    [Theory]
    [InlineData("**b ¦**e", "**b¦**e")]
    [InlineData("__-**#** ¦__", "__-**#**¦__")]
    [InlineData("[.r]##r ¦##x", "[.r]##r¦##x")]
    [InlineData("[.]##p\nq q ¦##x", "[.]##p\nq q¦##x")]
    [InlineData("**b_. ¦** e", "**b_.¦** e")]
    public void Backspace_over_a_space_inside_a_format_keeps_its_marks(string marked, string expected)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.Backspace());
        Assert.Equal(expected, Marked(editor));
    }

    // A deletion leaves the escapes of other lines alone, and marks left at a line's start do not become a list's marker.
    [Theory]
    [InlineData("*d*¦ e\n\\*n*", "**d**¦e\n\\*n*")]
    [InlineData("\\*¦o* i", "{empty}*¦* i")]
    public void Delete_keeps_what_is_literal(string marked, string expected)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.Delete());
        Assert.Equal(expected, Marked(editor));
    }

    // An item is empty only if no line goes on with it: Enter keeps the marker of one that has text on its next line.
    [Theory]
    [InlineData("* ¦{empty}\na\n* b")]
    [InlineData("1. ¦{empty}\na\n2. b")]
    public void Enter_keeps_the_marker_of_an_item_that_goes_on(string marked)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.Enter());
        string marker = marked[..marked.IndexOf('¦')];
        Assert.Equal(marker + "{empty}\n" + marked.Replace("1. ¦", "2. ¦"), Marked(editor));
    }

    // In a table cell the selection goes and the break may be refused: what is drawn is still what was left.
    [Theory]
    [InlineData("|===\n|a  ¦|d\n|===")]
    [InlineData("\n|===\n| ¦|d\n|===")]
    [InlineData("|===\n|a |¦qb\n|===")]
    public void Enter_over_a_selection_in_a_table_draws_the_caret_where_it_is(string marked)
    {
        PadEditor editor = Note(marked);
        Assert.True(editor.Move(PadDirection.Right, extend: true));
        _ = editor.Layout;
        editor.Enter();
        PadPoint drawn = editor.Layout.CursorCell;
        var cursor = (TextCursor)editor.Cursor;
        editor.MoveTo(cursor with { Offset = 0, Anchor = 0 }, default);
        editor.MoveTo(cursor with { Wanted = null, Editing = null }, default);
        Assert.Equal(drawn, editor.Layout.CursorCell);
    }

    // A marker that an edit forms: deleting leaves it text, and typing its delimiter puts the caret at the item's text.
    [Theory]
    [InlineData("a.x¦ c", "Backspace", "{empty}a.q¦ c")]
    [InlineData("1.x¦ c", "Backspace", "{empty}1.q¦ c")]
    [InlineData("e¦ n", ".", "e. q¦n")]
    [InlineData("1¦ n", ".", "1. q¦n")]
    [InlineData("¦", "q . Space z Backspace", "q. q¦")]
    public void A_formed_marker_is_an_items_as_a_numbers_is(string marked, string keys, string expected)
    {
        PadEditor editor = Note(marked);
        foreach (string key in keys.Split(' '))
            Assert.True(key == "Backspace" ? editor.Backspace() : editor.Type(key == "Space" ? " " : key));
        Assert.True(editor.Type("q"));
        Assert.Equal(expected, Marked(editor));
    }

    // Emptied by Backspace, a lettered item stays one, as a numbered one does.
    [Theory]
    [InlineData("q")]
    [InlineData("1")]
    public void A_typed_item_that_is_emptied_keeps_its_marker(string marker)
    {
        PadEditor editor = Note("¦");
        foreach (string key in new[] { marker, ".", " ", "z" })
            Assert.True(editor.Type(key));
        Assert.True(editor.Backspace());
        Assert.Equal(marker + ". {empty}¦", Marked(editor));
    }

    [Fact]
    public void A_second_line_break_in_literal_marks_shows_no_escape()
    {
        PadEditor editor = Note("\\*n¦o* i");
        Assert.True(editor.Enter());
        Assert.True(editor.Enter());
        Assert.Equal("*n\n\n¦o* i", Marked(editor));
    }

    private static PadEditor Note(string marked)
    {
        PadEditor editor = Open(Text(marked.Replace("¦", ""), w: 40)).Into();
        int at = marked.IndexOf('¦');
        editor.MoveTo((TextCursor)editor.Cursor with { Offset = at, Anchor = at }, default);
        return editor;
    }

    private static string Marked(PadEditor editor) =>
        ((TextBlock)editor.Pad.Blocks[0]).Content.Insert(((TextCursor)editor.Cursor).Offset, "¦");
}
