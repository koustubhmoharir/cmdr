using Scratchpad.Core.Canvas;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>The commands that the editor window needs beyond the keys of the design.</summary>
public sealed class WindowCommandTests
{
    [Fact]
    public void Caption_and_fit_work_from_inside_a_block_and_leave_the_cursor_there()
    {
        PadEditor editor = Pads.Open(Pads.Text("ab", w: 20), Pads.List(0, 10, (0, "one"), (0, "two")));
        editor.GoTo(editor.Pad.Blocks[0].Id);
        editor.Enter();
        PadCursor inside = editor.Cursor;
        Assert.True(editor.SetCaption("Head"));
        Assert.True(editor.FitToContent());
        Assert.Equal(("Head", (int?)null), (editor.Pad.Blocks[0].Caption, editor.Pad.Blocks[0].Width));
        Assert.IsType<TextCursor>(editor.Cursor);
        Assert.Equal(((TextCursor)inside).Offset, ((TextCursor)editor.Cursor).Offset);
    }

    [Fact]
    public void Select_all_takes_the_whole_text_or_all_items_or_all_cells()
    {
        PadEditor editor = Pads.Open(
            Pads.Text("abc"), Pads.List(0, 10, (0, "one"), (0, "two")), Pads.Grid(0, 20, [null, null], false, ["a", "b"], ["c", "d"]));
        Assert.False(editor.SelectAll());

        editor.GoTo(editor.Pad.Blocks[0].Id);
        editor.Enter();
        Assert.True(editor.SelectAll());
        Assert.Equal("abc", editor.Copy());

        editor.GoTo(editor.Pad.Blocks[1].Id);
        editor.Enter();
        Assert.True(editor.SelectAll());
        var items = Assert.IsType<ItemCursor>(editor.Cursor);
        Assert.Equal((0, 1), (items.Anchor, items.Item));

        editor.GoTo(editor.Pad.Blocks[2].Id);
        editor.Enter();
        Assert.True(editor.SelectAll());
        var cells = Assert.IsType<GridCursor>(editor.Cursor);
        Assert.Equal((0, 0, 1, 1), (cells.AnchorRow, cells.AnchorColumn, cells.Row, cells.Column));
    }

    [Fact]
    public void A_cursor_that_was_kept_is_gone_back_to_only_where_it_still_fits()
    {
        PadEditor editor = Pads.Open(Pads.Text("abc"));
        editor.GoTo(editor.Pad.Blocks[0].Id);
        PadCursor kept = editor.Cursor;
        PadPoint cell = editor.Layout.CursorCell;
        editor.ToEnd();
        editor.Move(PadDirection.Down);
        Assert.True(editor.MoveTo(kept, cell));
        Assert.Equal(kept, editor.Cursor);
        editor.Delete();
        editor.MoveTo(kept, cell);
        Assert.IsType<CanvasCursor>(editor.Cursor);
    }
}
