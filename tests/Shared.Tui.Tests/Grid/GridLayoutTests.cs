using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The layout of a grid over plain data: the widths from the header and the first rows, the alignment, the dim cells and the frozen separator,
/// as exact strings. The expected lines are worked out by hand from the rules, not taken from the code.
/// </summary>
public sealed class GridLayoutTests
{
    private const int Wide = 80;

    private static GridLayout Layout(string[] headers, string[][] rows, (int Row, int Column)[]? dim = null, int[]? right = null) =>
        new(new FakeGridData(headers, rows, dim ?? [], right ?? []));

    [Fact]
    public void Widths_come_from_the_header_and_the_first_200_rows_only_and_are_clamped_to_3_to_40()
    {
        // Row 0 holds a value of 45 columns, clamped to 40; row 200, the 201st, holds a value of 10 columns that does not count.
        string[][] rows = Enumerable.Range(0, 201)
            .Select(i => i == 0 ? new[] { "1", new string('w', 45) } : i == 200 ? new[] { "1234567890", "b" } : new[] { "1", "b" })
            .ToArray();

        GridLayout layout = Layout(["id", "name"], rows);

        Assert.Equal([3, 40], layout.Widths);
    }

    [Fact]
    public void Sampled_rows_decide_the_widths_so_a_wide_value_in_a_later_row_widens_its_column_and_null_samples_the_first_200()
    {
        // Row 500 holds a 30-column value. Among the first 200 rows the name column is only its header's width (4); a sample that includes row 500
        // widens it to 30. The id column is at its minimum of 3 either way.
        string[][] rows = Enumerable.Range(0, 501)
            .Select(i => i == 500 ? new[] { "1", new string('w', 30) } : new[] { "1", "b" })
            .ToArray();
        var data = new FakeGridData(["id", "name"], rows, [], []);

        Assert.Equal([3, 4], new GridLayout(data).Widths);
        Assert.Equal([3, 4], new GridLayout(data, [0, 1, 2]).Widths);
        Assert.Equal([3, 30], new GridLayout(data, [0, 500]).Widths);
    }

    /// <summary>Checks clamping and cell sampling when measured and fixed widths are used together.</summary>
    [Fact]
    public void Fixed_widths_are_clamped_and_only_columns_without_a_fixed_width_are_sampled()
    {
        // The fixed-width columns have no cells in the fake row, so measuring them would throw.
        var data = new FakeGridData(["id", "long header", "short", "wide"], [["123456"]], [], []);

        var layout = new GridLayout(data, [0], fixedWidth: column => column switch
        {
            1 => 5,
            2 => 1,
            3 => 50,
            _ => null,
        });

        Assert.Equal([6, 5, 3, 40], layout.Widths);
    }

    /// <summary>Checks that realigning reads the current alignment while keeping the original widths.</summary>
    [Fact]
    public void Realigned_keeps_the_data_and_widths_and_reads_alignment_again()
    {
        string[][] rows = [["7", "text"]];
        int[] right = [1];
        var data = new FakeGridData(["count", "value"], rows, [], right);
        var layout = new GridLayout(data, fixedWidth: column => column == 1 ? 9 : null);
        rows[0][0] = "123456";
        right[0] = 0;

        GridLayout realigned = layout.Realigned();

        Assert.NotSame(layout, realigned);
        Assert.Same(data, realigned.Data);
        Assert.Equal([5, 9], realigned.Widths);
        Assert.Equal([true, false], realigned.RightAligned);
        Assert.Equal([false, true], layout.RightAligned);
    }

    [Fact]
    public void A_sampled_row_that_is_not_a_row_of_the_data_is_refused()
    {
        var data = new FakeGridData(["id"], [["1"], ["2"]], [], []);

        Assert.Throws<ArgumentOutOfRangeException>(() => new GridLayout(data, [2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GridLayout(data, [-1]));
    }

    [Fact]
    public void A_right_aligned_column_pads_on_the_left_and_a_left_aligned_one_on_the_right()
    {
        // The gutter is one column: two rows. The first column is numeric, three wide; the second is text, four wide.
        GridLayout layout = Layout(["n", "name"], [["7", "x"], ["42", "yy"]], right: [0]);

        Assert.Equal("    n │ name", layout.Line(null, 0, Wide));
        Assert.Equal("1   7 │ x   ", layout.Line(0, 0, Wide));
        Assert.Equal("2  42 │ yy  ", layout.Line(1, 0, Wide));
    }

    [Fact]
    public void IsDim_reflects_the_cells_the_data_draws_dim()
    {
        GridLayout layout = Layout(["a", "b"], [["x", "y"], ["z", "w"]], dim: [(0, 1)]);

        Assert.True(layout.IsDim(0, 1));
        Assert.False(layout.IsDim(1, 1));
        Assert.False(layout.IsDim(0, 0));
    }

    [Fact]
    public void A_frozen_column_is_followed_by_the_heavy_separator_at_its_boundary()
    {
        // The header with the first column frozen and the scrolling part starting at the second column.
        GridLayout layout = Layout(["a", "b", "c"], [["1", "2", "3"]]);

        IReadOnlyList<GridSegment> segments = layout.Segments(null, 1, Wide, 1);
        GridSegment boundary = segments.Single(segment => segment.Boundary == 1);

        Assert.Equal(" ┃ ", boundary.Text);
        Assert.Equal("  a   ┃ b   │ c  ", layout.Line(null, 1, Wide, 1));
    }
}
