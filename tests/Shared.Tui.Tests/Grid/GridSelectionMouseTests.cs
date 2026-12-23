using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The range selection by the mouse and as drawn: a left drag from a press selects the rectangle to the pointer, a drag past the bottom edge scrolls,
/// a click on the gutter selects a row, a click drops the range, and the selected cells are drawn on the selection background with the cursor's cell
/// on the cursor's colours. The columns of the screen are the grid's: the gutter is columns 0 and 1, then the three columns start at 2, 8 and 14.
/// </summary>
[Collection("Terminal GUI")]
public sealed class GridSelectionMouseTests
{
    // The first screen column of each of the three columns (the gutter of one-digit rows is two columns wide).
    private const int ColumnA = 2;
    private const int ColumnB = 8;
    private const int ColumnC = 14;

    // The window's width in columns.
    private const int Width = 40;

    // Four rows by three columns: the cell at row r and column c reads "rc".
    private static FakeGridModel Model() => new(new FakeGridData(
        ["a", "b", "c"],
        [["00", "01", "02"], ["10", "11", "12"], ["20", "21", "22"], ["30", "31", "32"]],
        [],
        []));

    [Fact]
    public void A_click_on_the_gutter_selects_the_whole_row_from_its_first_column_to_its_last()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        Run(grid, 10, app => Raise(app, MouseFlags.LeftButtonClicked, 0, 2));

        Assert.Equal(new GridRange(1, 0, 1, 2), grid.SelectedRange);
        Assert.Equal((1, 0), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void A_click_on_a_cell_drops_the_range_and_places_the_cursor()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);
        grid.HandleKey(Key.CursorDown.WithShift);

        Run(grid, 10, app => Raise(app, MouseFlags.LeftButtonClicked, ColumnB, 2));

        Assert.Null(grid.SelectedRange);
        Assert.Equal((1, 1), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void A_drag_selects_the_rectangle_from_the_press_cell_which_stays_current_to_the_pointer_cell()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        Run(
            grid,
            10,
            app => Raise(app, MouseFlags.LeftButtonPressed, ColumnB, 1),
            app => Raise(app, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, ColumnC, 3),
            app => Raise(app, MouseFlags.LeftButtonReleased, ColumnC, 3));

        Assert.Equal(new GridRange(0, 1, 2, 2), grid.SelectedRange);
        Assert.Equal((0, 1), (model.Position.Row, model.Position.Column));
        grid.HandleKey(Key.CursorDown);
        Assert.Equal((1, 1), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void The_click_that_follows_the_release_of_a_drag_does_not_change_the_range()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        Run(
            grid,
            10,
            app => Raise(app, MouseFlags.LeftButtonPressed, ColumnB, 1),
            app => Raise(app, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, ColumnC, 3),
            app => Raise(app, MouseFlags.LeftButtonReleased, ColumnC, 3),
            app => Raise(app, MouseFlags.LeftButtonClicked, ColumnC, 3));

        Assert.Equal(new GridRange(0, 1, 2, 2), grid.SelectedRange);
    }

    [Fact]
    public void A_press_and_release_without_a_drag_selects_nothing_and_the_click_places_the_cursor()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        // The steps check the state between them: a press and its release select nothing, and the next click places the cursor.
        Run(
            grid,
            10,
            app => Raise(app, MouseFlags.LeftButtonPressed, ColumnB, 2),
            app => Raise(app, MouseFlags.LeftButtonReleased, ColumnB, 2),
            app =>
            {
                Assert.Null(grid.SelectedRange);
                Assert.Equal((0, 0), (model.Position.Row, model.Position.Column));
                Raise(app, MouseFlags.LeftButtonClicked, ColumnB, 2);
            });

        Assert.Equal((1, 1), (model.Position.Row, model.Position.Column));
        Assert.Null(grid.SelectedRange);
    }

    [Fact]
    public void A_drag_past_the_bottom_edge_scrolls_the_rows_and_extends_the_range()
    {
        // The window has the header and three rows: the pointer on the fourth screen row is below the rows, which scrolls them by one.
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        Run(
            grid,
            4,
            app => Raise(app, MouseFlags.LeftButtonPressed, ColumnB, 1),
            app => Raise(app, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, ColumnB, 4));

        Assert.Equal(1, model.Position.FirstRow);
        Assert.Equal(0, model.Position.Row);
        Assert.Equal(new GridRange(0, 1, 3, 1), grid.SelectedRange);
    }

    [Fact]
    public void A_drag_from_the_gutter_selects_whole_rows()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);

        Run(
            grid,
            10,
            app => Raise(app, MouseFlags.LeftButtonPressed, 0, 1),
            app => Raise(app, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, 0, 3));

        Assert.Equal(new GridRange(0, 0, 2, 2), grid.SelectedRange);
    }

    [Fact]
    public void Selected_cells_are_drawn_on_the_selection_background_and_the_cursor_cell_keeps_the_cursor_colours()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);
        grid.HandleKey(Key.CursorDown.WithShift);
        grid.HandleKey(Key.CursorRight.WithShift);

        List<TerminalScreen> screens = Run(grid, 10);

        TerminalScreen screen = screens[0];
        Assert.Equal(CursorRow.Background, screen.Cells[1][ColumnA].Attribute.Background);
        Assert.Equal(DataGrid.SelectionBackground, screen.Cells[2][ColumnB].Attribute.Background);
        Assert.NotEqual(DataGrid.SelectionBackground, screen.Cells[3][ColumnA].Attribute.Background);
    }

    [Fact]
    public void With_the_option_off_a_click_on_the_gutter_only_moves_the_cursor_row_and_draws_no_selection()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid();
        grid.Show(model);

        List<TerminalScreen> screens = Run(grid, 10, app => Raise(app, MouseFlags.LeftButtonClicked, 0, 2));

        Assert.Null(grid.SelectedRange);
        Assert.Equal(1, model.Position.Row);
        Assert.NotEqual(DataGrid.SelectionBackground, screens[^1].Cells[2][ColumnA].Attribute.Background);
    }

    // Runs the grid in a window of the width and the height, in a fresh application, and returns the screens (the first, then one after each step).
    private static List<TerminalScreen> Run(DataGrid grid, int height, params Action<IApplication>[] steps)
    {
        grid.X = 0;
        grid.Y = 0;
        grid.Width = Dim.Fill();
        grid.Height = Dim.Fill();
        var window = new Window { X = 0, Y = 0, Width = Width, Height = height, BorderStyle = LineStyle.None };
        window.Add(grid);

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, height);
        return TerminalHarness.RunWindow(app, window, Width, height, steps.Select(step => (Action)(() => step(app))).ToArray());
    }

    // A mouse event at a screen position, as the terminal reports it: the grid is at the window's origin, so the screen is its own coordinates.
    private static void Raise(IApplication app, MouseFlags flags, int x, int y) =>
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x, y) });
}
