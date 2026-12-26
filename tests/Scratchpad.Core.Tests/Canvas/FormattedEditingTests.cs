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
}
