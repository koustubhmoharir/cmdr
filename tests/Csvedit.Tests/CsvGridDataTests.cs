using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;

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
        var data = new CsvGridData(rows, ColumnMap.Identity(6));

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
        var data = new CsvGridData(rows, ColumnMap.Identity(2));

        Assert.Equal("·", data.CellText(0, 1));
        Assert.Equal(GridCellStyle.Dim, data.Style(0, 1));
        Assert.Equal(string.Empty, data.FullText(0, 1));
        Assert.Equal(GridCellStyle.Normal, data.Style(0, 0));
    }

    [Fact]
    public void An_edited_cell_is_drawn_as_edited_and_a_truncated_one_as_marked_with_its_cut_text_ending_in_the_mark()
    {
        var rows = new FakeRows(header: ["id", "name"], ["1", new string('x', 40_000)]);
        rows.SetState(0, 0, CellState.Edited);
        rows.SetState(0, 1, CellState.Truncated);
        var data = new CsvGridData(rows, ColumnMap.Identity(2));

        Assert.Equal(GridCellStyle.Edited, data.Style(0, 0));
        Assert.Equal(GridCellStyle.Marked, data.Style(0, 1));
        string shown = data.CellText(0, 1);
        Assert.EndsWith("…✂", shown, StringComparison.Ordinal);
        Assert.True(TextWidth.Columns(shown) <= GridLayout.MaxColumnWidth);
        Assert.Equal(40_000, data.FullText(0, 1).Length);
    }

    [Fact]
    public void A_malformed_row_has_the_warning_gutter_mark_and_the_gutter_has_marks()
    {
        var rows = new FakeRows(header: ["id"], ["1"])
        {
            Malformed = true,
        };
        var data = new CsvGridData(rows, ColumnMap.Identity(1));

        Assert.True(data.HasGutterMarks);
        Assert.Equal("⚠", data.GutterMark(0));
    }

    [Fact]
    public void The_full_text_is_the_raw_value_with_its_line_breaks_and_tabs()
    {
        var rows = new FakeRows(header: [], ["a\tb\r\nc"]);
        var data = new CsvGridData(rows, ColumnMap.Identity(1));

        Assert.Equal("a\tb\r\nc", data.FullText(0, 0));
        Assert.Equal("a→b↵c", data.CellText(0, 0));
    }

    [Fact]
    public void The_header_names_the_columns_it_has_and_the_spreadsheet_letters_the_rest()
    {
        var rows = new FakeRows(header: ["id", "full name"], ["1", "Ann", "x"]);
        var data = new CsvGridData(rows, ColumnMap.Identity(3));

        Assert.Equal("id", data.Header(0));
        Assert.Equal("full name", data.Header(1));
        Assert.Equal("C", data.Header(2));
    }

    [Fact]
    public void A_file_without_a_header_names_its_columns_by_letter()
    {
        var rows = new FakeRows(header: [], ["1", "2"]);
        var data = new CsvGridData(rows, ColumnMap.Identity(2));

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
        var data = new CsvGridData(rows, ColumnMap.Identity(2));

        Assert.True(data.IsRightAligned(0));
        Assert.False(data.IsRightAligned(1));
    }

    [Fact]
    public void Empty_values_are_not_counted_so_a_column_of_numbers_with_gaps_is_right_aligned()
    {
        var rows = new FakeRows(header: ["amount"], ["10"], [""], ["7"]);
        var data = new CsvGridData(rows, ColumnMap.Identity(1));

        Assert.True(data.IsRightAligned(0));
    }

    [Fact]
    public void A_column_with_no_values_is_left_aligned()
    {
        var rows = new FakeRows(header: ["empty"], [""], [""]);
        var data = new CsvGridData(rows, ColumnMap.Identity(1));

        Assert.False(data.IsRightAligned(0));
    }

    [Fact]
    public void The_column_count_is_the_one_given_and_the_rows_are_live()
    {
        var rows = new FakeRows(header: ["a"], ["1"]);
        var data = new CsvGridData(rows, ColumnMap.Identity(3));

        Assert.Equal(3, data.ColumnCount);
        Assert.Equal(1, data.RowCount);

        rows.Add(["2"]);

        Assert.Equal(2, data.RowCount);
    }

    [Fact]
    public void Type_colors_and_mismatches_are_distinct_on_light_dark_and_highlighted_backgrounds()
    {
        var data = new CsvGridData(new FakeRows([],
            ["Alice", "123", "1.25e0", " True ", "fALse", "2026-01-02", "2026-01-02 12:34", "oops"],
            ["", "", "", "", "", "", "", ""]),
            ColumnMap.Identity(8), overrides: new Dictionary<ColumnId, CsvColumnType>
            {
                [ColumnId.File(7)] = CsvColumnType.Boolean,
            });

        Color[] backgrounds = [new(0, 0, 0), new(255, 255, 255), DataGrid.EditedBackground, DataGrid.SelectionBackground, CursorRow.Background];
        foreach (Color background in backgrounds)
        {
            var colors = Enumerable.Range(0, 8).Select(column => data.CellForeground(0, column, background)).ToArray();
            Assert.DoesNotContain(null, colors);
            Assert.Equal(8, colors.Distinct().Count());
            Assert.Equal(ColorContrast.Pick(new Color(255, 160, 160), new Color(128, 0, 0), background), colors[7]);
            Assert.All(colors, color => Assert.True(ColorContrast.ContrastRatio(color!.Value, background) >= 3.0,
                $"Low contrast for {color} on {background}"));
        }

        Assert.Null(data.CellForeground(1, 3, DataGrid.SelectionBackground));
    }

    [Fact]
    public void Inference_uses_ninety_percent_of_nonblank_first_hundred_data_rows()
    {
        string[][] rows = Enumerable.Range(0, 101).Select(i => new[] { i < 90 ? "12" : "bad" }).ToArray();
        var data = new CsvGridData(new FakeRows(["value"], rows), ColumnMap.Identity(1));
        Assert.Equal(CsvColumnType.Integer, data.ColumnType(0));
        Assert.False(data.TypeMismatch(0, 0));
        Assert.True(data.TypeMismatch(90, 0));
        rows[89] = ["bad"];
        data = new CsvGridData(new FakeRows(["value"], rows), ColumnMap.Identity(1));
        Assert.Equal(CsvColumnType.Text, data.ColumnType(0));
    }

    [Theory]
    [InlineData("-12", "Integer")]
    [InlineData("1.23", "Decimal")]
    [InlineData("1.2e-3", "Number")]
    [InlineData("TRUE", "Boolean")]
    [InlineData("2024-02-29", "Date")]
    [InlineData("2024-02-29T12:30:45.123+05:30", "DateTime")]
    [InlineData("1,234", "Text")]
    [InlineData("2023-02-29", "Text")]
    public void Infers_invariant_types(string value, string typeName)
    {
        CsvColumnType expected = Enum.Parse<CsvColumnType>(typeName);
        var data = new CsvGridData(new FakeRows([], [value]), ColumnMap.Identity(1));
        Assert.Equal(expected, data.ColumnType(0));
        Assert.Equal(expected is CsvColumnType.Integer or CsvColumnType.Decimal or CsvColumnType.Number, data.IsRightAligned(0));
    }

    [Fact]
    public void Overrides_control_type_and_missing_blank_and_truncated_values_never_mismatch()
    {
        var rows = new FakeRows(["name", ""], ["bad", ""], [" ", "2"], ["3"], ["bad", "4"]);
        rows.SetState(3, 0, CellState.Truncated);
        var data = new CsvGridData(rows, ColumnMap.Identity(2), overrides: new Dictionary<ColumnId, CsvColumnType>
        {
            [ColumnId.File(0)] = CsvColumnType.Integer,
            [ColumnId.File(1)] = CsvColumnType.Auto,
        });
        Assert.Equal(CsvColumnType.Integer, data.ColumnType(0));
        Assert.Equal(CsvColumnType.Integer, data.ColumnType(1));
        Assert.True(data.TypeMismatch(0, 0));
        Assert.False(data.TypeMismatch(1, 0));
        Assert.False(data.TypeMismatch(2, 1));
        Assert.False(data.TypeMismatch(3, 0));
        Assert.True(data.ShowHeaderNames);
        Assert.Equal(("A", "name", "Integer", ""), data.HeaderParts(0));
        Assert.False(new CsvGridData(new FakeRows([], ["1"]), ColumnMap.Identity(1)).ShowHeaderNames);
    }

    [Fact]
    public void Date_and_timestamp_or_integer_and_decimal_share_the_broader_type()
    {
        var data = new CsvGridData(new FakeRows([], ["2024-01-01", "1"], ["2024-01-01 12:00:00Z", "1.5"]), ColumnMap.Identity(2));
        Assert.Equal(CsvColumnType.DateTime, data.ColumnType(0));
        Assert.Equal(CsvColumnType.Decimal, data.ColumnType(1));
        Assert.False(data.TypeMismatch(0, 0));
    }

    [Fact]
    public void Ambiguous_dates_are_text_and_compact_dates_are_not_integers()
    {
        var data = new CsvGridData(new FakeRows([],
            ["01/02/2024", "20240229", "01022024", "01022024"],
            ["03/04/2024", "20240131", "03042024", "13022024"]), ColumnMap.Identity(4));
        Assert.Equal(CsvColumnType.Text, data.ColumnType(0));
        Assert.Null(data.DateFormat(0));
        Assert.Equal(CsvColumnType.Date, data.ColumnType(1));
        Assert.Equal("yyyyMMdd", data.DateFormat(1));
        Assert.Equal(CsvColumnType.Text, data.ColumnType(2));
        Assert.Equal("ddMMyyyy", data.DateFormat(3));
    }

    [Fact]
    public void Date_evidence_must_be_in_the_first_hundred_rows_and_outliers_are_flagged()
    {
        string[][] rows = Enumerable.Range(0, 101).Select(i => new[]
        {
            i == 100 ? "23/12/2025" : i == 0 ? "01/02/2025" : "",
            i < 90 ? "20250201" : "20250231",
        }).ToArray();
        var data = new CsvGridData(new FakeRows([], rows), ColumnMap.Identity(2));
        Assert.Equal(CsvColumnType.Text, data.ColumnType(0));
        Assert.Equal(CsvColumnType.Date, data.ColumnType(1));
        Assert.True(data.TypeMismatch(100, 1));
    }

    [Fact]
    public void Explicit_date_formats_control_mismatch_and_default_when_not_provided()
    {
        var data = new CsvGridData(new FakeRows([], ["31/12/2024", "2024-12-31 12:00:00"], ["12/31/2024", "bad"]),
            ColumnMap.Identity(2), overrides: new Dictionary<ColumnId, CsvColumnType>
            {
                [ColumnId.File(0)] = CsvColumnType.Date,
                [ColumnId.File(1)] = CsvColumnType.DateTime,
            }, dateFormats: new Dictionary<ColumnId, string> { [ColumnId.File(0)] = "dd'/'MM'/'yyyy" });
        Assert.Equal("dd'/'MM'/'yyyy", data.DateFormat(0));
        Assert.Equal("yyyy-MM-dd HH:mm:ss", data.DateFormat(1));
        Assert.False(data.TypeMismatch(0, 0));
        Assert.True(data.TypeMismatch(1, 0));
        Assert.False(data.TypeMismatch(0, 1));
        Assert.True(data.TypeMismatch(1, 1));
    }

    // The rows of a document for the tests: the header's fields and the rows' fields, with no edits and no malformed records.
    private sealed class FakeRows(IReadOnlyList<string> header, params string[][] rows) : IDocumentRows
    {
        private readonly List<string[]> _rows = [.. rows];
        private readonly Dictionary<(int Row, int Column), CellState> _states = [];

        public int RowCount => _rows.Count;

        public IReadOnlyList<string> HeaderFields { get; } = header;

        public int MaxFieldCount => Math.Max(HeaderFields.Count, _rows.Count == 0 ? 0 : _rows.Max(row => row.Length));

        public bool Malformed { get; set; }

        public void Add(string[] row) => _rows.Add(row);

        // Sets the state a cell reports (edited, truncated), as the document would for the cell.
        public void SetState(int row, int column, CellState state) => _states[(row, column)] = state;

        public IReadOnlyList<string> Fields(int row) => _rows[row];

        public CellState Cell(int row, int column)
        {
            CellState state = _states.GetValueOrDefault((row, column));
            return column >= _rows[row].Length ? state | CellState.Missing : state;
        }

        public bool IsInserted(int row) => false;

        public bool IsMalformed(int row) => Malformed;

        public string? MalformedReason(int row) => Malformed ? "unclosed quote" : null;

        public int HiddenFields(int row) => 0;

        public bool CanUndo => false;

        public bool CanRedo => false;
    }
}
