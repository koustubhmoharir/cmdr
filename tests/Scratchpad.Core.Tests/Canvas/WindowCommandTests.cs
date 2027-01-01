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
        Assert.Equal("abc", editor.CopySource());

        editor.GoTo(editor.Pad.Blocks[1].Id);
        editor.Enter();
        Assert.True(editor.SelectAll());
        var items = Assert.IsType<ItemCursor>(editor.Cursor);
        Assert.Equal((0, 1), (items.Anchor, items.Item));

        editor.GoTo(editor.Pad.Blocks[2].Id);
        editor.Enter();
        editor.Move(PadDirection.Down);
        string? one = editor.CopySource();
        Assert.True(editor.SelectAll());
        Assert.True(editor.Cursor is GridCursor { All: true, Row: 1, Column: 0 });
        Assert.Contains('\n', editor.CopySource()!);

        // Extending starts at the current cell again, which had stayed.
        Assert.True(editor.Move(PadDirection.Up, extend: true));
        Assert.True(editor.Cursor is GridCursor { All: false, Row: 1, Column: 0, EndRow: 0, EndColumn: 0 });
        editor.SelectAll();
        editor.Home();
        Assert.Equal(one, editor.CopySource());
        editor.SelectAll();
        editor.Delete();
        Assert.All(((GridBlock)editor.Pad.Blocks[2]).Rows, row => Assert.All(row, cell => Assert.Empty(cell)));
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
