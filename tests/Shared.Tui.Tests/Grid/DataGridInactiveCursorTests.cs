using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The inactive cursor of the grid (<see cref="DataGrid.Active"/>): while the owner does not have the focus the cursor cell is drawn on
/// <see cref="DataGrid.InactiveCursorBackground"/> in the cell's own foreground, the cursor's row band is unchanged, and the look follows the
/// flag when it is set. The grid is active by default, so an owner that never sets the flag keeps the cursor's colours.
/// </summary>
[Collection("Terminal GUI")]
public sealed class DataGridInactiveCursorTests
{
    // The screen lines: the header is line 0, then the rows. The columns of the three-column grid start at 2, 8 and 14.
    private const int Width = 40;
    private const int Height = 6;
    private const int CursorLine = 1;
    private const int OtherLine = 2;
    private const int ColumnA = 2;
    private const int ColumnB = 8;

    // The text colour of a dim cell in the grid.
    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    // The text colour of the cursor cell when the grid is active.
    private static readonly Color CursorText = new(0xFF, 0xFF, 0xFF);

    [Fact]
    public void The_grid_is_active_by_default()
    {
        Assert.True(new DataGrid().Active);
    }

    [Fact]
    public void An_inactive_cursor_cell_is_drawn_on_the_inactive_background_in_the_normal_foreground()
    {
        var grid = new DataGrid { Active = false };
        grid.Show(Model());

        List<TerminalScreen> screens = Run(grid);

        TerminalScreen screen = screens[^1];
        Assert.Equal(DataGrid.InactiveCursorBackground, screen.Cells[CursorLine][ColumnA].Attribute.Background);
        Assert.Equal(screen.Cells[OtherLine][ColumnA].Attribute.Foreground, screen.Cells[CursorLine][ColumnA].Attribute.Foreground);
        Assert.NotEqual(CursorText, screen.Cells[CursorLine][ColumnA].Attribute.Foreground);
    }

    [Fact]
    public void An_inactive_cursor_on_a_dim_cell_keeps_the_dim_grey_on_the_inactive_background()
    {
        var grid = new DataGrid { Active = false };
        grid.Show(Model(dim: [(0, 0)]));

        List<TerminalScreen> screens = Run(grid);

        Assert.Equal(DimText, screens[^1].Cells[CursorLine][ColumnA].Attribute.Foreground);
        Assert.Equal(DataGrid.InactiveCursorBackground, screens[^1].Cells[CursorLine][ColumnA].Attribute.Background);
    }

    [Fact]
    public void An_active_cursor_cell_keeps_the_cursor_colours()
    {
        var grid = new DataGrid();
        grid.Show(Model());

        List<TerminalScreen> screens = Run(grid);

        Assert.Equal(CursorRow.Background, screens[^1].Cells[CursorLine][ColumnA].Attribute.Background);
        Assert.Equal(CursorText, screens[^1].Cells[CursorLine][ColumnA].Attribute.Foreground);
    }

    [Fact]
    public void The_cursor_row_band_is_the_same_whether_the_grid_is_active_or_not()
    {
        var grid = new DataGrid();
        grid.Show(Model());

        List<TerminalScreen> screens = Run(grid, () => grid.Active = false);

        // The other cells of the cursor's row are on the row band in both states.
        Assert.Equal(screens[0].Cells[CursorLine][ColumnB].Attribute.Background, screens[1].Cells[CursorLine][ColumnB].Attribute.Background);
        Assert.NotEqual(DataGrid.InactiveCursorBackground, screens[1].Cells[CursorLine][ColumnB].Attribute.Background);
    }

    [Fact]
    public void Setting_the_flag_redraws_the_cursor_cell_both_ways()
    {
        var grid = new DataGrid();
        grid.Show(Model());

        List<TerminalScreen> screens = Run(
            grid,
            () => grid.Active = false,
            () => grid.Active = true);

        Assert.Equal(
            new[] { CursorRow.Background, DataGrid.InactiveCursorBackground, CursorRow.Background },
            screens.Select(screen => screen.Cells[CursorLine][ColumnA].Attribute.Background).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cursor_cell_that_matches_a_search_takes_the_active_match_colours_whether_or_not_the_grid_is_active(bool active)
    {
        var grid = new DataGrid { Active = active };
        grid.Show(Model());
        grid.SetHighlight((row, column) => row == 0 && column == 0);

        TerminalScreen screen = Run(grid)[^1];

        Assert.Equal(new Color(ColorName16.BrightYellow), screen.Cells[CursorLine][ColumnA].Attribute.Background);
        Assert.Equal(new Color(ColorName16.Black), screen.Cells[CursorLine][ColumnA].Attribute.Foreground);
    }

    [Fact]
    public void A_matching_cell_that_is_not_the_cursor_takes_the_match_colours_and_the_cursor_row_band_is_kept()
    {
        var grid = new DataGrid();
        grid.Show(Model());
        grid.SetHighlight((row, column) => row == 1 && column == 0);

        TerminalScreen screen = Run(grid)[^1];

        Assert.Equal(new Color(0x5F, 0xA8, 0xA8), screen.Cells[OtherLine][ColumnA].Attribute.Background);
        Assert.Equal(new Color(ColorName16.Black), screen.Cells[OtherLine][ColumnA].Attribute.Foreground);
    }

    // A grid of three columns: the cell at row r and column c reads "rc", with the given dim cells, and the rows are four.
    private static FakeGridModel Model((int Row, int Column)[]? dim = null) => new(new FakeGridData(
        ["a", "b", "c"],
        Enumerable.Range(0, 4).Select(r => new[] { $"{r}0", $"{r}1", $"{r}2" }).ToArray(),
        dim ?? [],
        []));

    // Runs the grid in a window, in a fresh application, and returns the screens: the first, then one after each step.
    private static List<TerminalScreen> Run(DataGrid grid, params Action[] steps)
    {
        grid.X = 0;
        grid.Y = 0;
        grid.Width = Dim.Fill();
        grid.Height = Dim.Fill();
        var window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = Terminal.Gui.Drawing.LineStyle.None };
        window.Add(grid);

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        return TerminalHarness.RunWindow(app, window, Width, Height, steps.Select(step => (Action)(() => step())).ToArray());
    }
}
