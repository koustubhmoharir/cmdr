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
