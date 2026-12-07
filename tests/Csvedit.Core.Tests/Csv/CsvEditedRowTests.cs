using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvEditedRowTests
{
    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    private static CsvRecord[] Records(TempCsv file, CsvEncoding e) =>
        CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue).Records.ToArray();

    private static void Apply(TempCsv file, CsvEncoding e, params CsvRangeEdit[] edits) =>
        CsvFile.ReplaceRanges(file.Path, Format(e), edits, "\n");

    /// <summary>An edit that replaces the whole record with an EditedRow.</summary>
    private static CsvRangeEdit Replace(CsvRecord record, params string?[] fields) =>
        new(record.Start, record.End, new CsvOutputRow[] { new EditedRow(record, fields) });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void An_unchanged_quoted_field_keeps_its_bytes_while_another_field_is_edited(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("h\n\"A \"\"q\"\"\",x\nz\n", e));
        var r = Records(file, e);

        Apply(file, e, Replace(r[1], null, "y"));

        Assert.Equal("h\n\"A \"\"q\"\"\",y\nz\n", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void An_edited_field_that_needs_quotes_is_quoted(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a,b\nz\n", e));
        var r = Records(file, e);

        Apply(file, e, Replace(r[0], "a\"b,c", null));

        Assert.Equal("\"a\"\"b,c\",b\nz\n", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_truncated_value_is_kept_byte_for_byte_while_another_field_is_edited(CsvEncoding e)
    {
        string longValue = new string('x', 40_000);
        using var file = new TempCsv(Bytes("h\n" + longValue + ",x\nz\n", e));
        var r = Records(file, e);
        Assert.Equal(new[] { 0 }, r[1].Truncated);

        Apply(file, e, Replace(r[1], null, "y"));

        Assert.Equal("h\n" + longValue + ",y\nz\n", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Hidden_fields_of_a_150_field_record_are_copied_raw(CsvEncoding e)
    {
        var raw = Enumerable.Range(0, 150).Select(i => i == 120 ? "\"hid\r\nden,x\"" : "v" + i).ToArray();
        using var file = new TempCsv(Bytes(string.Join(",", raw) + "\n", e));
        var r = Records(file, e);
        var fields = new string?[CsvLimits.MaxFields];
        fields[3] = "new";

        Apply(file, e, Replace(r[0], fields));

        raw[3] = "new";
        Assert.Equal(string.Join(",", raw) + "\n", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_malformed_record_fixed_by_editing_its_bad_field_reads_back_well_formed(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a,\"b\nc,d\n", e));
        var r = Records(file, e);
        Assert.Equal("Unclosed quote", r[0].Error);

        Apply(file, e, Replace(r[0], null, "b"));

        var page = CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue);
        Assert.Equal(new[] { new[] { "a", "b" }, new[] { "c", "d" } }, Fields(page));
        Assert.All(page.Records, record => Assert.Null(record.Error));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_modified_copy_inserted_after_another_record(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a,1\nb,2\n", e));
        var r = Records(file, e);

        Apply(file, e, new CsvRangeEdit(r[0].End, r[0].End, new CsvOutputRow[] { new EditedRow(r[0], new string?[] { null, "9" }) }));

        Assert.Equal("a,1\na,9\nb,2\n", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Invalid_edited_rows_throw_and_leave_the_file_unchanged(CsvEncoding e)
    {
        string longValue = new string('x', 40_000);
        string wide = string.Join(",", Enumerable.Range(0, 150).Select(i => "v" + i));
        byte[] original = Bytes("a,b\n" + longValue + ",c\n" + wide + "\n", e);
        using var file = new TempCsv(original);
        var r = Records(file, e);
        const long beyondFile = 10_000_000;
        var outside = new CsvRecord(0, beyondFile, 0, new[] { "a" }, null) { Spans = new[] { new CsvFieldSpan(0, beyondFile) } };

        var invalid = new[]
        {
            Replace(r[0], null, null, null),                 // a field the original does not have
            Replace(r[1], "x", null),                        // a value for a truncated field
            Replace(r[2], new string?[CsvLimits.MaxFields - 1]), // hidden fields with another field count
            new CsvRangeEdit(r[0].Start, r[0].End, new CsvOutputRow[] { new EditedRow(outside, new string?[] { null }) }),
        };
        foreach (var edit in invalid)
            Assert.Throws<ArgumentException>(() => Apply(file, e, edit));

        Assert.Equal(original, file.ReadAll());
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void The_last_row_of_an_unterminated_file_stays_unterminated(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("h,1\na,1\nb,2", e));
        var r = Records(file, e);

        Apply(file, e, Replace(r[2], null, "9"));

        Assert.Equal("h,1\na,1\nb,9", Decode(file.ReadAll(), e));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_row_with_one_empty_field_is_written_as_two_quotes(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a\nb", e));
        var r = Records(file, e);

        Apply(file, e, new CsvRangeEdit(r[1].Start, r[1].End, new CsvOutputRow[] { new FieldsRow(new[] { "" }) }));

        Assert.Equal("a\n\"\"", Decode(file.ReadAll(), e));
        Assert.Equal(new[] { new[] { "a" }, new[] { "" } }, Fields(CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue)));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_row_with_no_fields_is_written_as_two_quotes(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a\nb", e));
        var r = Records(file, e);

        Apply(file, e, new CsvRangeEdit(r[1].Start, r[1].End, new CsvOutputRow[] { new FieldsRow(Array.Empty<string>()) }));

        Assert.Equal("a\n\"\"", Decode(file.ReadAll(), e));
        Assert.Equal(new[] { new[] { "a" }, new[] { "" } }, Fields(CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue)));
    }

    [Fact]
    public void An_edited_row_with_one_empty_field_is_written_as_two_quotes()
    {
        using var file = new TempCsv(Bytes("a\nb", CsvEncoding.Utf8));
        var r = Records(file, CsvEncoding.Utf8);

        Apply(file, CsvEncoding.Utf8, Replace(r[1], ""));

        Assert.Equal("a\n\"\"", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void FormatRecord_writes_no_text_rows_as_two_quotes()
    {
        Assert.Equal("\"\"", CsvFile.FormatRecord(Array.Empty<string>(), ','));
        Assert.Equal("\"\"", CsvFile.FormatRecord(new[] { "" }, ','));
        Assert.Equal(",", CsvFile.FormatRecord(new[] { "", "" }, ','));
        Assert.Equal("a", CsvFile.FormatRecord(new[] { "a" }, ','));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void A_bare_CR_before_an_LF_record_does_not_merge_with_it(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("a\rb\n\n", e));
        var r = Records(file, e);
        Assert.Equal(3, r.Length);

        Apply(file, e, new CsvRangeEdit(r[1].Start, r[1].End, Array.Empty<CsvOutputRow>()));

        Assert.Equal("a\r\n\n", Decode(file.ReadAll(), e));
        Assert.Equal(new[] { new[] { "a" }, new[] { "" } }, Fields(CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue)));
    }
}
