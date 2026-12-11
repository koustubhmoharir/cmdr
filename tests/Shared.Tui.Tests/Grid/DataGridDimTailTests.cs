using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The dim tail of a cell (<see cref="IGridData.DimFrom"/>): the text from its index is drawn dim, and the grid maps the index onto the fitted
/// text (<see cref="GridLayout.DimColumn"/>), so that padding, a cut with an ellipsis, wide characters, striped rows and the cursor's row are
/// handled. A data class that does not override it renders as before.
/// </summary>
[Collection("Terminal GUI")]
public sealed class DataGridDimTailTests
{
    // The window is wider than the grid's cells, so that a cell of the maximum width is not cut by the window. The cell of column 0 starts at 2
    // (the gutter of one-digit row numbers, and its space).
    private const int Width = 60;
    private const int Height = 6;
    private const int FirstColumn = 2;

    // The screen lines: the header is line 0, then the rows.
    private const int Line1 = 1;
    private const int Line2 = 2;
    private const int Line3 = 3;

    // The text colour of a dim cell in the grid.
    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    // The screen column of the second column of the right-aligned tests: the first column is three columns wide (its values are one character
    // long, so its width is the minimum), with its separator of three columns after it.
    private const int NumberColumn = FirstColumn + 3 + 3;

    [Fact]
    public void A_left_aligned_tail_is_drawn_dim_after_the_text_before_its_index_on_the_cell_background()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["Head", "1"], ["Alpha#1", "2"], ["Beta", "3"]],
            tails: [(1, 0, 5)]));

        List<TerminalScreen> screens = Run(grid);

        TerminalScreen screen = screens[^1];
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn].Attribute.Foreground);
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn + 4].Attribute.Foreground);
        Assert.Equal("#", screen.Cells[Line2][FirstColumn + 5].Grapheme);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 5].Attribute.Foreground);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 6].Attribute.Foreground);
        Assert.Equal(screen.Cells[Line2][FirstColumn].Attribute.Background, screen.Cells[Line2][FirstColumn + 5].Attribute.Background);
    }

    [Fact]
    public void The_dim_tail_is_on_the_striped_row_and_the_row_after_it_is_not_striped()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["Head", "1"], ["Alpha#1", "2"], ["Beta", "3"]],
            tails: [(1, 0, 5)]));

        List<TerminalScreen> screens = Run(grid);

        // Line 2 is striped, line 3 is not: the tail takes the stripe of its row, as the text before it does.
        Color striped = screens[^1].Cells[Line2][FirstColumn].Attribute.Background;
        Color plain = screens[^1].Cells[Line3][FirstColumn].Attribute.Background;
        Assert.NotEqual(plain, striped);
        Assert.Equal(striped, screens[^1].Cells[Line2][FirstColumn + 5].Attribute.Background);
    }

    [Fact]
    public void A_right_aligned_tail_is_mapped_past_the_padding()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["x", "Head"], ["x", "1234 #5"], ["x", "5 #1"]],
            tails: [(2, 1, 2)],
            right: [1]));

        List<TerminalScreen> screens = Run(grid);

        // The column is seven wide, and "5 #1" is right-aligned in it: three columns of padding, then the 5, the space and the dim "#1".
        TerminalScreen screen = screens[^1];
        Assert.NotEqual(DimText, screen.Cells[Line3][NumberColumn + 3].Attribute.Foreground);
        Assert.NotEqual(DimText, screen.Cells[Line3][NumberColumn + 4].Attribute.Foreground);
        Assert.Equal(DimText, screen.Cells[Line3][NumberColumn + 5].Attribute.Foreground);
        Assert.Equal("#", screen.Cells[Line3][NumberColumn + 5].Grapheme);
        Assert.Equal(DimText, screen.Cells[Line3][NumberColumn + 6].Attribute.Foreground);
    }

    [Fact]
    public void A_right_aligned_tail_with_no_padding_starts_at_its_index()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["x", "Head"], ["x", "1234 #5"], ["x", "5 #1"]],
            tails: [(1, 1, 5)],
            right: [1]));

        List<TerminalScreen> screens = Run(grid);

        Assert.NotEqual(DimText, screens[^1].Cells[Line2][NumberColumn + 4].Attribute.Foreground);
        Assert.Equal(DimText, screens[^1].Cells[Line2][NumberColumn + 5].Attribute.Foreground);
    }

    [Fact]
    public void A_tail_cut_inside_by_the_ellipsis_is_dim_with_the_ellipsis()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["x"], [LongText()]],
            tails: [(1, 0, 30)]));

        List<TerminalScreen> screens = Run(grid);

        // The column is 40 wide: 39 columns of text, then the ellipsis in the last column. The tail starts at index 30 of the text.
        TerminalScreen screen = screens[^1];
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn + 29].Attribute.Foreground);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 30].Attribute.Foreground);
        Assert.Equal("…", screen.Cells[Line2][FirstColumn + 39].Grapheme);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 39].Attribute.Foreground);
    }

    [Fact]
    public void A_tail_cut_before_by_the_ellipsis_is_not_drawn_dim()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["x"], [LongText()]],
            tails: [(1, 0, 45)]));

        List<TerminalScreen> screens = Run(grid);

        // The index is past the cut, so the cell has no dim text: the ellipsis and the text before it are in the cell's own colour.
        TerminalScreen screen = screens[^1];
        Color plain = screen.Cells[Line2][FirstColumn].Attribute.Foreground;
        Assert.Equal(plain, screen.Cells[Line2][FirstColumn + 30].Attribute.Foreground);
        Assert.Equal(plain, screen.Cells[Line2][FirstColumn + 39].Attribute.Foreground);
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn + 39].Attribute.Foreground);
    }

    [Fact]
    public void A_tail_after_wide_characters_counts_each_wide_character_as_two_columns()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["x", "Head"], ["日本語abc", "1"]],
            tails: [(1, 0, 3)]));

        List<TerminalScreen> screens = Run(grid);

        // The three wide characters are six columns, so the tail "abc" starts at column 8 of the screen.
        TerminalScreen screen = screens[^1];
        Assert.Equal("a", screen.Cells[Line2][FirstColumn + 6].Grapheme);
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn + 4].Attribute.Foreground);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 6].Attribute.Foreground);
    }

    [Fact]
    public void A_tail_on_the_cursor_row_band_takes_the_band_as_the_text_before_it_does()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["Alpha#1", "2"], ["x", "y"]],
            tails: [(0, 0, 5)],
            cursorRow: 0,
            cursorColumn: 1));

        List<TerminalScreen> screens = Run(grid);

        TerminalScreen screen = screens[^1];
        Color band = screen.Cells[Line1][FirstColumn].Attribute.Background;
        Assert.Equal(band, screen.Cells[Line1][FirstColumn + 5].Attribute.Background);
        Assert.NotEqual(CursorRow.Background, band);
        Assert.Equal(DimText, screen.Cells[Line1][FirstColumn + 5].Attribute.Foreground);
    }

    [Fact]
    public void An_active_cursor_cell_keeps_its_cursor_colours_whole_with_a_tail()
    {
        var grid = new DataGrid();
        grid.Show(Model(
            [["Head", "1"], ["Alpha#1", "2"]],
            tails: [(1, 0, 5)],
            cursorRow: 1,
            cursorColumn: 0));

        List<TerminalScreen> screens = Run(grid);

        TerminalScreen screen = screens[^1];
        Assert.Equal(CursorRow.Background, screen.Cells[Line2][FirstColumn + 5].Attribute.Background);
        Assert.Equal(new Color(0xFF, 0xFF, 0xFF), screen.Cells[Line2][FirstColumn + 5].Attribute.Foreground);
    }

    [Fact]
    public void An_inactive_cursor_cell_has_a_dim_tail_on_the_inactive_background()
    {
        var grid = new DataGrid { Active = false };
        grid.Show(Model(
            [["Head", "1"], ["Alpha#1", "2"], ["Beta", "3"]],
            tails: [(1, 0, 5)],
            cursorRow: 1,
            cursorColumn: 0));

        List<TerminalScreen> screens = Run(grid);

        TerminalScreen screen = screens[^1];
        Assert.Equal(DataGrid.InactiveCursorBackground, screen.Cells[Line2][FirstColumn].Attribute.Background);
        Assert.Equal(DataGrid.InactiveCursorBackground, screen.Cells[Line2][FirstColumn + 5].Attribute.Background);
        Assert.Equal(DimText, screen.Cells[Line2][FirstColumn + 5].Attribute.Foreground);
        Assert.NotEqual(DimText, screen.Cells[Line2][FirstColumn].Attribute.Foreground);
    }

    [Fact]
    public void The_layout_maps_the_tail_index_onto_the_fitted_cell()
    {
        var layout = new GridLayout(Data(
            [["x", "Head"], ["x", "1234 #5"], ["x", "5 #1"]],
            tails: [(1, 1, 5), (2, 1, 2), (1, 0, 30)],
            right: [1]));

        Assert.Equal(5, layout.DimColumn(1, 1));
        Assert.Equal(5, layout.DimColumn(2, 1));
        Assert.Equal(-1, layout.DimColumn(0, 1));
    }

    [Fact]
    public void The_layout_maps_a_tail_cut_inside_and_leaves_one_cut_before_it_alone()
    {
        var inside = new GridLayout(Data([["x"], [LongText()]], tails: [(1, 0, 30)]));
        var before = new GridLayout(Data([["x"], [LongText()]], tails: [(1, 0, 45)]));

        Assert.Equal(30, inside.DimColumn(1, 0));
        Assert.Equal(-1, before.DimColumn(1, 0));
    }

    [Fact]
    public void A_data_class_that_does_not_override_DimFrom_renders_each_cell_in_one_style()
    {
        var data = new FakeGridData(["a", "b"], [["x", "Head"], ["Alpha#1", "2"]], [], []);
        var layout = new GridLayout(data);

        Assert.Equal(-1, ((IGridData)data).DimFrom(1, 0));
        Assert.Equal(-1, layout.DimColumn(1, 0));

        var grid = new DataGrid();
        grid.Show(new FakeGridModel(data));
        List<TerminalScreen> screens = Run(grid);

        // Every glyph of the cell is in the cell's own colour: none is dim, and they share one attribute.
        TerminalScreen screen = screens[^1];
        Attribute first = screen.Cells[Line2][FirstColumn].Attribute;
        for (int x = FirstColumn; x < FirstColumn + 7; x++)
        {
            Assert.Equal(first, screen.Cells[Line2][x].Attribute);
        }
    }

    // A text of fifty columns: the cell's maximum is forty, so it is cut to 39 columns and an ellipsis.
    private static string LongText() => string.Concat(Enumerable.Repeat("ABCDEFGHIJ", 5));

    // The data of rows of text, whose columns are named a, b, c, … (the number of columns is the first row's).
    private static DimTailData Data(string[][] rows, (int Row, int Column, int From)[] tails, int[]? right = null)
    {
        string[] headers = Enumerable.Range(0, rows[0].Length).Select(column => ((char)('a' + column)).ToString()).ToArray();
        return new DimTailData(headers, rows, tails, right ?? []);
    }

    private static FakeGridModel Model(
        string[][] rows,
        (int Row, int Column, int From)[] tails,
        int[]? right = null,
        int cursorRow = 0,
        int cursorColumn = 0)
    {
        var model = new FakeGridModel(Data(rows, tails, right));
        model.Position.Row = cursorRow;
        model.Position.Column = cursorColumn;
        return model;
    }

    // Runs the grid in a window, in a fresh application, and returns the screens: the first, then one after each step.
    private static List<TerminalScreen> Run(DataGrid grid, params Action[] steps)
    {
        grid.X = 0;
        grid.Y = 0;
        grid.Width = Dim.Fill();
        grid.Height = Dim.Fill();
        var window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = LineStyle.None };
        window.Add(grid);

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        return TerminalHarness.RunWindow(app, window, Width, Height, steps);
    }

    // The cells of a test grid: the rows of text, the columns that are right-aligned, and the dim tails by row and column.
    private sealed class DimTailData(string[] headers, string[][] rows, (int Row, int Column, int From)[] tails, int[] right) : IGridData
    {
        public int ColumnCount => headers.Length;

        public int RowCount => rows.Length;

        public bool HasGutterMarks => false;

        public string Header(int column) => headers[column];

        public string CellText(int row, int column) => rows[row][column];

        public string FullText(int row, int column) => rows[row][column];

        public GridCellStyle Style(int row, int column) => GridCellStyle.Normal;

        public string? GutterMark(int row) => null;

        public bool IsRightAligned(int column) => right.Contains(column);

        public int DimFrom(int row, int column)
        {
            foreach ((int Row, int Column, int From) tail in tails)
            {
                if (tail.Row == row && tail.Column == column)
                {
                    return tail.From;
                }
            }

            return -1;
        }
    }
}
