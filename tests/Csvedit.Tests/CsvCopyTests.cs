using Csvedit.Tui;
using Shared.Tui.Grid;

namespace Csvedit.Tests;

/// <summary>
/// The text of a copy, pure: the tab-separated quoting (a tab, a line break or a quote quotes a value), the CSV in the file's delimiter and quoting
/// and newline, the missing cells, and the size limit, which stops the reading early. The expected text is written out by hand.
/// </summary>
public sealed class CsvCopyTests
{
    // Three rows of three fields, the last one short of its third field.
    private static readonly string[][] Rows = [["1", "Ann", "10.5"], ["2", "Bob", "7"], ["3"]];

    /// <summary>Reads the test file's cell text, including missing fields.</summary>
    private static string CellText(int row, int column) => column < Rows[row].Length ? Rows[row][column] : string.Empty;

    [Fact]
    public void A_tab_separated_value_with_a_tab_a_line_break_or_a_quote_is_quoted_and_its_quotes_doubled()
    {
        string line = CsvCopy.TabRecord(["a\tb", "c\nd", "e\"f", "plain"]);

        Assert.Equal("\"a\tb\"\t\"c\nd\"\t\"e\"\"f\"\tplain", line);
    }

    [Fact]
    public void A_tab_copy_joins_the_fields_with_tabs_and_the_rows_with_line_feeds_and_a_missing_cell_is_empty()
    {
        string? text = CsvCopy.Tab(new GridRange(0, 0, 2, 2), CellText);

        Assert.Equal("1\tAnn\t10.5\n2\tBob\t7\n3\t\t", text);
    }

    [Fact]
    public void A_tab_copy_of_some_columns_takes_only_those_columns()
    {
        string? text = CsvCopy.Tab(new GridRange(0, 1, 1, 2), CellText);

        Assert.Equal("Ann\t10.5\nBob\t7", text);
    }

    [Fact]
    public void A_csv_copy_uses_the_file_delimiter_quoting_and_newline()
    {
        string[][] rows = [["a;b", "c"], ["x", "y"]];

        string? text = CsvCopy.Csv(new GridRange(0, 0, 1, 1), (row, column) => rows[row][column], ';', quoteAll: false, newline: "\r\n");

        Assert.Equal("\"a;b\";c\r\nx;y", text);
    }

    [Fact]
    public void A_csv_copy_of_a_file_that_quotes_every_field_quotes_them_all()
    {
        string[][] rows = [["a", "b"]];

        string? text = CsvCopy.Csv(new GridRange(0, 0, 0, 1), (row, column) => rows[row][column], ',', quoteAll: true, newline: "\n");

        Assert.Equal("\"a\",\"b\"", text);
    }

    [Fact]
    public void A_copy_at_the_limit_is_made_and_one_character_over_it_is_not()
    {
        // The limit counts the text's characters twice: five characters are ten bytes.
        string[][] rows = [["12345"]];
        string[][] over = [["123456"]];

        Assert.Equal("12345", CsvCopy.Tab(new GridRange(0, 0, 0, 0), (row, column) => rows[row][column], maxBytes: 10));
        Assert.Null(CsvCopy.Tab(new GridRange(0, 0, 0, 0), (row, column) => over[row][column], maxBytes: 10));
    }

    [Fact]
    public void A_copy_stops_reading_rows_once_it_is_over_the_limit()
    {
        // Each row of ten characters is one more than the last with its line feed: the copy is over 100 bytes at the fifth row (11 * 5 - 1 = 54 characters).
        int reads = 0;
        string row = new('x', 10);

        string? text = CsvCopy.Tab(
            new GridRange(0, 0, 999, 0),
            (_, _) =>
            {
                reads++;
                return row;
            },
            maxBytes: 100);

        Assert.Null(text);
        Assert.Equal(5, reads);
    }

    [Fact]
    public void The_default_limit_is_64_megabytes()
    {
        Assert.Equal(64L * 1024 * 1024, CsvCopy.MaxBytes);
    }
}
