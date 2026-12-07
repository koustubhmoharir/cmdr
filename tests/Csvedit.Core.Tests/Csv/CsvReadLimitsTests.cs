using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvReadLimitsTests
{
    private static CsvFormat WithLimits(CsvReadLimits limits) => Format(CsvEncoding.Utf8) with { Limits = limits };

    [Fact]
    public void The_default_limits_are_the_CsvLimits_values()
    {
        Assert.Equal(new CsvReadLimits(CsvLimits.MaxFieldChars, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits), CsvReadLimits.Default);
        Assert.Equal(CsvReadLimits.Default, Format(CsvEncoding.Utf8).Limits);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 0)]
    [InlineData(-1, 1, 1)]
    public void Limits_below_one_are_refused(int maxFieldChars, int maxFields, int maxQuotedUnits)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CsvReadLimits(maxFieldChars, maxFields, maxQuotedUnits));
    }

    [Fact]
    public void MaxFields_returns_the_first_three_fields_and_counts_the_rest()
    {
        var format = WithLimits(new CsvReadLimits(CsvLimits.MaxFieldChars, 3, CsvLimits.MaxQuotedUnits));
        var row = CsvFile.ReadRecords(Stream("a,b,c,d,e\n", CsvEncoding.Utf8), format, 0, 1).Records[0];

        Assert.Equal(new[] { "a", "b", "c" }, row.Fields);
        Assert.Equal(2, row.HiddenFields);
        Assert.Equal(3, row.Spans.Length);
        Assert.Null(row.Error);
    }

    [Fact]
    public void An_edited_row_with_hidden_fields_writes_them_raw()
    {
        const string text = "a,b,c,d,e\n";
        var format = WithLimits(new CsvReadLimits(CsvLimits.MaxFieldChars, 3, CsvLimits.MaxQuotedUnits));
        var row = CsvFile.ReadRecords(Stream(text, CsvEncoding.Utf8), format, 0, 1).Records[0];
        using var file = new TempCsv(Bytes(text, CsvEncoding.Utf8));

        var result = CsvFile.ReplaceRanges(file.Path, format,
            [new CsvRangeEdit(row.Start, row.End, [new EditedRow(row, new string?[] { "X", null, "Z" })])], "\n");

        Assert.Equal(new long[] { 0 }, result.Deltas);
        Assert.Equal("X,b,Z,d,e\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void MaxFieldChars_cuts_a_nine_char_value_to_five_and_lists_it_as_truncated()
    {
        var format = WithLimits(new CsvReadLimits(5, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits));
        var page = CsvFile.ReadRecords(Stream("abcdefghi,x\n", CsvEncoding.Utf8), format, 0, int.MaxValue);

        Assert.Equal(new[] { "abcde", "x" }, page.Records[0].Fields);
        Assert.Equal(new[] { 0 }, page.Records[0].Truncated);
    }

    [Fact]
    public void MaxFieldChars_keeps_a_value_of_exactly_the_limit_whole()
    {
        var format = WithLimits(new CsvReadLimits(5, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits));
        var page = CsvFile.ReadRecords(Stream("abcde,x\n", CsvEncoding.Utf8), format, 0, int.MaxValue);

        Assert.Equal(new[] { "abcde", "x" }, page.Records[0].Fields);
        Assert.Empty(page.Records[0].Truncated);
    }

    [Fact]
    public void A_cut_at_a_surrogate_pair_leaves_the_pair_out_whole()
    {
        var format = WithLimits(new CsvReadLimits(5, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits));
        // "abcd" then a surrogate pair: char 5 would be the high surrogate, so the cut is one char earlier.
        var page = CsvFile.ReadRecords(Stream("abcd\U0001F600z,x\n", CsvEncoding.Utf8), format, 0, int.MaxValue);

        Assert.Equal("abcd", page.Records[0].Fields[0]);
        Assert.Equal(new[] { 0 }, page.Records[0].Truncated);
        Assert.Equal("x", page.Records[0].Fields[1]);
    }

    [Fact]
    public void MaxQuotedUnits_accepts_a_quoted_value_of_seven_chars()
    {
        var format = WithLimits(new CsvReadLimits(CsvLimits.MaxFieldChars, CsvLimits.MaxFields, 8));
        var record = CsvFile.ReadRecords(Stream("\"abcdefg\",b\n", CsvEncoding.Utf8), format, 0, 1).Records[0];

        Assert.Null(record.Error);
        Assert.Equal(new[] { "abcdefg", "b" }, record.Fields);
    }

    [Fact]
    public void MaxQuotedUnits_makes_a_longer_quoted_value_malformed_and_reads_on()
    {
        var format = WithLimits(new CsvReadLimits(CsvLimits.MaxFieldChars, CsvLimits.MaxFields, 8));
        var page = CsvFile.ReadRecords(Stream("\"abcdefgh\",b\nnext,2\n", CsvEncoding.Utf8), format, 0, int.MaxValue);

        Assert.Equal(2, page.Records.Count);
        Assert.Equal("Quoted value too long", page.Records[0].Error);
        Assert.Equal(new[] { "\"abcdefgh\"", "b" }, page.Records[0].Fields);
        Assert.Null(page.Records[1].Error);
        Assert.Equal(new[] { "next", "2" }, page.Records[1].Fields);
    }

    [Fact]
    public void ReadLines_cuts_a_line_to_the_limit_and_sets_Truncated()
    {
        var lines = CsvFile.ReadLines(Stream("abcdefg\nxy\n", CsvEncoding.Utf8), CsvEncoding.Utf8, 0, 10,
            new CsvReadLimits(4, CsvLimits.MaxFields, CsvLimits.MaxQuotedUnits));

        Assert.Equal(2, lines.Count);
        Assert.Equal(0, lines[0].Start);
        Assert.Equal(8, lines[0].End);
        Assert.Equal("abcd", lines[0].Text);
        Assert.True(lines[0].Truncated);
        Assert.Equal(8, lines[1].Start);
        Assert.Equal(11, lines[1].End);
        Assert.Equal("xy", lines[1].Text);
        Assert.False(lines[1].Truncated);
    }
}
