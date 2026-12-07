using Rectangle = System.Drawing.Rectangle;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The cell styles, the gutter marks, the cell rectangles and the double click and paste of the grid, as drawn and as raised: a dim cell is grey, an
/// edited cell is on <see cref="DataGrid.EditedBackground"/>, a marked cell is in <see cref="DataGrid.MarkedText"/>; the gutter takes a mark column
/// when the data has marks; <see cref="DataGrid.CellRect"/> is the text area of a shown cell and null for a cell scrolled out; a double click raises
/// <see cref="DataGrid.CellActivated"/>; a paste goes to <see cref="DataGrid.PasteRequested"/>.
/// </summary>
[Collection("Terminal GUI")]
public sealed class GridCellStyleTests
{
    // The window's width in columns, and the rows of the three-column grid: the gutter of one-digit rows is two columns wide, then the columns
    // start at 2, 8 and 14 (each is three columns wide, with the separators between them).
    private const int Width = 40;
    private const int ColumnA = 2;
    private const int ColumnB = 8;
    private const int ColumnC = 14;

    // The text colour of a dim cell in the grid (the grey the grid draws dim text in).
    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    [Fact]
    public void An_edited_cell_is_drawn_on_the_edited_background()
    {
        var grid = new DataGrid();
        grid.Show(Model(styles: [(1, 1, GridCellStyle.Edited)]));

        List<TerminalScreen> screens = Run(grid, 6, (_) => { });

        Assert.Equal(DataGrid.EditedBackground, screens[^1].Cells[2][ColumnB].Attribute.Background);
        Assert.Equal(DataGrid.EditedText, screens[^1].Cells[2][ColumnB].Attribute.Foreground);
    }

    [Fact]
    public void A_dim_cell_is_drawn_in_the_dim_grey_and_a_normal_cell_is_not()
    {
        var grid = new DataGrid();
        grid.Show(Model(dim: [(0, 2)]));

        List<TerminalScreen> screens = Run(grid, 6, (_) => { });

        Assert.Equal(DimText, screens[^1].Cells[1][ColumnC].Attribute.Foreground);
        Assert.NotEqual(DimText, screens[^1].Cells[1][ColumnA].Attribute.Foreground);
    }

    [Fact]
    public void A_marked_cell_keeps_its_text_and_is_drawn_in_the_marked_colour()
    {
        var grid = new DataGrid();
        grid.Show(Model(styles: [(1, 0, GridCellStyle.Marked)]));

        List<TerminalScreen> screens = Run(grid, 6, (_) => { });

        Assert.Equal("1", screens[^1].Cells[2][ColumnA].Grapheme);
        Assert.Equal(DataGrid.MarkedText, screens[^1].Cells[2][ColumnA].Attribute.Foreground);
        Assert.NotEqual(DataGrid.EditedBackground, screens[^1].Cells[2][ColumnA].Attribute.Background);
    }

    [Fact]
    public void The_gutter_has_a_mark_column_after_the_row_number_when_the_data_has_marks()
    {
        GridLayout layout = Model(marks: [(1, "⚠")]).Layout;

        Assert.Equal(2, layout.GutterWidth);
        Assert.StartsWith("1  ", layout.Line(0, 0, 40), StringComparison.Ordinal);
        Assert.StartsWith("2⚠ ", layout.Line(1, 0, 40), StringComparison.Ordinal);
        Assert.StartsWith("   ", layout.Line(null, 0, 40), StringComparison.Ordinal);
    }

    [Fact]
    public void The_gutter_has_no_mark_column_when_the_data_has_no_marks()
    {
        GridLayout layout = Model().Layout;

        Assert.Equal(1, layout.GutterWidth);
        Assert.StartsWith("1 ", layout.Line(0, 0, 40), StringComparison.Ordinal);
    }

    [Fact]
    public void A_gutter_mark_is_drawn_on_the_screen_after_the_row_number()
    {
        var grid = new DataGrid();
        grid.Show(Model(marks: [(1, "+")]));

        List<TerminalScreen> screens = Run(grid, 6, (_) => { });

        // The second row is on the screen's third line (the header is the first); its number is one digit, then the mark, then a space, then the column.
        Assert.Equal("2", screens[^1].Cells[2][0].Grapheme);
        Assert.Equal("+", screens[^1].Cells[2][1].Grapheme);
        Assert.Equal(" ", screens[^1].Cells[2][2].Grapheme);
        // With the mark column the first data column starts at 3: the row's first value, "10", starts with its 1.
        Assert.Equal("1", screens[^1].Cells[2][3].Grapheme);
    }

    [Fact]
    public void The_cell_rectangle_is_the_text_area_of_a_shown_cell_and_the_header_is_row_minus_one()
    {
        var grid = new DataGrid();
        grid.Show(Model());
        Rectangle? cell = null;
        Rectangle? header = null;
        Rectangle? outside = null;

        Run(grid, 6, _ =>
        {
            cell = grid.CellRect(1, 1);
            header = grid.CellRect(-1, 2);
            outside = grid.CellRect(9, 1);
        });

        // The second row is on the screen's second data line (line 2), and its second column starts at 8, three columns wide.
        Assert.Equal(new Rectangle(ColumnB, 2, 3, 1), cell);
        Assert.Equal(new Rectangle(ColumnC, 0, 3, 1), header);
        Assert.Null(outside);
    }

    [Fact]
    public void A_cell_scrolled_out_of_the_view_has_no_rectangle()
    {
        var grid = new DataGrid();
        grid.Show(Model(rows: 30));
        Rectangle? shown = null;
        Rectangle? hidden = null;

        // Six screen lines: the header and five rows. The cursor is on the first row, so rows 5 and beyond are not shown.
        Run(grid, 6, _ =>
        {
            shown = grid.CellRect(4, 0);
            hidden = grid.CellRect(20, 0);
        });

        Assert.NotNull(shown);
        Assert.Null(hidden);
    }

    [Fact]
    public void A_double_click_on_a_cell_moves_the_cursor_there_and_raises_CellActivated()
    {
        FakeGridModel model = Model();
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(model);
        var activated = new List<(int Row, int Column)>();
        grid.CellActivated += (row, column) => activated.Add((row, column));

        Run(grid, 6, app => Raise(app, MouseFlags.LeftButtonDoubleClicked, ColumnB, 2));

        Assert.Equal(new[] { (1, 1) }, activated.ToArray());
        Assert.Equal((1, 1), (model.Position.Row, model.Position.Column));
    }

    [Fact]
    public void A_double_click_on_the_header_or_the_gutter_raises_nothing()
    {
        var grid = new DataGrid { AllowsRangeSelection = true };
        grid.Show(Model());
        var activated = new List<(int Row, int Column)>();
        grid.CellActivated += (row, column) => activated.Add((row, column));

        Run(grid, 6,
            app => Raise(app, MouseFlags.LeftButtonDoubleClicked, ColumnB, 0),
            app => Raise(app, MouseFlags.LeftButtonDoubleClicked, 0, 2));

        Assert.Empty(activated);
    }

    [Fact]
    public void Scrolling_the_rows_raises_Scrolled()
    {
        var grid = new DataGrid();
        grid.Show(Model(rows: 30));
        int scrolled = 0;
        grid.Scrolled += () => scrolled++;

        Run(grid, 6, _ => grid.ScrollRows(2));

        Assert.Equal(1, scrolled);
    }

    [Fact]
    public void A_paste_with_the_grid_focused_goes_to_PasteRequested()
    {
        var grid = new DataGrid { CanFocus = true };
        grid.Show(Model());
        var pasted = new List<string>();
        grid.PasteRequested += pasted.Add;

        Run(grid, 6, app => app.RaisePasteEvent("x\ty"));

        Assert.Equal(new[] { "x\ty" }, pasted.ToArray());
    }

    // A grid of three columns: the cell at row r and column c reads "rc", with the given styles, dim cells, marks and rows.
    private static FakeGridModel Model(
        (int Row, int Column, GridCellStyle Style)[]? styles = null,
        (int Row, int Column)[]? dim = null,
        (int Row, string Mark)[]? marks = null,
        int rows = 4) => new(new FakeGridData(
        ["a", "b", "c"],
        Enumerable.Range(0, rows).Select(r => new[] { $"{r}0", $"{r}1", $"{r}2" }).ToArray(),
        dim ?? [],
        [],
        styles,
        marks));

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
        return TerminalHarness.RunWindow(app, window, Width, height, steps.Select(step => (Action)(() =>
        {
            grid.SetFocus();
            step(app);
        })).ToArray());
    }

    // A mouse event at a screen position, as the terminal reports it: the grid is at the window's origin, so the screen is its own coordinates.
    private static void Raise(IApplication app, MouseFlags flags, int x, int y) =>
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x, y) });
}
