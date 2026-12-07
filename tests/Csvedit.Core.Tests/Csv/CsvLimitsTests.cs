using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvLimitsTests
{
    private const int Max = CsvLimits.MaxFieldChars;

    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    /// <summary>A value of the given length that ends in a quote and a line break, both of which the quoted form escapes.</summary>
    private static string QuotedValue(int chars) => new string('x', chars - 2) + "\"\n";

    private static string Quoted(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    /// <summary>The raw text of the bytes [start, end).</summary>
    private static string Text(byte[] bytes, long start, long end, CsvEncoding e) =>
        TextOf(e).GetString(bytes, (int)start, (int)(end - start));

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Values_of_exactly_the_limit_are_not_truncated(CsvEncoding e)
    {
        string plain = new string('x', Max);
        string quoted = QuotedValue(Max);
        var page = ReadAll(plain + ",b\r\n" + Quoted(quoted) + ",c\nnext,2\n", e);

        Assert.Equal(3, page.Records.Count);
        Assert.Equal(new[] { plain, "b" }, page.Records[0].Fields);
        Assert.Empty(page.Records[0].Truncated);
        Assert.Equal(new[] { quoted, "c" }, page.Records[1].Fields);
        Assert.Empty(page.Records[1].Truncated);
        Assert.Equal(new[] { "next", "2" }, page.Records[2].Fields);
        Assert.Null(page.Records[2].Error);
        Assert.True(page.AtEnd);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Values_longer_than_the_limit_are_cut_and_the_next_record_reads_on(CsvEncoding e)
    {
        string plain = new string('x', 40_000);
        string quoted = QuotedValue(40_000);
        var page = ReadAll(plain + ",b\r\n" + Quoted(quoted) + ",c\nnext,2\n", e);

        Assert.Equal(3, page.Records.Count);
        Assert.Equal(new[] { plain[..Max], "b" }, page.Records[0].Fields);
        Assert.Equal(new[] { 0 }, page.Records[0].Truncated);
        Assert.Equal(new[] { quoted[..Max], "c" }, page.Records[1].Fields);
        Assert.Equal(new[] { 0 }, page.Records[1].Truncated);
        Assert.Equal(new[] { "next", "2" }, page.Records[2].Fields);
        Assert.Empty(page.Records[2].Truncated);
        Assert.Null(page.Records[2].Error);
        Assert.True(page.AtEnd);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_cut_never_splits_a_character_or_a_surrogate_pair(CsvEncoding e)
    {
        string a = new string('a', Max);
        var cases = new (string Value, string Expected)[]
        {
            (a[..(Max - 1)] + "é" + "b", a[..(Max - 1)] + "é"),                 // 2-byte character as the last kept char
            (a[..(Max - 1)] + "中" + "b", a[..(Max - 1)] + "中"),                // 3-byte character as the last kept char
            (a[..(Max - 1)] + "\U0001F600" + "b", a[..(Max - 1)]),              // pair cut in half: one char less
            (a[..(Max - 2)] + "\U0001F600" + "bb", a[..(Max - 2)] + "\U0001F600"), // pair kept whole
            (a + "中", a),                                                     // character just past the limit
        };
        foreach (var (value, expected) in cases)
        {
            var page = ReadAll(value + ",next\n", e);
            Assert.Equal(expected, page.Records[0].Fields[0]);
            Assert.DoesNotContain('�', page.Records[0].Fields[0]);
            Assert.Equal(new[] { 0 }, page.Records[0].Truncated);
            Assert.Equal(new[] { "next" }, page.Records[0].Fields[1..]);
        }
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Long_values_of_multi_unit_characters_are_cut_cleanly(CsvEncoding e)
    {
        // Each value is longer than the bytes a value keeps, so the cut happens in the buffer as well as in the decoded text.
        var cases = new (string Value, string Expected)[]
        {
            (new string('中', 40_000), new string('中', Max)),
            (string.Concat(Enumerable.Repeat("\U0001F600", 20_000)), string.Concat(Enumerable.Repeat("\U0001F600", (Max - 1) / 2))),
            ("a" + new string('中', 40_000), "a" + new string('中', Max - 1)),
        };
        foreach (var (value, expected) in cases)
        {
            var page = ReadAll(value + ",b\n", e);
            Assert.Equal(expected, page.Records[0].Fields[0]);
            Assert.Equal(new[] { 0 }, page.Records[0].Truncated);
            Assert.Equal(new[] { "b" }, page.Records[0].Fields[1..]);
        }
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Fields_past_the_limit_are_counted_and_their_raw_bytes_are_known(CsvEncoding e)
    {
        var raw = Enumerable.Range(0, 150)
            .Select(i => i == 5 ? "\"q,\r\nq\"" : i == 120 ? "\"hid\r\nden,x\"" : "v" + i)
            .ToArray();
        byte[] bytes = Bytes(string.Join(",", raw) + "\r\n", e);
        var record = CsvFile.ReadRecords(new MemoryStream(bytes), Format(e), CsvFile.BomLength(e), 1).Records.Single();

        Assert.Null(record.Error);
        Assert.Equal(100, record.Fields.Length);
        Assert.Equal(100, record.Spans.Length);
        Assert.Equal(50, record.HiddenFields);
        Assert.Equal("q,\r\nq", record.Fields[5]);
        for (int i = 0; i < 100; i++)
            Assert.Equal(raw[i], Text(bytes, record.Spans[i].Start, record.Spans[i].End, e));

        string rest = Text(bytes, record.Spans[^1].End, record.End - record.TerminatorLength, e);
        Assert.Equal("," + string.Join(",", raw[100..]), rest);
        Assert.Equal(TextOf(e).GetByteCount("\r\n"), record.TerminatorLength);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Malformed_record_counts_its_hidden_fields_and_keeps_its_spans(CsvEncoding e)
    {
        string names = string.Join(",", Enumerable.Range(0, 150).Select(i => "v" + i));
        byte[] bytes = Bytes(names + ",\"x\r\nnext,1\n", e);
        var page = CsvFile.ReadRecords(new MemoryStream(bytes), Format(e), CsvFile.BomLength(e), 2);

        var broken = page.Records[0];
        Assert.Equal("Unclosed quote", broken.Error);
        Assert.Equal(100, broken.Fields.Length);
        Assert.Equal(51, broken.HiddenFields);
        Assert.Equal("v99", broken.Fields[99]);
        Assert.Equal("v99", Text(bytes, broken.Spans[99].Start, broken.Spans[99].End, e));
        Assert.Equal(Offset(e, names + ",\"x"), broken.End - broken.TerminatorLength);
        Assert.Equal(new[] { "next", "1" }, page.Records[1].Fields);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_line_of_twenty_megabytes_of_commas_allocates_only_its_first_fields(CsvEncoding e)
    {
        const int commas = 20_000_000;
        byte[] bytes = Bytes(new string(',', commas) + "\n", e);
        var stream = new MemoryStream(bytes, writable: false);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var page = CsvFile.ReadRecords(stream, Format(e), CsvFile.BomLength(e), 1);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        var record = page.Records.Single();
        Assert.Null(record.Error);
        Assert.Equal(CsvLimits.MaxFields, record.Fields.Length);
        Assert.Equal(commas + 1 - CsvLimits.MaxFields, record.HiddenFields);
        // The raw rest starts at the comma after field 99 and holds the commas that follow it.
        Assert.Equal(commas - (CsvLimits.MaxFields - 1), Text(bytes, record.Spans[^1].End, record.End - record.TerminatorLength, e).Length);
        Assert.True(allocated < 10L * 1024 * 1024, $"{allocated} bytes were allocated while reading the line.");
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Spans_cover_each_field_raw_and_exclude_delimiters_and_the_terminator(CsvEncoding e)
    {
        const string text = "a,\"b\"\"c\",,d\r\n";
        var record = ReadAll(text, e).Records.Single();

        Assert.Equal(new[] { "a", "b\"c", "", "d" }, record.Fields);
        Assert.Equal(new CsvFieldSpan[]
        {
            new(Offset(e, ""), Offset(e, "a")),
            new(Offset(e, "a,"), Offset(e, "a,\"b\"\"c\"")),
            new(Offset(e, "a,\"b\"\"c\","), Offset(e, "a,\"b\"\"c\",")),
            new(Offset(e, "a,\"b\"\"c\",,"), Offset(e, "a,\"b\"\"c\",,d")),
        }, record.Spans);
        Assert.Equal(Offset(e, text), record.End);
        Assert.Equal(TextOf(e).GetByteCount("\r\n"), record.TerminatorLength);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Unclosed_quote_is_a_physical_line_with_spans(CsvEncoding e)
    {
        const string text = "x,\"y,z\nnext,1\n";
        var page = ReadAll(text, e);

        var broken = page.Records[0];
        Assert.Equal("Unclosed quote", broken.Error);
        Assert.Equal(new[] { "x", "\"y", "z" }, broken.Fields);
        Assert.Equal(new CsvFieldSpan[]
        {
            new(Offset(e, ""), Offset(e, "x")),
            new(Offset(e, "x,"), Offset(e, "x,\"y")),
            new(Offset(e, "x,\"y,"), Offset(e, "x,\"y,z")),
        }, broken.Spans);
        Assert.Equal(Offset(e, "x,\"y,z\n"), broken.End);
        Assert.Equal(TextOf(e).GetByteCount("\n"), broken.TerminatorLength);
        Assert.Equal(new[] { "next", "1" }, page.Records[1].Fields);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Malformed_record_cuts_its_long_values_and_hides_nothing_else(CsvEncoding e)
    {
        string text = "a," + new string('x', 40_000) + ",\"q\nnext,1\n";
        var page = ReadAll(text, e);

        var broken = page.Records[0];
        Assert.Equal("Unclosed quote", broken.Error);
        Assert.Equal(new[] { "a", new string('x', Max), "\"q" }, broken.Fields);
        Assert.Equal(new[] { 1 }, broken.Truncated);
        Assert.Equal(0, broken.HiddenFields);
        Assert.Equal(new[] { "next", "1" }, page.Records[1].Fields);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void An_unterminated_line_with_a_stray_quote_is_one_record_that_ends_at_the_end_of_the_file(CsvEncoding e)
    {
        string text = "h\n\"" + new string('x', 2_000_000);
        var page = ReadAll(text, e);

        Assert.Equal(2, page.Records.Count);
        var broken = page.Records[1];
        Assert.Equal("Quoted value too long", broken.Error);
        Assert.Equal(0, broken.TerminatorLength);
        Assert.Equal(Offset(e, text), broken.End);
        Assert.Equal(new[] { 0 }, broken.Truncated);
        Assert.Equal(Max, broken.Fields[0].Length);
        Assert.True(page.AtEnd);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_quoted_value_over_MaxQuotedUnits_is_malformed_and_one_under_is_not(CsvEncoding e)
    {
        // The quote and the value together are one unit over the limit: the record is malformed and read as a physical line.
        var over = ReadAll("\"" + new string('x', CsvLimits.MaxQuotedUnits) + "\",b\nnext,2\n", e);
        Assert.Equal("Quoted value too long", over.Records[0].Error);
        Assert.Equal(TextOf(e).GetByteCount("\n"), over.Records[0].TerminatorLength);
        Assert.Equal(new[] { "b" }, over.Records[0].Fields[1..]);
        Assert.Equal(new[] { "next", "2" }, over.Records[1].Fields);

        var under = ReadAll("\"" + new string('x', CsvLimits.MaxQuotedUnits - 2) + "\",b\nnext,2\n", e);
        Assert.Null(under.Records[0].Error);
        Assert.Equal(new[] { "b" }, under.Records[0].Fields[1..]);
        Assert.Equal(new[] { 0 }, under.Records[0].Truncated);
        Assert.Equal(new[] { "next", "2" }, under.Records[1].Fields);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_long_unquoted_field_followed_by_a_short_quoted_field_is_fine(CsvEncoding e)
    {
        var page = ReadAll(new string('x', 2_000_000) + ",\"b\"\n", e);

        var record = page.Records.Single();
        Assert.Null(record.Error);
        Assert.Equal(new[] { new string('x', Max), "b" }, record.Fields);
        Assert.Equal(new[] { 0 }, record.Truncated);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void ReadRecords_stops_after_the_record_that_reaches_the_character_budget(CsvEncoding e)
    {
        // Field lengths per record: 5, 3, 2, 2.
        var stream = Stream("aaaa,b\nccc\ndd\nee\n", e);
        var format = Format(e);

        Assert.Equal(2, CsvFile.ReadRecords(stream, format, 0, int.MaxValue, maxChars: 8).Records.Count);
        Assert.Equal(3, CsvFile.ReadRecords(stream, format, 0, int.MaxValue, maxChars: 9).Records.Count);
        Assert.Single(CsvFile.ReadRecords(stream, format, 0, int.MaxValue, maxChars: 1).Records);
        Assert.Single(CsvFile.ReadRecords(stream, format, 0, int.MaxValue, maxChars: 0).Records);

        var page = CsvFile.ReadRecords(stream, format, 0, int.MaxValue, maxChars: 8);
        Assert.Equal(page.Records[^1].End, page.End);
        Assert.False(page.AtEnd);
        var next = CsvFile.ReadRecords(stream, format, page.End, int.MaxValue, maxChars: 100);
        Assert.Equal(new[] { new[] { "dd" }, new[] { "ee" } }, Fields(next));
        Assert.True(next.AtEnd);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Scan_stops_after_the_matching_record_that_reaches_the_character_budget(CsvEncoding e)
    {
        // Matching records 1, 3 and 4 have 11, 6 and 6 chars; the non-matching record 2 is not counted.
        var stream = Stream("a,match-xxxx\nbbbb,zzzzzzzzzzzzzzzzzzzz\nc,match\nd,match\n", e);
        var search = new CsvSearch("match", CsvSearchMode.Contains, true, null);
        var format = Format(e);

        var first = CsvFile.Scan(stream, format, 0, 1, search, int.MaxValue, maxChars: 12);
        Assert.Equal(new long[] { 1, 3 }, first.Matches.Select(m => m.RowNumber));
        Assert.Equal(4, first.ResumeRowNumber);
        Assert.False(first.AtEnd);

        var budget = CsvFile.Scan(stream, format, 0, 1, search, int.MaxValue, maxChars: 20);
        Assert.Equal(new long[] { 1, 3, 4 }, budget.Matches.Select(m => m.RowNumber));
        Assert.True(budget.AtEnd);

        var one = CsvFile.Scan(stream, format, 0, 1, search, int.MaxValue, maxChars: 0);
        Assert.Equal(new long[] { 1 }, one.Matches.Select(m => m.RowNumber));
        Assert.Equal(one.Matches[0].Record.End, one.ResumeOffset);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_line_of_40000_chars_is_cut_and_the_next_line_reads_on(CsvEncoding e)
    {
        string line = new string('x', 40_000);
        var lines = CsvFile.ReadLines(Stream(line + "\r\nnext\n", e), e, 0, 10);

        Assert.Equal(2, lines.Count);
        Assert.Equal(CsvFile.BomLength(e), lines[0].Start);
        Assert.Equal(Offset(e, line + "\r\n"), lines[0].End);
        Assert.Equal(new string('x', Max), lines[0].Text);
        Assert.True(lines[0].Truncated);
        Assert.Equal("next", lines[1].Text);
        Assert.False(lines[1].Truncated);
    }
}
