using Dbx.Core.Execution;
using Dbx.Tui;
using Shared.Tui.Grid;

namespace Dbx.Tests;

/// <summary>
/// The grid's layout as exact strings: the gutter, the header, the alignment, NULL, the cut values, the wide characters, the widths, the
/// scrolling and the moves. The expected lines are worked out by hand from the rules, not taken from the code.
/// </summary>
public sealed class GridLayoutTests
{
    private const int Wide = 80;

    private static ResultColumn Column(string name, Type type) => new(name, "text", type);

    private static GridLayout Sample()
    {
        ResultColumn[] columns = [Column("id", typeof(int)), Column("name", typeof(string)), Column("note", typeof(string))];
        object?[][] rows = [[1, "x_y", null], [22, "héllo", "a"]];
        return ResultGridData.Layout(columns, rows);
    }

    [Fact]
    public void Widths_are_the_widest_value_or_the_name_with_the_minimum_of_three()
    {
        GridLayout layout = Sample();

        Assert.Equal([3, 5, 4], layout.Widths);
        Assert.Equal(2, layout.RowCount);
        Assert.Equal(3, layout.ColumnCount);
    }

    [Fact]
    public void The_header_and_the_rows_are_drawn_with_a_gutter_and_separators_and_numbers_right_aligned()
    {
        GridLayout layout = Sample();

        Assert.Equal("   id │ name  │ note", layout.Line(null, 0, Wide));
        Assert.Equal("1   1 │ x_y   │ NULL", layout.Line(0, 0, Wide));
        Assert.Equal("2  22 │ héllo │ a   ", layout.Line(1, 0, Wide));
    }

    [Fact]
    public void The_gutter_is_as_wide_as_the_digits_of_the_row_count()
    {
        var rows = new List<object?[]>();
        for (int i = 0; i < 12; i++)
        {
            rows.Add([i]);
        }

        var layout = ResultGridData.Layout([Column("n", typeof(int))], rows);

        // The values 0 to 11 are three columns wide, right-aligned; row 8 is shown as the ninth row.
        Assert.Equal(2, layout.GutterWidth);
        Assert.Equal(" 9   8", layout.Line(8, 0, Wide));
        Assert.Equal("10   9", layout.Line(9, 0, Wide));
    }

    [Fact]
    public void A_column_is_capped_at_forty_and_its_long_value_is_cut_with_an_ellipsis()
    {
        string value = new('a', 50);
        var layout = ResultGridData.Layout([Column("t", typeof(string))], [[value]]);

        Assert.Equal(40, layout.Widths[0]);
        Assert.Equal(new string('a', 39) + "…", layout.Cell(0, 0));
    }

    [Fact]
    public void A_narrow_column_is_at_least_three_wide()
    {
        var layout = ResultGridData.Layout([Column("x", typeof(string))], [["a"]]);

        Assert.Equal(3, layout.Widths[0]);
        Assert.Equal("a  ", layout.Cell(0, 0));
    }

    [Fact]
    public void Wide_characters_count_two_columns_and_a_cut_never_splits_one()
    {
        // A wide character is two columns: 25 of them are 50 columns, so the column is 40 and a value is cut after 19 of them and an ellipsis.
        var layout = ResultGridData.Layout([Column("n", typeof(string))], [["漢字"], [new string('漢', 25)]]);

        Assert.Equal(40, layout.Widths[0]);
        Assert.Equal("漢字" + new string(' ', 36), layout.Cell(0, 0));
        Assert.Equal(new string('漢', 19) + "… ", layout.Cell(1, 0));
    }

    [Fact]
    public void NULL_is_drawn_as_NULL_and_is_known_as_null()
    {
        GridLayout layout = Sample();

        Assert.True(layout.IsDim(0, 2));
        Assert.False(layout.IsDim(1, 2));
        Assert.Equal("NULL", layout.CellText(0, 2));
    }

    [Theory]
    [InlineData(typeof(int), true)]
    [InlineData(typeof(long), true)]
    [InlineData(typeof(decimal), true)]
    [InlineData(typeof(double), true)]
    [InlineData(typeof(int?), true)]
    [InlineData(typeof(string), false)]
    [InlineData(typeof(DateTime), false)]
    [InlineData(typeof(bool), false)]
    public void Numeric_columns_are_right_aligned(Type type, bool numeric)
    {
        Assert.Equal(numeric, ResultGridData.IsNumeric(type));
    }

    [Fact]
    public void A_line_is_cut_at_the_width_and_the_separator_is_cut_too()
    {
        GridLayout layout = Sample();

        // A separator that does not fit is cut to an ellipsis, as a value is.
        Assert.Equal("1   1 │ ", layout.Line(0, 0, 8));
        Assert.Equal("1   1…", layout.Line(0, 0, 6));
        Assert.Equal("1 ", layout.Line(0, 0, 2));
    }

    [Fact]
    public void A_line_scrolled_to_a_column_starts_with_that_column()
    {
        GridLayout layout = Sample();

        Assert.Equal("1 NULL", layout.Line(0, 2, Wide));
    }

    [Fact]
    public void The_column_at_a_position_is_found_and_the_gutter_and_separators_are_not_columns()
    {
        GridLayout layout = Sample();

        Assert.Equal(0, layout.ColumnAt(2, 0, Wide));
        Assert.Equal(0, layout.ColumnAt(4, 0, Wide));
        Assert.Null(layout.ColumnAt(1, 0, Wide));
        Assert.Null(layout.ColumnAt(6, 0, Wide));
        Assert.Equal(1, layout.ColumnAt(9, 0, Wide));
        Assert.Equal(2, layout.ColumnAt(17, 0, Wide));
        Assert.Null(layout.ColumnAt(60, 0, Wide));
    }

    [Fact]
    public void Scrolling_to_the_cursor_moves_whole_columns_until_the_cursor_column_fits()
    {
        GridLayout layout = Sample();
        var position = new GridPosition { Column = 2 };

        layout.ScrollToCursor(position, width: 12, height: 5);

        Assert.Equal(2, position.FirstColumn);
    }

    [Fact]
    public void Scrolling_to_a_row_below_the_view_shows_it_as_the_last_row_and_keeps_within_the_rows()
    {
        var layout = ResultGridData.Layout([Column("n", typeof(int))], Enumerable.Range(0, 6).Select(i => new object?[] { i }).ToList());
        var position = new GridPosition { Row = 5 };

        layout.ScrollToCursor(position, Wide, height: 3);

        Assert.Equal(4, position.FirstRow);
    }

    [Fact]
    public void Moves_stay_on_the_grid_and_the_page_is_the_given_rows()
    {
        GridLayout layout = Sample();
        var position = new GridPosition();

        layout.Move(position, GridMove.Up, pageRows: 1);
        Assert.Equal(0, position.Row);

        layout.Move(position, GridMove.Right, pageRows: 1);
        layout.Move(position, GridMove.Right, pageRows: 1);
        layout.Move(position, GridMove.Right, pageRows: 1);
        Assert.Equal(2, position.Column);

        layout.Move(position, GridMove.PageDown, pageRows: 10);
        Assert.Equal(1, position.Row);

        layout.Move(position, GridMove.FirstColumn, pageRows: 1);
        Assert.Equal(0, position.Column);

        layout.Move(position, GridMove.LastRow, pageRows: 1);
        Assert.Equal(1, position.Row);

        layout.Move(position, GridMove.FirstRow, pageRows: 1);
        Assert.Equal(0, position.Row);
    }

    [Fact]
    public void A_grid_without_rows_has_its_header_and_a_cursor_on_nothing()
    {
        var layout = ResultGridData.Layout([Column("n", typeof(int))], []);
        var position = new GridPosition { Row = 4, Column = 3 };

        layout.Move(position, GridMove.Down, pageRows: 1);

        Assert.Equal(0, position.Row);
        Assert.Equal(0, position.Column);
        Assert.Equal("    n", layout.Line(null, 0, Wide));
    }

    [Fact]
    public void Frozen_columns_come_first_then_a_heavier_separator_then_the_scrolling_part()
    {
        GridLayout layout = Sample();

        // Column 0 is frozen and the scrolling part starts at column 1, right after the frozen separator.
        Assert.Equal("   id ┃ name  │ note", layout.Line(null, 1, Wide, frozenColumns: 1));
        Assert.Equal("1   1 ┃ x_y   │ NULL", layout.Line(0, 1, Wide, frozenColumns: 1));
        Assert.Equal("2  22 ┃ héllo │ a   ", layout.Line(1, 1, Wide, frozenColumns: 1));
    }

    [Fact]
    public void Scrolled_past_the_frozen_columns_the_first_scrolled_column_follows_the_frozen_separator()
    {
        GridLayout layout = Sample();

        // Column 1 is scrolled out of view, so the frozen column is followed by the note column alone.
        Assert.Equal("   id ┃ note", layout.Line(null, 2, Wide, frozenColumns: 1));
        Assert.Equal("1   1 ┃ NULL", layout.Line(0, 2, Wide, frozenColumns: 1));
        Assert.Equal("2  22 ┃ a   ", layout.Line(1, 2, Wide, frozenColumns: 1));
    }

    [Fact]
    public void When_every_column_is_frozen_there_is_no_frozen_separator_at_the_end()
    {
        GridLayout layout = Sample();

        Assert.Equal("   id │ name  │ note", layout.Line(null, 3, Wide, frozenColumns: 3));
    }

    [Fact]
    public void A_click_on_a_separator_gives_the_number_of_columns_it_freezes_and_elsewhere_none()
    {
        GridLayout layout = Sample();

        // The frozen separator, on column 0, is at 5 to 7, and the separator before the note column is at 13 to 15.
        Assert.Equal(1, layout.BoundaryAt(5, 1, Wide, frozenColumns: 1));
        Assert.Equal(1, layout.BoundaryAt(7, 1, Wide, frozenColumns: 1));
        Assert.Equal(2, layout.BoundaryAt(14, 1, Wide, frozenColumns: 1));
        // The gutter, a cell of the frozen column and a cell of the name column are not separators.
        Assert.Null(layout.BoundaryAt(0, 1, Wide, frozenColumns: 1));
        Assert.Null(layout.BoundaryAt(3, 1, Wide, frozenColumns: 1));
        Assert.Null(layout.BoundaryAt(8, 1, Wide, frozenColumns: 1));
    }

    [Fact]
    public void The_frozen_separator_after_two_frozen_columns_freezes_two()
    {
        GridLayout layout = Sample();

        // The header is "   id │ name  ┃ note" with two frozen columns: the separator between them freezes one, the frozen one two.
        Assert.Equal("   id │ name  ┃ note", layout.Line(null, 2, Wide, frozenColumns: 2));
        Assert.Equal(1, layout.BoundaryAt(6, 2, Wide, frozenColumns: 2));
        Assert.Equal(2, layout.BoundaryAt(14, 2, Wide, frozenColumns: 2));
    }

    [Fact]
    public void The_column_at_a_position_counts_the_frozen_columns_too()
    {
        GridLayout layout = Sample();

        // The header is "   id ┃ note": the id is at 2 to 4, the separator at 5 to 7 and the note at 8 to 11.
        Assert.Equal(0, layout.ColumnAt(3, 2, Wide, frozenColumns: 1));
        Assert.Null(layout.ColumnAt(6, 2, Wide, frozenColumns: 1));
        Assert.Equal(2, layout.ColumnAt(8, 2, Wide, frozenColumns: 1));
        Assert.Null(layout.ColumnAt(12, 2, Wide, frozenColumns: 1));
    }

    [Fact]
    public void A_cursor_past_the_frozen_columns_scrolls_only_the_scrolling_part_and_the_frozen_columns_stay()
    {
        GridLayout layout = FourColumns();

        // Each column is 10 wide and takes 13 columns with its separator, so the frozen column and the columns 2 and 3 fit in 40 columns.
        var position = new GridPosition { FrozenColumns = 1, FirstColumn = 1, Column = 3 };
        layout.ScrollToCursor(position, width: 40, height: 5);

        Assert.Equal(2, position.FirstColumn);
        Assert.Equal(1, position.FrozenColumns);
    }

    [Fact]
    public void A_cursor_moving_back_before_the_scrolling_part_scrolls_it_back_to_the_cursor()
    {
        GridLayout layout = FourColumns();
        var position = new GridPosition { FrozenColumns = 1, FirstColumn = 3, Column = 2 };

        layout.ScrollToCursor(position, width: 40, height: 5);

        Assert.Equal(2, position.FirstColumn);
    }

    [Fact]
    public void A_cursor_in_a_frozen_column_does_not_scroll_and_the_scrolling_part_stays_past_the_frozen_columns()
    {
        GridLayout layout = FourColumns();
        var scrolled = new GridPosition { FrozenColumns = 1, FirstColumn = 3, Column = 0 };
        var early = new GridPosition { FrozenColumns = 2, FirstColumn = 0, Column = 1 };

        layout.ScrollToCursor(scrolled, width: 40, height: 5);
        layout.ScrollToCursor(early, width: 40, height: 5);

        Assert.Equal(3, scrolled.FirstColumn);
        Assert.Equal(2, early.FirstColumn);
    }

    [Fact]
    public void Freezing_a_count_starts_the_scrolling_part_after_the_frozen_columns_and_the_cursor_stays()
    {
        GridLayout layout = Sample();
        var position = new GridPosition { Row = 1, Column = 2, FirstColumn = 1 };

        layout.ToggleFreeze(position, 2);

        Assert.Equal(2, position.FrozenColumns);
        Assert.Equal(2, position.FirstColumn);
        Assert.Equal((1, 2), (position.Row, position.Column));
    }

    [Fact]
    public void Freezing_fewer_columns_than_are_frozen_refreezes_and_the_same_count_unfreezes()
    {
        GridLayout layout = Sample();
        var position = new GridPosition { FrozenColumns = 2, FirstColumn = 2 };

        layout.ToggleFreeze(position, 1);
        Assert.Equal(1, position.FrozenColumns);
        Assert.Equal(1, position.FirstColumn);

        layout.ToggleFreeze(position, 1);
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(0, position.FirstColumn);
    }

    [Fact]
    public void Freezing_no_columns_unfreezes_and_the_count_is_kept_within_the_columns()
    {
        GridLayout layout = Sample();
        var position = new GridPosition { FrozenColumns = 2, FirstColumn = 2 };

        layout.ToggleFreeze(position, 0);
        Assert.Equal(0, position.FrozenColumns);
        Assert.Equal(0, position.FirstColumn);

        layout.ToggleFreeze(position, 99);
        Assert.Equal(3, position.FrozenColumns);
        Assert.Equal(3, position.FirstColumn);

        layout.ToggleFreeze(position, -4);
        Assert.Equal(0, position.FrozenColumns);
    }

    // Four columns of ten characters each, with no rows: a line of the grid is 2 + 13 per column.
    private static GridLayout FourColumns() =>
        ResultGridData.Layout(Enumerable.Range(0, 4).Select(i => Column(new string((char)('a' + i), 10), typeof(string))).ToArray(), []);
}
