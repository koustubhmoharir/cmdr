using Csvedit.Tui;
using Shared.Tui.Grid;

namespace Csvedit.Tests;

/// <summary>
/// The text of the go-to dialog read as a cell: a row, a row and a column by number or by header name, a spreadsheet letter for a file without a
/// header, the messages for text that names nothing, a row not read yet, and a row past the end, which is the last row once the file is read.
/// </summary>
public sealed class CsvGoToTests
{

    // A grid of the names given, with the number of rows read so far. The cells are not read by the parser.
    private static CellNames Names(int rows, params string[] headers) => new(headers, rows);

    [Fact]
    public void A_row_alone_is_the_row_one_based_and_keeps_the_cursor_column()
    {
        var (target, error) = CsvGoTo.Parse("3", Names(10, "id", "name", "amount"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, null), target);
    }

    [Fact]
    public void A_row_and_a_column_number_go_to_that_column_one_based()
    {
        var (target, error) = CsvGoTo.Parse("3:2", Names(10, "id", "name", "amount"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, 1), target);
    }

    [Fact]
    public void A_column_name_is_found_case_insensitively_and_surrounding_spaces_are_ignored()
    {
        var (target, error) = CsvGoTo.Parse(" 3 : NAME ", Names(10, "id", "name", "amount"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, 1), target);
    }

    [Fact]
    public void A_spreadsheet_letter_names_the_column_of_a_file_without_a_header()
    {
        // A file without a header names its columns A, B, C, ...
        var (target, error) = CsvGoTo.Parse("1:c", Names(10, "A", "B", "C"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(0, 2), target);
    }

    [Fact]
    public void Text_that_names_no_row_says_how_to_type_one()
    {
        Assert.Equal((null, CsvGoTo.Hint), CsvGoTo.Parse("abc", Names(10, "id"), complete: true));
        Assert.Equal((null, CsvGoTo.Hint), CsvGoTo.Parse(string.Empty, Names(10, "id"), complete: true));
        Assert.Equal((null, CsvGoTo.Hint), CsvGoTo.Parse("3:", Names(10, "id"), complete: true));
        Assert.Equal((null, CsvGoTo.Hint), CsvGoTo.Parse("-3", Names(10, "id"), complete: true));
    }

    [Fact]
    public void A_column_that_does_not_exist_says_so()
    {
        Assert.Equal((null, "There is no column 9."), CsvGoTo.Parse("3:9", Names(10, "id", "name", "amount"), complete: true));
        Assert.Equal((null, "There is no column \"zzz\"."), CsvGoTo.Parse("3:zzz", Names(10, "id", "name", "amount"), complete: true));
        Assert.Equal((null, "There is no column 0."), CsvGoTo.Parse("3:0", Names(10, "id"), complete: true));
    }

    [Fact]
    public void A_row_past_the_rows_read_while_the_file_is_still_read_is_not_read_yet()
    {
        Assert.Equal((null, "Row 1,204 is not read yet."), CsvGoTo.Parse("1204", Names(1000, "id"), complete: false));
    }

    [Fact]
    public void A_row_within_the_rows_read_while_the_file_is_still_read_goes_there()
    {
        var (target, error) = CsvGoTo.Parse("1000", Names(1000, "id"), complete: false);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(999, null), target);
    }

    [Fact]
    public void A_row_past_the_end_of_a_read_file_is_the_last_row()
    {
        var (target, error) = CsvGoTo.Parse("99999999999999999999", Names(10, "id"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(9, null), target);
    }

    [Fact]
    public void A_row_below_one_is_the_first_row_as_mdedit_clamps_it()
    {
        var (target, error) = CsvGoTo.Parse("0", Names(10, "id"), complete: true);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(0, null), target);
    }

    // The column names of a grid, and its row count; the cells are not read by the parser.
    private sealed class CellNames(string[] headers, int rows) : IGridData
    {
        public int ColumnCount => headers.Length;

        public int RowCount => rows;

        public string Header(int column) => headers[column];

        public string CellText(int row, int column) => string.Empty;

        public string FullText(int row, int column) => string.Empty;

        public GridCellStyle Style(int row, int column) => GridCellStyle.Normal;

        public bool HasGutterMarks => false;

        public string? GutterMark(int row) => null;

        public bool IsRightAligned(int column) => false;
    }
}
