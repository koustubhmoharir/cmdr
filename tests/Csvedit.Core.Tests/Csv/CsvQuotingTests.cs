using Csvedit.Core.Csv;
using Shared.Core;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvQuotingTests
{
    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    private static CsvFormat Quoting(CsvEncoding e) => new(e, ',') { QuoteAll = true };

    private static CsvRecord[] Records(string text, CsvEncoding e) =>
        CsvFile.ReadRecords(Stream(text, e), Format(e), 0, int.MaxValue).Records.ToArray();

    private static CsvRecord[] Records(TempCsv file, CsvEncoding e) =>
        CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue).Records.ToArray();

    private static void Apply(TempCsv file, CsvFormat format, params CsvRangeEdit[] edits) =>
        CsvFile.ReplaceRanges(file.Path, format, edits, "\n");

    /// <summary>An edit that replaces the whole record with an EditedRow.</summary>
    private static CsvRangeEdit Replace(CsvRecord record, params string?[] fields) =>
        new(record.Start, record.End, new CsvOutputRow[] { new EditedRow(record, fields) });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_quoted_field_edited_to_a_plain_value_stays_quoted(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("\"a\",b\nz\n", e));
        var r = Records(file, e);

        Apply(file, Format(e), Replace(r[0], "plain", null));

        Assert.Equal("\"plain\",b\nz\n", Decode(file.ReadAll(), e));
    }

    [Fact]
    public void A_bare_field_edited_to_a_plain_value_stays_bare()
    {
        using var file = new TempCsv(Bytes("a,b\nz\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Format(CsvEncoding.Utf8), Replace(r[0], "plain", null));

        Assert.Equal("plain,b\nz\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void A_bare_field_edited_to_a_value_with_a_comma_gets_quotes()
    {
        using var file = new TempCsv(Bytes("a,b\nz\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Format(CsvEncoding.Utf8), Replace(r[0], "x,y", null));

        Assert.Equal("\"x,y\",b\nz\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void An_empty_quoted_field_edited_stays_quoted()
    {
        using var file = new TempCsv(Bytes("\"\",b\nz\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Format(CsvEncoding.Utf8), Replace(r[0], "v", null));

        Assert.Equal("\"v\",b\nz\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void A_quoted_field_edited_to_an_empty_value_stays_quoted()
    {
        using var file = new TempCsv(Bytes("\"a\",b\nz\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Format(CsvEncoding.Utf8), Replace(r[0], "", null));

        Assert.Equal("\"\",b\nz\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Replace_all_keeps_the_quotes_of_a_changed_quoted_field()
    {
        using var file = new TempCsv(Bytes("\"match\",match\nb,match\n", CsvEncoding.Utf8));
        var search = new CsvSearch(Pattern("match"), null);

        var result = CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, search, "X");

        // The quoted field stays quoted; the bare field stays bare; the unchanged record keeps its bytes.
        Assert.Equal("\"X\",X\nb,X\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(2, result.RowsChanged);
    }

    [Fact]
    public void Quote_all_quotes_an_inserted_row_and_its_empty_fields()
    {
        using var file = new TempCsv(Bytes("h,1\nz,2\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Quoting(CsvEncoding.Utf8),
            new CsvRangeEdit(r[0].End, r[0].End, new CsvOutputRow[] { new FieldsRow(new[] { "a", "b c", "" }) }));

        Assert.Equal("h,1\n\"a\",\"b c\",\"\"\nz,2\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Quote_all_keeps_the_empty_record_rule()
    {
        using var file = new TempCsv(Bytes("h\nz\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Quoting(CsvEncoding.Utf8),
            new CsvRangeEdit(r[0].Start, r[0].End, new CsvOutputRow[] { new FieldsRow(new[] { "" }) }),
            new CsvRangeEdit(r[1].Start, r[1].End, new CsvOutputRow[] { new FieldsRow(new[] { "", "" }) }));

        Assert.Equal("\"\"\n\"\",\"\"\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Quote_all_quotes_the_changed_fields_of_an_edited_row_and_copies_the_others()
    {
        using var file = new TempCsv(Bytes("a,b\nz,2\n", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, Quoting(CsvEncoding.Utf8), Replace(r[0], null, "9"));

        Assert.Equal("a,\"9\"\nz,2\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Quote_all_applies_to_replace_all_changes()
    {
        using var file = new TempCsv(Bytes("a,match\nb,c\n", CsvEncoding.Utf8));
        var search = new CsvSearch(Pattern("match"), null);

        CsvFile.ReplaceAll(file.Path, Quoting(CsvEncoding.Utf8), 0, search, "X");

        Assert.Equal("a,\"X\"\nb,c\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void FormatRecord_with_quote_all_quotes_every_field_and_keeps_the_empty_rule()
    {
        Assert.Equal("\"a\",\"b\"", CsvFile.FormatRecord(new[] { "a", "b" }, ',', quoteAll: true));
        Assert.Equal("\"a\",\"\"", CsvFile.FormatRecord(new[] { "a", "" }, ',', quoteAll: true));
        Assert.Equal("\"\"", CsvFile.FormatRecord(new[] { "" }, ',', quoteAll: true));
        Assert.Equal("\"\"", CsvFile.FormatRecord(Array.Empty<string>(), ',', quoteAll: true));
        Assert.Equal("a,b", CsvFile.FormatRecord(new[] { "a", "b" }, ',', quoteAll: false));
    }

    [Fact]
    public void Detect_quote_all_is_true_for_a_fully_quoted_sample_with_bare_empty_fields()
    {
        using var stream = Stream("\"a\",\"b\",\n\"c\",\"\"\n", CsvEncoding.Utf8);
        var sample = Records("\"a\",\"b\",\n\"c\",\"\"\n", CsvEncoding.Utf8);

        Assert.True(CsvFile.DetectQuoteAll(stream, Format(CsvEncoding.Utf8), sample));
    }

    [Fact]
    public void Detect_quote_all_is_false_when_one_non_empty_field_is_bare()
    {
        const string text = "\"a\",\"b\"\n\"c\",d\n";
        using var stream = Stream(text, CsvEncoding.Utf8);

        Assert.False(CsvFile.DetectQuoteAll(stream, Format(CsvEncoding.Utf8), Records(text, CsvEncoding.Utf8)));
    }

    [Fact]
    public void Detect_quote_all_is_false_for_an_all_empty_sample()
    {
        const string text = ",\n,\n";
        using var stream = Stream(text, CsvEncoding.Utf8);

        Assert.False(CsvFile.DetectQuoteAll(stream, Format(CsvEncoding.Utf8), Records(text, CsvEncoding.Utf8)));
    }

    [Fact]
    public void Detect_quote_all_is_false_for_a_sample_of_only_malformed_records()
    {
        using var stream = Stream("a,\"d\"\n", CsvEncoding.Utf8);
        var malformed = new CsvRecord(0, 2, 1, new[] { "a" }, "Unclosed quote") { Spans = new[] { new CsvFieldSpan(0, 1) } };

        Assert.False(CsvFile.DetectQuoteAll(stream, Format(CsvEncoding.Utf8), new[] { malformed }));
    }

    [Fact]
    public void Detect_quote_all_ignores_malformed_records()
    {
        // The malformed record's bare "a" would make the sample not fully quoted. It is ignored, and the quoted record decides.
        using var stream = Stream("a,\"d\"\n", CsvEncoding.Utf8);
        var malformed = new CsvRecord(0, 2, 1, new[] { "a" }, "Unclosed quote") { Spans = new[] { new CsvFieldSpan(0, 1) } };
        var quoted = CsvFile.ReadRecords(stream, Format(CsvEncoding.Utf8), 2, 1).Records;
        Assert.Single(quoted);

        Assert.True(CsvFile.DetectQuoteAll(stream, Format(CsvEncoding.Utf8), new[] { malformed, quoted[0] }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Detect_quote_all_reads_utf16_little_endian(bool fullyQuoted)
    {
        string text = fullyQuoted ? "\"a\",\"b\"\n\"c\",\"\"\n" : "\"a\",b\n";
        using var stream = Stream(text, CsvEncoding.Utf16LE);
        var format = Format(CsvEncoding.Utf16LE);

        Assert.Equal(fullyQuoted, CsvFile.DetectQuoteAll(stream, format, Records(text, CsvEncoding.Utf16LE)));
    }
}
