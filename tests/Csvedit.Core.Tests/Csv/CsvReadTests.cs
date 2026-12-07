using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvReadTests
{
    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Records_have_fields_and_contiguous_byte_spans(CsvEncoding e)
    {
        const string text = "a,b\r\n\"x,\"\"y\"\"\",2\n3,\"l1\nl2\"\r4,5";
        var page = ReadAll(text, e);

        Assert.Equal(new[] { new[] { "a", "b" }, new[] { "x,\"y\"", "2" }, new[] { "3", "l1\nl2" }, new[] { "4", "5" } },
            Fields(page));
        long[] ends = { Offset(e, "a,b\r\n"), Offset(e, "a,b\r\n\"x,\"\"y\"\"\",2\n"), Offset(e, "a,b\r\n\"x,\"\"y\"\"\",2\n3,\"l1\nl2\"\r"), Offset(e, text) };
        int unit = TextOf(e).GetByteCount("\r");
        int[] terminators = { 2 * unit, unit, unit, 0 };
        long start = CsvFile.BomLength(e);
        for (int i = 0; i < ends.Length; i++)
        {
            Assert.Equal(start, page.Records[i].Start);
            Assert.Equal(ends[i], page.Records[i].End);
            Assert.Equal(terminators[i], page.Records[i].TerminatorLength);
            Assert.Null(page.Records[i].Error);
            start = ends[i];
        }
        Assert.Equal(ends[^1], page.End);
        Assert.True(page.AtEnd);
    }

    [Fact]
    public void Mixed_terminators_each_end_a_record()
    {
        var page = ReadAll("a\rb\nc\r\nd", CsvEncoding.Utf8);
        Assert.Equal(new[] { new[] { "a" }, new[] { "b" }, new[] { "c" }, new[] { "d" } }, Fields(page));
        Assert.Equal(new[] { 1, 1, 2, 0 }, page.Records.Select(r => r.TerminatorLength));
    }

    [Fact]
    public void Empty_lines_are_records_with_one_empty_field()
    {
        var page = ReadAll("a\n\nb\n", CsvEncoding.Utf8);
        Assert.Equal(new[] { new[] { "a" }, new[] { "" }, new[] { "b" } }, Fields(page));
        Assert.Equal((2L, 3L), (page.Records[1].Start, page.Records[1].End));
    }

    [Fact]
    public void Ragged_rows_keep_their_own_field_counts()
    {
        var page = ReadAll("a,b\n1\n1,2,3\n", CsvEncoding.Utf8);
        Assert.Equal(new[] { 2, 1, 3 }, page.Records.Select(r => r.Fields.Length));
        Assert.All(page.Records, r => Assert.Null(r.Error));
    }

    [Fact]
    public void Stray_quote_in_unquoted_field_is_literal()
    {
        var page = ReadAll("a\"b,c\n", CsvEncoding.Utf8);
        Assert.Equal(new[] { "a\"b", "c" }, page.Records[0].Fields);
        Assert.Null(page.Records[0].Error);
    }

    [Fact]
    public void Text_after_closing_quote_is_an_error_and_is_kept_literally()
    {
        var page = ReadAll("\"ab\"cd,e\n", CsvEncoding.Utf8);
        Assert.Equal(new[] { "abcd", "e" }, page.Records[0].Fields);
        Assert.Equal("Unexpected character after closing quote", page.Records[0].Error);
    }

    [Fact]
    public void Unclosed_quote_is_a_physical_line_and_the_rest_of_the_file_reads_on()
    {
        const string text = "a,b\n\"x,y\nc,d\n";
        var page = ReadAll(text, CsvEncoding.Utf8);

        Assert.Equal(3, page.Records.Count);
        var broken = page.Records[1];
        Assert.Equal("Unclosed quote", broken.Error);
        Assert.Equal(new[] { "\"x", "y" }, broken.Fields);
        Assert.Equal(Offset(CsvEncoding.Utf8, "a,b\n"), broken.Start);
        Assert.Equal(Offset(CsvEncoding.Utf8, "a,b\n\"x,y\n"), broken.End);
        Assert.Equal(1, broken.TerminatorLength);

        Assert.Equal(new[] { "c", "d" }, page.Records[2].Fields);
        Assert.Equal(broken.End, page.Records[2].Start);
        Assert.Equal(text.Length, page.Records[2].End);
        Assert.True(page.AtEnd);
    }

    [Fact]
    public void Overlong_quoted_value_is_a_physical_line()
    {
        // The quoted field exceeds MaxQuotedUnits but its physical lines are short: the record falls back to its first line.
        string text = "\"" + string.Concat(Enumerable.Repeat("x,y\n", 300_000)) + "\"\na,b\n";
        var page = ReadAll(text, CsvEncoding.Utf8);

        Assert.Equal("Quoted value too long", page.Records[0].Error);
        Assert.Equal(new[] { "\"x", "y" }, page.Records[0].Fields);
        Assert.Equal(1, page.Records[0].TerminatorLength);
        Assert.Equal(new[] { "x", "y" }, page.Records[1].Fields);
        Assert.Null(page.Records[1].Error);
    }

    [Fact]
    public void Unterminated_last_record_has_zero_terminator_length()
    {
        var page = ReadAll("a,b\nc", CsvEncoding.Utf8);
        Assert.Equal(0, page.Records[1].TerminatorLength);
        Assert.Equal(5, page.Records[1].End);
        Assert.True(page.AtEnd);
    }

    [Fact]
    public void Quoted_fields_with_embedded_crlf_and_quotes_round_trip()
    {
        var page = ReadAll("\"a\r\nb\",\"say \"\"hi\"\"\"\r\n", CsvEncoding.Utf8);
        Assert.Equal(new[] { "a\r\nb", "say \"hi\"" }, page.Records[0].Fields);
        Assert.Equal(2, page.Records[0].TerminatorLength);
    }

    [Fact]
    public void Tab_delimiter_splits_on_tabs_and_keeps_commas()
    {
        var page = ReadAll("a\tb,c\n\"x\ty\"\tz\n", CsvEncoding.Utf8, '\t');
        Assert.Equal(new[] { new[] { "a", "b,c" }, new[] { "x\ty", "z" } }, Fields(page));
    }

    [Fact]
    public void Start_below_the_bom_is_treated_as_the_bom()
    {
        var page = CsvFile.ReadRecords(Stream("a\n", CsvEncoding.Utf8Bom), Format(CsvEncoding.Utf8Bom), 0, 10);
        Assert.Equal(3, page.Start);
        Assert.Equal(3, page.Records[0].Start);
        Assert.Equal(new[] { "a" }, page.Records[0].Fields);
    }

    [Fact]
    public void Start_inside_a_utf16_code_unit_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            CsvFile.ReadRecords(Stream("ab", CsvEncoding.Utf16LE), Format(CsvEncoding.Utf16LE), 3, 1));
    }

    [Fact]
    public void Lines_have_offsets_and_ignore_quotes()
    {
        var lines = CsvFile.ReadLines(Stream("h1\nh2\r\n\"multi\nline\"\nlast", CsvEncoding.Utf8), CsvEncoding.Utf8, 0, 10);
        Assert.Equal(new[] { "h1", "h2", "\"multi", "line\"", "last" }, lines.Select(l => l.Text));
        Assert.Equal(new[] { 0L, 3, 7, 14, 20 }, lines.Select(l => l.Start));
        Assert.Equal(new[] { 3L, 7, 14, 20, 24 }, lines.Select(l => l.End));
    }

    [Fact]
    public void Lines_from_a_start_offset_honour_the_limit()
    {
        var lines = CsvFile.ReadLines(Stream("h1\nh2\r\n\"multi\nline\"\nlast", CsvEncoding.Utf8), CsvEncoding.Utf8, 3, 2);
        Assert.Equal(new[] { "h2", "\"multi" }, lines.Select(l => l.Text));
        Assert.Equal(new[] { 3L, 7 }, lines.Select(l => l.Start));
    }

    [Fact]
    public void Lines_with_an_empty_remainder_return_nothing()
    {
        Assert.Empty(CsvFile.ReadLines(Stream("a\n", CsvEncoding.Utf8), CsvEncoding.Utf8, 2, 10));
    }

    [Theory]
    [InlineData("a,b,c\n1,\"2,3\",4\n5,6,7", ',')]
    [InlineData("a\tb\tc\n1\t2\t3", '\t')]
    [InlineData("a;b\n1;2\n3;4", ';')]
    [InlineData("a|b\n1|2", '|')]
    [InlineData("just words\nmore words", ',')]
    public void SuggestDelimiter_picks_the_consistent_delimiter(string text, char expected)
    {
        var lines = CsvFile.ReadLines(Stream(text, CsvEncoding.Utf8), CsvEncoding.Utf8, 0, 100);
        Assert.Equal(expected, CsvFile.SuggestDelimiter(lines));
    }

    [Fact]
    public void SuggestDelimiter_prefers_the_delimiter_with_consistent_counts_over_decimal_commas()
    {
        var lines = CsvFile.ReadLines(Stream("a;b;1,5\nc;d;2,5\ne;f;3,5", CsvEncoding.Utf8), CsvEncoding.Utf8, 0, 100);
        Assert.Equal(';', CsvFile.SuggestDelimiter(lines));
    }
}
