using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>The keys on the list items and headings of a text block. ¦ is the caret and « where a selection starts.</summary>
public class ListKeysTests
{
    private static PadEditor At(string marked)
    {
        int anchor = marked.IndexOf('«');
        string text = marked.Replace("«", "");
        int offset = text.IndexOf('¦');
        anchor = anchor < 0 ? offset : anchor > offset ? anchor - 1 : anchor;
        text = text.Remove(offset, 1);
        PadEditor editor = Open(Text(text, w: 30)).Into();
        int id = editor.Pad.Blocks[0].Id;
        editor.MoveTo(new TextCursor(id, TextPlace.Whole, offset, anchor, null), default);
        return editor;
    }

    private static string Marked(PadEditor editor)
    {
        var cursor = (TextCursor)editor.Cursor;
        string text = ((TextBlock)editor.Pad.Blocks[0]).Content;
        text = text.Insert(cursor.Offset, "¦");
        return cursor.Anchor == cursor.Offset ? text : text.Insert(cursor.Anchor > cursor.Offset ? cursor.Anchor + 1 : cursor.Anchor, "«");
    }

    private static void Press(PadEditor editor, string key) => Assert.True(key switch
    {
        "Enter" => editor.Enter(),
        "ShiftEnter" => editor.NewLine(),
        "Backspace" => editor.Backspace(),
        "CtrlBackspace" => editor.DeleteWordLeft(),
        "Delete" => editor.Delete(),
        "Tab" => editor.Tab(),
        "ShiftTab" => editor.Tab(back: true),
        _ => editor.Type(key),
    }, key);

    /// <summary>Presses a key, checks the text and the drawn caret, and takes it back and makes it again in one step.</summary>
    private static void Step(PadEditor editor, string key, string expected, int row, int column)
    {
        string before = Marked(editor);
        Press(editor, key);
        Assert.Equal(expected, Marked(editor));
        Assert.Equal(new PadPoint(column + 1, row + 1), editor.Layout.CursorCell);
        Assert.Equal(((TextBlock)editor.Pad.Blocks[0]).Content,
            ((TextBlock)PadReader.Read(editor.Pad.Text).Pad!.Blocks[0]).Content);
        Assert.True(editor.Undo());
        Assert.Equal(before, Marked(editor));
        Assert.True(editor.Redo());
        Assert.Equal(expected, Marked(editor));
    }

    [Theory]
    [InlineData("* a¦", "* a\n* ¦{empty}", 1, 2, "* a\n* x¦", 1, 3)]
    [InlineData("* ¦one", "* {empty}\n* ¦one", 1, 2, "* {empty}\n* x¦one", 1, 3)]
    [InlineData("* al¦pha", "* al\n* ¦pha", 1, 2, "* al\n* x¦pha", 1, 3)]
    [InlineData("* *bo¦ld*", "* *bo*\n* *¦ld*", 1, 2, "* *bo*\n* *x¦ld*", 1, 3)]
    [InlineData(". one¦", ". one\n. ¦{empty}", 1, 3, ". one\n. x¦", 1, 4)]
    [InlineData("1. one¦", "1. one\n2. ¦{empty}", 1, 3, "1. one\n2. x¦", 1, 4)]
    [InlineData("* [x] one¦", "* [x] one\n* [ ] ¦{empty}", 1, 6, "* [x] one\n* [ ] x¦", 1, 7)]
    [InlineData("** a¦", "** a\n** ¦{empty}", 1, 2, "** a\n** x¦", 1, 3)]
    [InlineData("intro\n\n* a¦\n* b", "intro\n\n* a\n* ¦{empty}\n* b", 3, 2, "intro\n\n* a\n* x¦\n* b", 3, 3)]
    [InlineData("* a\n* ¦{empty}", "* a\n\n¦", 2, 0, "* a\n\nx¦", 2, 1)]
    [InlineData("* a\n* ¦{empty}\n* b", "* a\n\n¦\n\n* b", 2, 0, "* a\n\nx¦\n\n* b", 2, 1)]
    [InlineData("* ¦{empty}", "¦", 0, 0, "x¦", 0, 1)]
    [InlineData("  two¦", "  two\n  ¦", 2, 2, "  two\n  x¦", 2, 1)]
    public void Enter_then_a_letter(string start, string entered, int row, int column, string typed, int typedRow, int typedColumn)
    {
        PadEditor editor = At(start);
        Step(editor, "Enter", entered, row, column);
        Step(editor, "x", typed, typedRow, typedColumn);
    }

    [Theory]
    [InlineData("* ¦one", "¦one", 0, 0, "x¦one", 0, 1)]
    [InlineData("* a\n* ¦b", "* a\n\n¦b", 2, 0, "* a\n\nx¦b", 2, 1)]
    [InlineData("* a\n** ¦b", "* a\n* ¦b", 1, 2, "* a\n* x¦b", 1, 3)]
    [InlineData("* a\n* ¦{empty}", "* a¦", 0, 3, "* ax¦", 0, 4)]
    [InlineData("* a\n** ¦{empty}", "* a¦", 0, 3, "* ax¦", 0, 4)]
    [InlineData("* [ ] ¦t", "¦t", 0, 0, "x¦t", 0, 1)]
    public void Backspace_at_the_start_of_an_item(string start, string removed, int row, int column, string typed, int typedRow, int typedColumn)
    {
        foreach (string key in new[] { "Backspace", "CtrlBackspace" })
        {
            PadEditor editor = At(start);
            Step(editor, key, removed, row, column);
            Step(editor, "x", typed, typedRow, typedColumn);
        }
    }

    [Fact]
    public void Backspace_at_a_formatted_start_of_an_item_makes_a_paragraph()
    {
        PadEditor editor = At("* a\n* *¦bold*");
        Press(editor, "Backspace");
        Assert.Equal("* a\n\n¦*bold*", Marked(editor));
    }

    [Fact]
    public void Enter_then_Backspace_takes_the_item_away()
    {
        PadEditor editor = At("* a¦\n* b");
        Step(editor, "Enter", "* a\n* ¦{empty}\n* b", 1, 2);
        Step(editor, "Backspace", "* a¦\n* b", 0, 3);
        Step(editor, "x", "* ax¦\n* b", 0, 4);
    }

    [Fact]
    public void An_item_that_loses_its_text_stays_an_item()
    {
        PadEditor editor = At("* a\n* x¦");
        Step(editor, "Backspace", "* a\n* {empty}¦", 1, 2);
        Step(editor, "y", "* a\n* y¦", 1, 3);
    }

    [Fact]
    public void A_space_and_a_paste_go_into_an_empty_item()
    {
        PadEditor editor = At("* a¦");
        Press(editor, "Enter");
        Assert.True(editor.Paste("new"));
        Assert.Equal("* a\n* new¦", Marked(editor));
    }

    [Theory]
    [InlineData("* a\n* ¦b", "Tab", "* a\n** ¦b", 1, 4)]
    [InlineData("* a\n* b¦", "Tab", "* a\n** b¦", 1, 5)]
    [InlineData("* a\n** ¦b", "ShiftTab", "* a\n* ¦b", 1, 2)]
    [InlineData("* a\n* ¦{empty}", "Tab", "* a\n** ¦{empty}", 1, 4)]
    [InlineData(". a\n. ¦b", "Tab", ". a\n.. ¦b", 1, 6)]
    [InlineData("* a\n* b\n** c¦", "ShiftTab", "* a\n* b\n* c¦", 2, 3)]
    [InlineData("* a\n* «b\n* c¦", "Tab", "* a\n** «b\n** c¦", 2, 5)]
    [InlineData("* a\n** «b\n** c¦", "ShiftTab", "* a\n* «b\n* c¦", 2, 3)]
    [InlineData("* a\n* ¦b +\nmore", "Tab", "* a\n** ¦b +\nmore", 1, 4)]
    [InlineData("te¦xt", "Tab", "  te¦xt", 1, 2)]
    [InlineData("  te¦xt", "ShiftTab", "te¦xt", 0, 2)]
    [InlineData("«text\n\n* a¦", "Tab", "  «text\n  \n  * a¦", 3, 3)]
    public void Tab_and_ShiftTab(string start, string key, string expected, int row, int column) =>
        Step(At(start), key, expected, row, column);

    [Theory]
    [InlineData("* ¦a", "Tab")]
    [InlineData("* ¦a", "ShiftTab")]
    [InlineData("- a\n- ¦b", "Tab")]
    public void An_item_that_cannot_change_its_level_stays(string start, string key)
    {
        PadEditor editor = At(start);
        Assert.False(key == "Tab" ? editor.Tab() : editor.Tab(back: true));
        Assert.Equal(start, Marked(editor));
    }

    [Theory]
    [InlineData("* a¦\n* b", PadDirection.Right, "* a\n* ¦b")]
    [InlineData("* a\n* ¦b", PadDirection.Left, "* a¦\n* b")]
    [InlineData("* a¦\n** [x] b", PadDirection.Right, "* a\n** [x] ¦b")]
    [InlineData("* a¦\n* {empty}", PadDirection.Right, "* a\n* ¦{empty}")]
    public void Left_and_Right_do_not_stop_in_a_marker(string start, PadDirection direction, string expected)
    {
        PadEditor editor = At(start);
        Assert.True(editor.Move(direction));
        Assert.Equal(expected, Marked(editor));
    }

    [Fact]
    public void ShiftEnter_stays_in_the_item()
    {
        PadEditor editor = At("* al¦pha");
        Step(editor, "ShiftEnter", "* al\n¦pha", 1, 2);
        Step(editor, "x", "* al\nx¦pha", 1, 3);
    }

    [Theory]
    [InlineData("one¦\n\n* two")]
    [InlineData("one¦\n\n\n* two")]
    [InlineData("one¦\n\n. two")]
    [InlineData("one¦\n\n* {empty}")]
    [InlineData("one¦\n\n== Head")]
    [InlineData("* one¦\n\n== Head")]
    [InlineData("* one¦\n* two")]
    [InlineData("* one¦\n\n* two")]
    public void Delete_does_not_take_a_marker_into_the_text(string start)
    {
        foreach (bool word in new[] { false, true })
        {
            PadEditor editor = At(start);
            Assert.False(word ? editor.DeleteWordRight() : editor.Delete());
            Assert.Equal(start, Marked(editor));
        }
    }

    [Theory]
    [InlineData("one¦\n* two", "one¦* two")]
    [InlineData("* a\n* ¦{empty}\n* b", "* a\n* ¦b")]
    public void Delete_joins_lines_as_mdedit_does(string start, string expected)
    {
        PadEditor editor = At(start);
        Press(editor, "Delete");
        Assert.Equal(expected, Marked(editor));
    }

    [Fact]
    public void The_header_stays_and_source_mode_is_unchanged()
    {
        PadEditor editor = At("* a¦");
        string header = editor.Pad.Header;
        Assert.True(editor.ToggleSource());
        Press(editor, "Enter");
        Assert.Equal("* a\n¦", Marked(editor));
        Assert.Equal(header, editor.Pad.Header);
    }

    [Fact]
    public void Enter_with_a_selection_replaces_it()
    {
        PadEditor editor = At("* a«bc¦d");
        Step(editor, "Enter", "* a\n* ¦d", 1, 2);
    }

    [Theory]
    [InlineData("* one\n* two")]
    [InlineData(". one\n. two")]
    [InlineData("* [ ] one")]
    public void Ctrl_home_home_and_a_click_put_the_caret_at_the_first_items_text(string text)
    {
        int content = text.IndexOf("one", StringComparison.Ordinal);
        string expected = text.Insert(content, "¦");
        PadEditor editor = At(text + "¦");
        Assert.True(editor.ToStart());
        Assert.Equal(expected, Marked(editor));

        editor = At(expected.Replace("on¦e", "one").Replace("¦one", "on¦e"));
        Assert.True(editor.Home());
        Assert.Equal(expected, Marked(editor));

        editor = At(text + "¦");
        PadRect rect = editor.Layout.Blocks[0].Rect;
        Assert.True(editor.PressAt(new PadPoint(rect.X + 1, rect.Y + 1)));
        Assert.Equal(expected, Marked(editor));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("ShiftEnter")]
    public void A_line_break_at_the_start_of_a_heading_goes_before_its_marker(string key)
    {
        PadEditor editor = At("== ¦Title");
        Press(editor, key);
        Assert.Equal("\n== ¦Title", Marked(editor));
    }

    [Theory]
    [InlineData("`¦c`", "\n`¦c`")]
    [InlineData("*c¦*", "*c*\n¦")]
    public void A_line_break_at_the_edge_of_formatted_text_goes_outside_its_marks(string before, string after)
    {
        PadEditor editor = At(before);
        Press(editor, "Enter");
        Assert.Equal(after, Marked(editor));
    }

    [Theory]
    [InlineData("one\n¦\n== two", "one\nz¦\n\n== two")]
    [InlineData("¦\n* two", "z¦\n\n* two")]
    public void Text_typed_in_front_of_a_block_does_not_take_its_marker(string before, string after)
    {
        PadEditor editor = At(before);
        Assert.True(editor.Type("z"));
        Assert.Equal(after, Marked(editor));
    }
}
