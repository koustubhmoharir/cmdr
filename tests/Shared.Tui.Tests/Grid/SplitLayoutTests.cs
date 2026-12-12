using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

public sealed class SplitLayoutTests
{
    private sealed class Data(int files = 2, int formulas = 2) : IGridData
    {
        public List<int> Reads { get; } = [];
        public int ColumnCount => files + formulas;
        public int RowCount => 10;
        public bool HasGutterMarks => false;
        public int? AreaBoundary => files;
        public string Header(int column) => $"C{column}";
        public string CellText(int row, int column) { Reads.Add(column); return $"{row}:{column}"; }
        public string FullText(int row, int column) => CellText(row, column);
        public GridCellStyle Style(int row, int column) => GridCellStyle.Normal;
        public string? GutterMark(int row) => null;
        public bool IsRightAligned(int column) => false;
    }

    private static GridLayout Layout() => new(new Data(), fixedWidth: _ => 3);

    [Fact]
    public void Unpinned_divider_is_at_area_boundary_and_can_be_pinned()
    {
        var layout = Layout();
        var position = new GridPosition();
        GridSegment divider = Assert.Single(layout.Segments(null, position, 40), s => s.Text == GridLayout.AreaSeparator);
        Assert.Equal(2, divider.Boundary);
        Assert.Equal(2, layout.BoundaryAt(divider.X + 1, position, 40));
        layout.ToggleSeparator(position, 40);
        Assert.Equal(divider.X, position.PinnedSeparatorX);
        Assert.Contains(layout.Segments(null, position, 40), s => s.X == divider.X && s.Text == GridLayout.PinnedAreaSeparator);
        layout.ToggleSeparator(position, 40);
        Assert.Null(position.PinnedSeparatorX);
    }

    [Fact]
    public void Pinned_areas_scroll_independently_and_hit_testing_matches_segments()
    {
        var layout = Layout();
        var position = new GridPosition { PinnedSeparatorX = 8, Column = 3 };
        layout.ScrollToCursor(position, 14, 4);
        Assert.Equal(0, position.FirstColumn);
        Assert.Equal(3, position.FirstRightColumn);
        Assert.Equal(3, layout.ColumnAt(11, position, 14));
        Assert.Equal(2, layout.BoundaryAt(9, position, 14));
        position.Column = 1;
        layout.ScrollToCursor(position, 14, 4);
        Assert.Equal(1, position.FirstColumn);
        Assert.Equal(3, position.FirstRightColumn);
        Assert.Equal(1, layout.ColumnAt(3, position, 14));
    }

    [Fact]
    public void Resize_and_offscreen_divider_are_safe()
    {
        var layout = Layout();
        var position = new GridPosition { FirstColumn = 3, Column = 3 };
        layout.ToggleSeparator(position, 8);
        Assert.NotNull(position.PinnedSeparatorX);
        foreach (int width in Enumerable.Range(0, 12))
        {
            layout.ScrollToCursor(position, width, 3);
            Assert.All(layout.Segments(0, position, width), segment =>
                Assert.InRange(segment.X + segment.Text.Length, 0, width));
        }
    }
    [Fact]
    public void Pinned_row_reads_only_visible_cells()
    {
        var data = new Data();
        var layout = new GridLayout(data, fixedWidth: _ => 3);
        var position = new GridPosition { PinnedSeparatorX = 6, FirstColumn = 1, FirstRightColumn = 3 };
        layout.Segments(0, position, 12);
        Assert.Equal(new[] { 1, 3 }, data.Reads);
    }

    [Fact]
    public void Resizing_clamps_divider_to_keep_both_areas_visible()
    {
        var layout = Layout();
        var position = new GridPosition { PinnedSeparatorX = 100, Column = 0 };
        layout.ScrollToCursor(position, 12, 4);
        Assert.Contains(layout.Segments(null, position, 12), s => s.Column == 0);
        Assert.Contains(layout.Segments(null, position, 12), s => s.Column == 2);
        position.PinnedSeparatorX = 0;
        layout.ScrollToCursor(position, 12, 4);
        var segments = layout.Segments(null, position, 12);
        Assert.Contains(segments, s => s.Column == 0);
        Assert.Contains(segments, s => s.Column == 2);
        foreach (GridSegment segment in segments.Where(s => s.Column >= 0))
            Assert.Equal(segment.Column, layout.ColumnAt(segment.X, position, 12));
    }

    [Fact]
    public void Unpin_keeps_the_current_right_column_in_view()
    {
        var layout = Layout();
        var position = new GridPosition { PinnedSeparatorX = 8, Column = 3, FirstRightColumn = 3 };
        layout.ToggleSeparator(position, 14);
        layout.ScrollToCursor(position, 14, 4);
        Assert.Equal(2, position.FirstColumn);
        Assert.Equal(3, layout.ColumnAt(9, position, 14));
    }

    [Fact]
    public void SeparatorMovementPinsAndMovesByDisplayCells()
    {
        var layout = Layout();
        var position = new GridPosition();
        int initial = Assert.Single(layout.Segments(null, position, 40), s => s.Text == GridLayout.AreaSeparator).X;
        layout.StepSeparator(position, 40, 1);
        Assert.Equal(initial + layout.Widths[1] + 3, position.PinnedSeparatorX);
        layout.StepSeparator(position, 40, -1);
        Assert.Equal(initial, position.PinnedSeparatorX);
        layout.MoveSeparator(position, 40, 2);
        Assert.Equal(initial + 2, position.PinnedSeparatorX);
    }

    [Fact]
    public void ResizeClampsTheRenderedDividerWithoutLosingItsPreference()
    {
        var layout = Layout();
        var position = new GridPosition { PinnedSeparatorX = 20 };
        var narrow = layout.Segments(null, position, 14);
        GridSegment clamped = Assert.Single(narrow, s => s.Text == GridLayout.PinnedAreaSeparator);
        Assert.True(clamped.X >= layout.GutterWidth + 1 + 3);
        Assert.True(clamped.X + 3 + 3 <= 14);
        Assert.Equal(20, position.PinnedSeparatorX);
        Assert.Equal(20, Assert.Single(layout.Segments(null, position, 30), s => s.Text == GridLayout.PinnedAreaSeparator).X);
        Assert.DoesNotContain(layout.Segments(null, position, 8), s => s.Text == GridLayout.PinnedAreaSeparator);
        Assert.Equal(20, position.PinnedSeparatorX);
        Assert.Equal(20, Assert.Single(layout.Segments(null, position, 30), s => s.Text == GridLayout.PinnedAreaSeparator).X);
    }

    [Fact]
    public void FrozenPrefixAndPinnedAreasRemainIndependent()
    {
        var layout = Layout();
        var position = new GridPosition();
        layout.ToggleSeparator(position, 30);
        int divider = Assert.IsType<int>(position.PinnedSeparatorX);
        int rightX = Assert.Single(layout.Segments(null, position, 30), s => s.Column == 2).X;
        Assert.True(layout.TryToggleFreeze(position, 1, 30));
        Assert.Equal(1, position.FrozenColumns);
        Assert.Equal(divider, position.PinnedSeparatorX);
        Assert.Equal(rightX, Assert.Single(layout.Segments(null, position, 30), s => s.Column == 2).X);
        Assert.Contains(layout.Segments(null, position, 30), s => s.Text == GridLayout.FrozenSeparator);
        Assert.True(layout.TryToggleFreeze(position, 1, 30));
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(divider, position.PinnedSeparatorX);
    }

    [Fact]
    public void TooWideFrozenPrefixIsRejectedWithoutChangingPosition()
    {
        var layout = Layout();
        var position = new GridPosition { Column = 1, FirstColumn = 1 };
        Assert.False(layout.TryToggleFreeze(position, 2, 12));
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(1, position.FirstColumn);
        Assert.Equal(1, position.Column);
    }

    [Fact]
    public void UnfreezingKeepsScrolledColumnVisible()
    {
        var layout = Layout();
        var position = new GridPosition { FrozenColumns = 1, FirstColumn = 2, Column = 2 };
        Assert.True(layout.TryToggleFreeze(position, 1, 20));
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(1, position.FirstColumn);
        Assert.Equal(2, layout.ColumnAt(layout.GutterWidth + 1 + 6, position, 20));
    }


    [Fact]
    public void ResizingSuspendsTheSplitThenThePrefixAndRestoresBoth()
    {
        var layout = new GridLayout(new Data(8, 6), fixedWidth: _ => 5);
        var position = new GridPosition { FrozenColumns = 2, FirstColumn = 6, FirstRightColumn = 11, Column = 12, PinnedSeparatorX = 32 };
        IReadOnlyList<GridSegment> At(int width)
        {
            layout.ScrollToCursor(position, width, 5);
            var line = layout.Segments(null, position, width);
            Assert.Contains(line, s => s.Column == position.Column);
            Assert.Equal(32, position.PinnedSeparatorX);
            Assert.Equal(2, position.FrozenColumns);
            return line;
        }
        var initial = At(60);
        Assert.Equal(26, Assert.Single(At(32), s => s.Text == GridLayout.PinnedAreaSeparator).X);
        var joined = At(26);
        Assert.DoesNotContain(joined, s => s.Text == GridLayout.PinnedAreaSeparator);
        Assert.Contains(joined, s => s.Column == 0);
        var tiny = At(18);
        Assert.DoesNotContain(tiny, s => s.Column == 0 || s.Text == GridLayout.PinnedAreaSeparator);
        Assert.Equal(initial, At(60));
    }

    [Fact]
    public void PinningScrolledFileColumnsKeepsPositionsAndUnpinningAnchorsTheFormulaCell()
    {
        var layout = new GridLayout(new Data(30, 12), fixedWidth: _ => 5);
        var position = new GridPosition { FrozenColumns = 1, FirstColumn = 27, Column = 30 };
        (int Column, int X)[] Visible() => layout.Segments(null, position, 60)
            .Where(s => s.Column >= 0).Select(s => (s.Column, s.X)).ToArray();
        var before = Visible();
        layout.ToggleSeparator(position, 60);
        Assert.Equal(before, Visible());
        position.Column = 40;
        layout.ScrollToCursor(position, 60, 6);
        int x = Visible().Single(c => c.Column == 40).X;
        layout.ToggleSeparator(position, 60);
        Assert.Equal(x, Visible().Single(c => c.Column == 40).X);
        Assert.Equal(1, position.FrozenColumns);
    }
}
