using Csvedit.Tui;

namespace Csvedit.Tests;

/// <summary>
/// Reads rows and columns by number or raw name, including invalid targets and rows beyond the indexed data.
/// </summary>
public sealed class CsvGoToTests
{

    /// <summary>Parses against the given row count and raw names.</summary>
    private static (GoToTarget? Target, string? Error) Parse(string text, int rows, string?[] names, bool complete = true) =>
        CsvGoTo.Parse(text, rows, names.Length, column => names[column], complete);

    [Fact]
    public void A_row_alone_is_the_row_one_based_and_keeps_the_cursor_column()
    {
        var (target, error) = Parse("3", 10, ["id", "name", "amount"]);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, null), target);
    }

    [Fact]
    public void A_row_and_a_column_number_go_to_that_column_one_based()
    {
        var (target, error) = Parse("3:2", 10, ["id", "name", "amount"]);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, 1), target);
    }

    [Fact]
    public void A_column_name_is_found_case_insensitively_and_surrounding_spaces_are_ignored()
    {
        var (target, error) = Parse(" 3 : NAME ", 10, ["id", "name", "amount"]);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(2, 1), target);
    }

    [Fact]
    public void A_displayed_letter_is_not_a_name_for_an_unnamed_column()
    {
        Assert.Equal((null, "There is no column \"C\"."), Parse("1:C", 10, [null, null, null]));
        Assert.Equal((new GoToTarget(0, 2), null), Parse("1:C", 10, [null, null, "C"]));
    }

    [Fact]
    public void Duplicate_raw_names_match_the_first_view_column()
    {
        Assert.Equal((new GoToTarget(0, 1), null), Parse("1:price", 10, ["amount", "Price", "price"]));
    }

    [Fact]
    public void Text_that_names_no_row_says_how_to_type_one()
    {
        Assert.Equal((null, CsvGoTo.Hint), Parse("abc", 10, ["id"]));
        Assert.Equal((null, CsvGoTo.Hint), Parse(string.Empty, 10, ["id"]));
        Assert.Equal((null, CsvGoTo.Hint), Parse("3:", 10, ["id"]));
        Assert.Equal((null, CsvGoTo.Hint), Parse("-3", 10, ["id"]));
    }

    [Fact]
    public void A_column_that_does_not_exist_says_so()
    {
        Assert.Equal((null, "There is no column 9."), Parse("3:9", 10, ["id", "name", "amount"]));
        Assert.Equal((null, "There is no column \"zzz\"."), Parse("3:zzz", 10, ["id", "name", "amount"]));
        Assert.Equal((null, "There is no column 0."), Parse("3:0", 10, ["id"]));
    }

    [Fact]
    public void A_row_past_the_rows_read_while_the_file_is_still_read_is_not_read_yet()
    {
        Assert.Equal((null, "Row 1,204 is not read yet."), Parse("1204", 1000, ["id"], complete: false));
    }

    [Fact]
    public void A_row_within_the_rows_read_while_the_file_is_still_read_goes_there()
    {
        var (target, error) = Parse("1000", 1000, ["id"], complete: false);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(999, null), target);
    }

    [Fact]
    public void A_row_past_the_end_of_a_read_file_is_the_last_row()
    {
        var (target, error) = Parse("99999999999999999999", 10, ["id"]);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(9, null), target);
    }

    [Fact]
    public void A_row_below_one_is_the_first_row_as_mdedit_clamps_it()
    {
        var (target, error) = Parse("0", 10, ["id"]);

        Assert.Null(error);
        Assert.Equal(new GoToTarget(0, null), target);
    }
}
