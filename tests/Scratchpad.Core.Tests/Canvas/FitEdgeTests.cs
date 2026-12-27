using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Shift+Enter on a right or bottom edge fits the block to its content, within the most a fit gives.</summary>
public class FitEdgeTests
{
    private static EdgeCursor Edge(PadEditor editor, int block, int x, int y) => new(editor.Pad.Blocks[block].Id, new PadPoint(x, y));

    /// <summary>Puts the cursor on the edge of the first block at the given side and offset along it.</summary>
    private static void OnEdge(PadEditor editor, PadEdges side, int along = 1)
    {
        PadRect rect = editor.Layout.Blocks[0].Rect;
        PadPoint cell = side switch
        {
            PadEdges.Right => new PadPoint(rect.Right, rect.Y + along),
            PadEdges.Bottom => new PadPoint(rect.X + along, rect.Bottom),
            PadEdges.Left => new PadPoint(rect.X, rect.Y + along),
            _ => new PadPoint(rect.X + along, rect.Y),
        };
        Assert.True(editor.PlaceAt(cell));
        Assert.IsType<EdgeCursor>(editor.Cursor);
    }

    [Fact]
    public void A_right_edge_shrinks_a_block_to_its_content_and_it_follows_the_content_again()
    {
        PadEditor editor = Open(Text("abcd", 0, 0, w: 30));
        OnEdge(editor, PadEdges.Right);

        Assert.True(editor.FitEdge());
        Assert.Equal("[x=0,y=0]\n****\nabcd\n****", Source(editor));
        Assert.Equal(new PadRect(0, 0, 6, 3), editor.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(editor, 0, 5, 1), editor.Cursor);
    }

    [Fact]
    public void A_right_edge_grows_a_block_to_its_content()
    {
        PadEditor editor = Open(Text("abcdefgh", 0, 0, w: 4));
        OnEdge(editor, PadEdges.Right);

        Assert.True(editor.FitEdge());
        Assert.Equal("[x=0,y=0]\n****\nabcdefgh\n****", Source(editor));
        Assert.Equal(Edge(editor, 0, 9, 1), editor.Cursor);
    }

    [Fact]
    public void Growing_stops_at_120_columns_and_the_text_wraps_within_them()
    {
        string content = string.Join(' ', Enumerable.Repeat("abcdefghij", 20));
        PadEditor editor = Open(Text(content, 0, 0, w: 40));
        OnEdge(editor, PadEdges.Right);

        Assert.True(editor.FitEdge());
        Assert.StartsWith("[x=0,y=0,w=120]\n", Source(editor), StringComparison.Ordinal);
        Assert.Equal(new PadRect(0, 0, 120, 4), editor.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(editor, 0, 119, 1), editor.Cursor);
    }

    [Fact]
    public void A_block_without_a_width_whose_content_is_wider_than_120_gets_120()
    {
        string content = string.Join(' ', Enumerable.Repeat("abcdefghij", 20));
        PadEditor editor = Open(Text(content));
        Assert.True(editor.Layout.Blocks[0].Rect.Width > PadLimits.MaxFitWidth);
        OnEdge(editor, PadEdges.Right);

        Assert.True(editor.FitEdge());
        Assert.StartsWith("[x=0,y=0,w=120]\n", Source(editor), StringComparison.Ordinal);
        Assert.Equal(120, editor.Layout.Blocks[0].Rect.Width);
    }

    [Fact]
    public void A_bottom_edge_fits_the_height_at_the_width_the_block_has()
    {
        // At 10 columns the 20 letters wrap onto 3 rows, so the content is 5 rows high with the border.
        PadEditor editor = Open(Text("aaaaaaaaaaaaaaaaaaaa", 0, 0, w: 10, h: 9));
        OnEdge(editor, PadEdges.Bottom, along: 2);

        Assert.True(editor.FitEdge());
        Assert.Equal("[x=0,y=0,w=10]\n****\naaaaaaaaaaaaaaaaaaaa\n****", Source(editor));
        Assert.Equal(new PadRect(0, 0, 10, 5), editor.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(editor, 0, 2, 4), editor.Cursor);
    }

    [Fact]
    public void A_bottom_edge_stops_at_40_rows()
    {
        PadEditor editor = Open(Text(string.Join('\n', Enumerable.Repeat("x", 50)), 0, 0, h: 3));
        OnEdge(editor, PadEdges.Bottom);

        Assert.True(editor.FitEdge());
        Assert.Contains("h=40]", Source(editor), StringComparison.Ordinal);
        Assert.Equal(40, editor.Layout.Blocks[0].Rect.Height);
        Assert.IsType<EdgeCursor>(editor.Cursor);
    }

    [Fact]
    public void The_bottom_right_corner_fits_the_width_and_then_the_height_for_that_width()
    {
        // At 6 columns the 20 letters would be 5 rows high. Fitted to 22 columns they are one row.
        PadEditor editor = Open(Text("abcdefghijklmnopqrst", 0, 0, w: 6, h: 9));
        PadRect rect = editor.Layout.Blocks[0].Rect;
        Assert.True(editor.PlaceAt(new PadPoint(rect.Right, rect.Bottom)));
        Assert.True(editor.CanFitEdge);

        Assert.True(editor.FitEdge());
        Assert.Equal("[x=0,y=0]\n****\nabcdefghijklmnopqrst\n****", Source(editor));
        Assert.Equal(new PadRect(0, 0, 22, 3), editor.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(editor, 0, 21, 2), editor.Cursor);
    }

    [Fact]
    public void The_top_right_corner_fits_only_the_width_and_the_bottom_left_corner_only_the_height()
    {
        PadEditor top = Open(Text("abcdefghijklmnopqrst", 0, 0, w: 6, h: 9));
        PadRect rect = top.Layout.Blocks[0].Rect;
        Assert.True(top.PlaceAt(new PadPoint(rect.Right, rect.Y)));
        Assert.True(top.FitEdge());
        Assert.Equal("[x=0,y=0,h=9]\n****\nabcdefghijklmnopqrst\n****", Source(top));
        Assert.Equal(new PadRect(0, 0, 22, 9), top.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(top, 0, 21, 0), top.Cursor);

        PadEditor bottom = Open(Text("abcdefghijklmnopqrst", 0, 0, w: 6, h: 9));
        rect = bottom.Layout.Blocks[0].Rect;
        Assert.True(bottom.PlaceAt(new PadPoint(rect.X, rect.Bottom)));
        Assert.True(bottom.FitEdge());
        Assert.Equal("[x=0,y=0,w=6]\n****\nabcdefghijklmnopqrst\n****", Source(bottom));
        Assert.Equal(new PadRect(0, 0, 6, 7), bottom.Layout.Blocks[0].Rect);
        Assert.Equal(Edge(bottom, 0, 0, 6), bottom.Cursor);
    }

    [Fact]
    public void A_left_or_top_edge_does_nothing()
    {
        PadEditor editor = Open(Text("abcd", 0, 0, w: 30, h: 9));
        OnEdge(editor, PadEdges.Left, along: 4);
        Assert.False(editor.FitEdge());
        OnEdge(editor, PadEdges.Top, along: 5);
        Assert.False(editor.FitEdge());

        Assert.Equal("[x=0,y=0,w=30,h=9]\n****\nabcd\n****", Source(editor));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void A_grid_and_a_list_fit_to_their_content()
    {
        PadEditor grid = Open(Pads.Grid(0, 0, [null, null], false, ["a", "b"], ["c", "d"]) with { Width = 40, Height = 30 });
        PadRect rect = grid.Layout.Blocks[0].Rect;
        Assert.True(grid.PlaceAt(new PadPoint(rect.Right, rect.Bottom)));
        Assert.True(grid.FitEdge());
        Assert.Null(grid.Pad.Blocks[0].Width);
        Assert.Null(grid.Pad.Blocks[0].Height);
        Assert.True(grid.Layout.Blocks[0].Rect.Width < 40);

        PadEditor list = Open(List(0, 0, (0, "one"), (0, "two")) with { Width = 30 });
        OnEdge(list, PadEdges.Right);
        Assert.True(list.FitEdge());
        Assert.Null(list.Pad.Blocks[0].Width);
        Assert.True(list.Layout.Blocks[0].Rect.Width < 30);
        Assert.IsType<EdgeCursor>(list.Cursor);
    }

    [Fact]
    public void Fitting_both_sides_is_one_step_of_undo()
    {
        PadEditor editor = Open(Text("abcdefghijklmnopqrst", 0, 0, w: 6, h: 9));
        PadRect rect = editor.Layout.Blocks[0].Rect;
        Assert.True(editor.PlaceAt(new PadPoint(rect.Right, rect.Bottom)));
        Assert.True(editor.FitEdge());
        Assert.Equal(new PadRect(0, 0, 22, 3), editor.Layout.Blocks[0].Rect);

        Assert.True(editor.Undo());
        Assert.Equal("[x=0,y=0,w=6,h=9]\n****\nabcdefghijklmnopqrst\n****", Source(editor));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Where_nothing_changes_it_is_false_and_leaves_no_undo_step()
    {
        // Without a width the block already follows its content, so a right edge has nothing to fit.
        PadEditor editor = Open(Text("abcd"));
        OnEdge(editor, PadEdges.Right);
        Assert.False(editor.FitEdge());
        Assert.False(editor.CanUndo);

        // A width that is the content's is removed, which is a change.
        PadEditor given = Open(Text("abcd", 0, 0, w: 6));
        OnEdge(given, PadEdges.Right);
        Assert.True(given.FitEdge());
        Assert.Equal("[x=0,y=0]\n****\nabcd\n****", Source(given));
    }

    [Fact]
    public void Only_a_right_or_bottom_edge_can_be_fitted()
    {
        PadEditor editor = Open(Text("abcd", 0, 0, w: 30, h: 9));
        PadRect rect = editor.Layout.Blocks[0].Rect;
        Assert.True(editor.PlaceAt(new PadPoint(rect.Right, 1)));
        Assert.True(editor.CanFitEdge);
        Assert.True(editor.PlaceAt(new PadPoint(rect.Right, rect.Bottom)));
        Assert.True(editor.CanFitEdge);
        Assert.True(editor.PlaceAt(new PadPoint(rect.X, 1)));
        Assert.False(editor.CanFitEdge);
        Assert.True(editor.PlaceAt(new PadPoint(rect.X + 5, rect.Y)));
        Assert.False(editor.CanFitEdge);
        Assert.True(editor.PlaceAt(new PadPoint(rect.X + 5, 1)));
        Assert.False(editor.CanFitEdge);
        Assert.False(editor.FitEdge());
        Assert.True(editor.PlaceAt(new PadPoint(rect.X + 1, 1)));
        Assert.False(editor.CanFitEdge);
        Assert.False(editor.FitEdge());
        Assert.True(editor.PlaceAt(new PadPoint(50, 50)));
        Assert.False(editor.CanFitEdge);
    }
}
