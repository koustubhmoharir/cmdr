using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The range selection of a grid by its keys: Shift with a move sets the anchor and extends the range, a move without Shift clears it, Select all
/// covers every cell, and the option off leaves the grid as dbx has it. The rectangles are worked out by hand from the cursor and the anchor.
/// </summary>
public sealed class RangeSelectionKeyTests
{
    // Four rows by three columns: the cell at row r and column c reads "rc".
    private static FakeGridModel Model() => new(new FakeGridData(
        ["a", "b", "c"],
        [["00", "01", "02"], ["10", "11", "12"], ["20", "21", "22"], ["30", "31", "32"]],
        [],
        []));

    [Fact]
    public void With_the_option_off_a_shifted_move_is_not_a_move_and_selects_nothing()
    {
        var grid = new DataGrid();
        FakeGridModel model = Model();
        grid.Show(model);

        Assert.False(grid.HandleKey(Key.CursorDown.WithShift));

        Assert.Equal(0, model.Position.Row);
        Assert.Null(grid.SelectedRange);
    }

    [Fact]
    public void Shift_moves_the_far_corner_and_keeps_the_starting_cell_current()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        FakeGridModel model = Model();
        grid.Show(model);

        grid.HandleKey(Key.CursorRight.WithShift);
        Assert.Equal(new GridRange(0, 0, 0, 1), grid.SelectedRange);
        grid.HandleKey(Key.CursorDown.WithShift);
        Assert.Equal((0, 0), (model.Position.Row, model.Position.Column));
        Assert.Equal(new GridRange(0, 0, 1, 1), grid.SelectedRange);
    }

    [Theory]
    [InlineData(GridMove.Up, 0, 1)]
    [InlineData(GridMove.Down, 2, 1)]
    [InlineData(GridMove.Left, 1, 0)]
    [InlineData(GridMove.Right, 1, 2)]
    public void Plain_arrows_move_from_the_start_after_reversing_a_selection(GridMove move, int row, int column)
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        var model = Model();
        grid.Show(model);
        grid.HandleKey(Key.CursorDown);
        grid.HandleKey(Key.CursorRight);
        grid.HandleKey(Key.CursorRight.WithShift);
        grid.HandleKey(Key.CursorLeft.WithShift);
        grid.HandleKey(Key.CursorLeft.WithShift);
        grid.HandleKey(Key.CursorDown.WithShift);
        grid.HandleKey(Key.CursorDown.WithShift);
        Assert.Equal(new GridRange(1, 0, 3, 1), grid.SelectedRange);
        grid.HandleKey(move switch
        {
            GridMove.Up => Key.CursorUp,
            GridMove.Down => Key.CursorDown,
            GridMove.Left => Key.CursorLeft,
            _ => Key.CursorRight
        });
        Assert.Null(grid.SelectedRange);
        Assert.Equal((row, column), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void Scrolling_follows_the_moving_end_then_returns_to_the_active_cell()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        var model = Model();
        grid.Show(model);
        grid.HandleKey(Key.End.WithCtrl.WithShift);
        grid.HandleKey(Key.End.WithShift);
        model.Layout.ScrollToCursor(model.Position, 6, 3);
        Assert.Equal((2, 2), (model.Position.FirstRow, model.Position.FirstColumn));
        grid.HandleKey(Key.CursorDown);
        model.Layout.ScrollToCursor(model.Position, 6, 3);
        Assert.Equal((1, 0), (model.Position.Row, model.Position.Column));
        Assert.Equal((1, 0), (model.Position.FirstRow, model.Position.FirstColumn));
    }

    [Fact]
    public void The_range_is_the_rectangle_between_the_anchor_and_a_cursor_above_and_left_of_it()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        FakeGridModel model = Model();
        grid.Show(model);
        model.Position.Row = 2;
        model.Position.Column = 2;

        grid.HandleKey(Key.CursorUp.WithShift);
        grid.HandleKey(Key.CursorLeft.WithShift);

        Assert.Equal(new GridRange(1, 1, 2, 2), grid.SelectedRange);
    }

    [Fact]
    public void Shift_with_Ctrl_End_and_Shift_with_End_extend_to_the_last_row_and_the_last_column()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        FakeGridModel model = Model();
        grid.Show(model);

        grid.HandleKey(Key.End.WithCtrl.WithShift);
        Assert.Equal(new GridRange(0, 0, 3, 0), grid.SelectedRange);

        grid.HandleKey(Key.End.WithShift);
        Assert.Equal(new GridRange(0, 0, 3, 2), grid.SelectedRange);
    }

    [Fact]
    public void Select_all_selects_every_cell_and_keeps_the_current_one_from_which_Shift_starts_again()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        FakeGridModel model = Model();
        grid.Show(model);

        grid.HandleKey(Key.CursorDown);
        grid.HandleKey(Key.CursorRight);

        grid.SelectAll();

        Assert.Equal(new GridRange(0, 0, 3, 2), grid.SelectedRange);
        Assert.Equal((1, 1), (model.Position.Row, model.Position.Column));

        grid.HandleKey(Key.CursorDown.WithShift);
        Assert.Equal(new GridRange(1, 1, 2, 1), grid.SelectedRange);

        grid.SelectAll();
        grid.HandleKey(Key.CursorDown);
        Assert.Null(grid.SelectedRange);
        Assert.Equal((2, 1), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void Select_all_does_nothing_with_the_option_off()
    {
        var grid = new DataGrid();
        FakeGridModel model = Model();
        grid.Show(model);

        grid.SelectAll();

        Assert.Null(grid.SelectedRange);
        Assert.Null(model.Position.AnchorRow);
    }

    [Fact]
    public void Scrolling_with_the_cursor_kept_is_refused_when_the_cursor_row_would_leave_the_view()
    {
        // Without a layout the view has no rows of its own: one row is a page, so the cursor's row is the only one shown.
        var grid = new DataGrid { AllowsRangeSelection = true };
        FakeGridModel model = Model();
        grid.Show(model);

        grid.ScrollRows(1, keepCursor: true);
        Assert.Equal(0, model.Position.FirstRow);

        grid.ScrollRows(1);
        Assert.Equal(1, model.Position.FirstRow);
        Assert.Equal(0, model.Position.Row);
    }
}
