using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class CaretRowTests
{
    private const string Header = "= T\n:termex-scratchpad: 1\n:hardbreaks-option:\n\n";

    /// <summary>The rows of a text as the cursor in it sees them.</summary>
    private static TextRows Rows(string text, int width = 40, FormattedKind kind = FormattedKind.Block) =>
        new FormattedText(Header, null, null).Get(kind, text, width, editable: true).WithCaretRoom(text, width);

    public static TheoryData<string> Texts => new()
    {
        "", "*one*\ntwo", "`one`\ntwo", "p\n\na\n\nb", "\n\nx", "x\n\n\n", "x\n", "a\n\n\n\n\nb", " \n  \nx",
        "* a\n* b\n** c\n\nAfter", "* {empty}\n\n* b", "* a\n\n\n* b", ". a\n. *b*", "== Head\n\ntext",
        "|===\n|a |b\n\n|c |d\n|===", "----\ncode\n\nmore\n----\nafter", "____\nquoted\n____",
        "one two three four five six seven eight nine ten eleven twelve thirteen fourteen", "wide 漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字 end",
        "e\u0301 *a\u0308*\nx", "a  \nb ", "[.red]#r#\n_i_ +\nz", "https://example.com/a[link] {nbsp}\nz",
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void The_position_of_every_offset_is_a_stop(string text)
    {
        foreach (int width in new[] { 12, 40 })
        {
            TextRows rows = Rows(text, width);
            for (int offset = 0; offset <= text.Length; offset++)
            {
                if (offset != Graphemes.Snap(text, offset)) continue;
                (int row, int column) = rows.PositionOf(offset);
                Assert.InRange(row, 0, rows.Count - 1);
                int stop = rows.FormattedOffsetAt(row, column, text);
                Assert.True((row, column) == rows.PositionOf(stop),
                    $"width {width}, offset {offset} at {(row, column)}: stop {stop} is at {rows.PositionOf(stop)}");
            }
        }
    }

    [Theory]
    [InlineData("*one*\ntwo", 4, 0, 3)]
    [InlineData("*one*\ntwo", 5, 0, 3)]
    [InlineData("`one`\ntwo", 5, 0, 3)]
    [InlineData("p\n\na\n\nb", 4, 2, 1)]
    [InlineData("p\n\na\n\nb", 5, 3, 0)]
    [InlineData("\n\nx", 0, 0, 0)]
    [InlineData("\n\nx", 1, 1, 0)]
    [InlineData("\n\nx", 2, 2, 0)]
    [InlineData("x\n", 2, 1, 0)]
    [InlineData("x\n\n\n", 4, 3, 0)]
    [InlineData("a\n\n* b", 1, 0, 1)]
    public void The_row_comes_from_the_source_line(string text, int offset, int row, int column) =>
        Assert.Equal((row, column), Rows(text).PositionOf(offset));

    [Theory]
    [InlineData((int)FormattedKind.Item)]
    [InlineData((int)FormattedKind.Cell)]
    [InlineData((int)FormattedKind.Block)]
    public void A_trailing_space_moves_the_caret(int text)
    {
        var kind = (FormattedKind)text;
        Assert.Equal((0, 3), Rows("ab ", kind: kind).PositionOf(3));
        Assert.Equal((0, 2), Rows("ab ", kind: kind).PositionOf(2));
        Assert.Equal((0, 4), Rows("*ab*  ", kind: kind).PositionOf(6));
    }

    [Fact]
    public void Keys_and_the_pointer_agree_with_the_drawn_caret()
    {
        PadEditor editor = Open(Text("*one*\ntwo", w: 20)).Into();
        editor.ToStart();
        editor.End();
        Assert.Equal(5, Offset(editor));
        Assert.Equal(new PadPoint(4, 1), editor.Layout.CursorCell);
        Assert.True(editor.Move(PadDirection.Down));
        Assert.Equal(9, Offset(editor));
        Assert.True(editor.Move(PadDirection.Up));
        Assert.Equal(5, Offset(editor));
        editor.Home();
        Assert.Equal(1, Offset(editor));
        editor.PressAt(new PadPoint(15, 1));
        Assert.Equal(5, Offset(editor));
        editor.Type("x");
        Assert.Equal("**one**x\ntwo", ((TextBlock)editor.Pad.Blocks[0]).Content);
    }

    [Theory]
    [InlineData("----\ncode\n\nmore\n----\nafter")]
    [InlineData("|===\n|a |b\n\n|c |d\n|===\nafter")]
    [InlineData("\n\nx\n\n\ny\n\n")]
    public void Down_and_Up_cross_every_row(string text)
    {
        PadEditor editor = Open(Text(text, w: 30)).Into();
        editor.ToStart();
        for (int row = editor.Layout.CursorCell.Y; editor.Move(PadDirection.Down); row = editor.Layout.CursorCell.Y)
            Assert.True(editor.Layout.CursorCell.Y > row || Offset(editor) == text.Length, $"Down stayed on row {row} at {Offset(editor)}");
        for (int row = editor.Layout.CursorCell.Y; editor.Move(PadDirection.Up); row = editor.Layout.CursorCell.Y)
            Assert.True(editor.Layout.CursorCell.Y < row || Offset(editor) == 0, $"Up stayed on row {row} at {Offset(editor)}");
    }

    private static int Offset(PadEditor editor) => ((TextCursor)editor.Cursor).Offset;
}
