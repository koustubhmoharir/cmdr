using Csvedit.Core.Document;
using Csvedit.Tui;

namespace Csvedit.Tests;

/// <summary>
/// The cells of a document as the grid shows them: the column names, the one-line escapes of the values, the dim missing cells, the raw full text,
/// and the numeric columns that are right-aligned.
/// </summary>
public sealed class CsvGridDataTests
{
    [Theory]
    [InlineData(0, "A")]
    [InlineData(1, "B")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void ColumnName_is_the_spreadsheet_name_of_the_column(int index, string name)
    {
        Assert.Equal(name, CsvGridData.ColumnName(index));
    }

    [Fact]
    public void Values_show_line_breaks_tabs_and_controls_as_one_line_each()
    {
        var rows = new FakeRows(
            header: [],
            ["a\r\nb", "c\nd", "e\rf", "tab\there", "ctl\u0001x", "del\u007Fx"]);
        var data = new CsvGridData(rows, columnCount: 6);

        Assert.Equal("a↵b", data.CellText(0, 0));
        Assert.Equal("c↵d", data.CellText(0, 1));
        Assert.Equal("e↵f", data.CellText(0, 2));
        Assert.Equal("tab→here", data.CellText(0, 3));
        Assert.Equal("ctl␁x", data.CellText(0, 4));
        Assert.Equal("del␡x", data.CellText(0, 5));
    }

    [Fact]
    public void A_missing_cell_shows_a_dim_dot_and_its_full_text_is_empty()
    {
        var rows = new FakeRows(header: ["id", "name"], ["1"]);
        var data = new CsvGridData(rows, columnCount: 2);

        Assert.Equal("·", data.CellText(0, 1));
        Assert.True(data.IsDim(0, 1));
        Assert.Equal(string.Empty, data.FullText(0, 1));
        Assert.False(data.IsDim(0, 0));
    }

    [Fact]
    public void The_full_text_is_the_raw_value_with_its_line_breaks_and_tabs()
    {
        var rows = new FakeRows(header: [], ["a\tb\r\nc"]);
        var data = new CsvGridData(rows, columnCount: 1);

        Assert.Equal("a\tb\r\nc", data.FullText(0, 0));
        Assert.Equal("a→b↵c", data.CellText(0, 0));
    }

    [Fact]
    public void The_header_names_the_columns_it_has_and_the_spreadsheet_letters_the_rest()
    {
        var rows = new FakeRows(header: ["id", "full name"], ["1", "Ann", "x"]);
        var data = new CsvGridData(rows, columnCount: 3);

        Assert.Equal("id", data.Header(0));
        Assert.Equal("full name", data.Header(1));
        Assert.Equal("C", data.Header(2));
    }

    [Fact]
    public void A_file_without_a_header_names_its_columns_by_letter()
    {
        var rows = new FakeRows(header: [], ["1", "2"]);
        var data = new CsvGridData(rows, columnCount: 2);

        Assert.Equal("A", data.Header(0));
        Assert.Equal("B", data.Header(1));
    }

    [Fact]
    public void A_column_of_numbers_is_right_aligned_and_one_text_value_makes_it_left_aligned()
    {
        var rows = new FakeRows(
            header: ["numbers", "mixed"],
            ["1", "1"],
            ["-2.5", "2"],
            ["3e2", "two"]);
        var data = new CsvGridData(rows, columnCount: 2);

        Assert.True(data.IsRightAligned(0));
        Assert.False(data.IsRightAligned(1));
    }

    [Fact]
    public void Empty_values_are_not_counted_so_a_column_of_numbers_with_gaps_is_right_aligned()
    {
        var rows = new FakeRows(header: ["amount"], ["10"], [""], ["7"]);
        var data = new CsvGridData(rows, columnCount: 1);

        Assert.True(data.IsRightAligned(0));
    }

    [Fact]
    public void A_column_with_no_values_is_left_aligned()
    {
        var rows = new FakeRows(header: ["empty"], [""], [""]);
        var data = new CsvGridData(rows, columnCount: 1);

        Assert.False(data.IsRightAligned(0));
    }

    [Fact]
    public void The_column_count_is_the_one_given_and_the_rows_are_live()
    {
        var rows = new FakeRows(header: ["a"], ["1"]);
        var data = new CsvGridData(rows, columnCount: 3);

        Assert.Equal(3, data.ColumnCount);
        Assert.Equal(1, data.RowCount);

        rows.Add(["2"]);

        Assert.Equal(2, data.RowCount);
    }

    // The rows of a document for the tests: the header's fields and the rows' fields, with no edits and no malformed records.
    private sealed class FakeRows(IReadOnlyList<string> header, params string[][] rows) : IDocumentRows
    {
        private readonly List<string[]> _rows = [.. rows];

        public int RowCount => _rows.Count;

        public IReadOnlyList<string> HeaderFields { get; } = header;

        public void Add(string[] row) => _rows.Add(row);

        public IReadOnlyList<string> Fields(int row) => _rows[row];

        public CellState Cell(int row, int column) => throw new NotSupportedException();

        public bool IsInserted(int row) => false;

        public bool IsMalformed(int row) => false;

        public string? MalformedReason(int row) => null;

        public int HiddenFields(int row) => 0;

        public bool CanUndo => false;

        public bool CanRedo => false;
    }
}
