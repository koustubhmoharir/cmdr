using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvRangeEditTests
{
    private static CsvFormat Utf8 => Format(CsvEncoding.Utf8);

    private static CsvRecord[] Records(TempCsv file, CsvEncoding e = CsvEncoding.Utf8) =>
        CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e), 0, int.MaxValue).Records.ToArray();

    private static CsvRangeEdit Edit(CsvRecord record, params CsvOutputRow[] rows) => new(record.Start, record.End, rows);

    private static CsvRangesResult Apply(TempCsv file, IReadOnlyList<CsvRangeEdit> edits, string newline = "\n") =>
        CsvFile.ReplaceRanges(file.Path, Utf8, edits, newline);

    [Fact]
    public void Single_record_edits_leave_the_other_bytes_identical()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        var result = Apply(file, new[]
        {
            Edit(r[1], new FieldsRow(new[] { "X" })),
            Edit(r[3], new FieldsRow(new[] { "X" })),
        });

        Assert.Equal("h\r\nX\nr2\r\nX\nr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { -1, -1 }, result.Deltas);
    }

    [Fact]
    public void Deleting_a_record()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        var result = Apply(file, new[] { Edit(r[1]) });

        Assert.Equal("h\r\nr2\r\nr3\rr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { -3 }, result.Deltas);
    }

    [Fact]
    public void Inserting_a_duplicate_of_a_record_after_it()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        var result = Apply(file, new[] { new CsvRangeEdit(r[1].End, r[1].End, new CsvOutputRow[] { new RawRow(r[1]) }) });

        Assert.Equal("h\r\nr1\nr1\nr2\r\nr3\rr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { 3 }, result.Deltas);
    }

    [Fact]
    public void Inserting_a_record_taken_from_elsewhere_in_the_file()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        Apply(file, new[] { new CsvRangeEdit(r[0].End, r[0].End, new CsvOutputRow[] { new RawRow(r[4]) }) });

        Assert.Equal("h\r\nr4\nr1\nr2\r\nr3\rr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Fields_rows_are_formatted_with_the_delimiter_and_newline()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        Apply(file, new[] { Edit(r[2], new FieldsRow(new[] { "a,b", "c" })) }, "\r\n");

        Assert.Equal("h\r\nr1\n\"a,b\",c\r\nr3\rr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Insertion_at_the_end_of_a_replaced_record_is_applied_in_order()
    {
        using var file = new TempCsv(Bytes("h\r\nr1\nr2\r\nr3\rr4\n", CsvEncoding.Utf8));
        var r = Records(file);

        var result = Apply(file, new[]
        {
            Edit(r[1], new FieldsRow(new[] { "X" })),
            new CsvRangeEdit(r[1].End, r[1].End, new CsvOutputRow[] { new FieldsRow(new[] { "Y" }) }),
        });

        Assert.Equal("h\r\nX\nY\nr2\r\nr3\rr4\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { -1, 2 }, result.Deltas);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Replacing_the_unterminated_last_record_writes_no_terminator(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("h\nr1\nr2", e));
        var r = Records(file, e);

        var result = ReplaceRanges(file, e, new[] { Edit(r[2], new FieldsRow(new[] { "X" })) });

        int unit = e is CsvEncoding.Utf16LE or CsvEncoding.Utf16BE ? 2 : 1;
        Assert.Equal("h\nr1\nX", Decode(file.ReadAll(), e));
        Assert.Equal(new long[] { -unit }, result.Deltas);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Deleting_the_unterminated_last_record(CsvEncoding e)
    {
        using var file = new TempCsv(Bytes("h\nr1\nr2", e));
        var r = Records(file, e);

        var result = ReplaceRanges(file, e, new[] { Edit(r[2]) });

        int unit = e is CsvEncoding.Utf16LE or CsvEncoding.Utf16BE ? 2 : 1;
        Assert.Equal("h\nr1\n", Decode(file.ReadAll(), e));
        Assert.Equal(new long[] { -2 * unit }, result.Deltas);
    }

    [Fact]
    public void Inserting_after_the_unterminated_last_record_starts_a_new_line()
    {
        using var file = new TempCsv(Bytes("h\nr1\nr2", CsvEncoding.Utf8));

        var result = Apply(file, new[] { new CsvRangeEdit(7, 7, new CsvOutputRow[] { new FieldsRow(new[] { "Z" }) }) });

        Assert.Equal("h\nr1\nr2\nZ", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { 2 }, result.Deltas);
    }

    [Fact]
    public void Deleting_the_last_record_and_inserting_after_it_adds_no_blank_line()
    {
        using var file = new TempCsv(Bytes("h\nr1\nr2", CsvEncoding.Utf8));
        var r = Records(file);

        Apply(file, new CsvRangeEdit[]
        {
            Edit(r[2]),
            new CsvRangeEdit(r[2].End, r[2].End, new CsvOutputRow[] { new FieldsRow(new[] { "Z" }) }),
        });

        Assert.Equal("h\nr1\nZ", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Duplicating_the_unterminated_last_record_after_itself()
    {
        using var file = new TempCsv(Bytes("h\nr1\nr2", CsvEncoding.Utf8));
        var r = Records(file);

        var result = Apply(file, new[] { new CsvRangeEdit(r[2].End, r[2].End, new CsvOutputRow[] { new RawRow(r[2]) }) });

        Assert.Equal("h\nr1\nr2\nr2", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { 3 }, result.Deltas);
    }

    [Fact]
    public void Keeping_every_record_of_a_file_without_terminator_leaves_it_identical()
    {
        var original = Bytes("h\nr1\nr2", CsvEncoding.Utf8);
        using var file = new TempCsv(original);
        var r = Records(file);

        Apply(file, r.Select(rec => Edit(rec, new RawRow(rec))).ToList());

        Assert.Equal(original, file.ReadAll());
    }

    [Fact]
    public void Unsorted_or_overlapping_edits_are_rejected_and_the_file_is_unchanged()
    {
        var original = Bytes("h\nr1\nr2\n", CsvEncoding.Utf8);
        using var file = new TempCsv(original);
        var r = Records(file);
        var unsorted = new[] { Edit(r[2]), Edit(r[1]) };
        var overlapping = new[] { new CsvRangeEdit(2, 5, Array.Empty<CsvOutputRow>()), new CsvRangeEdit(4, 7, Array.Empty<CsvOutputRow>()) };
        var outside = new[] { new CsvRangeEdit(2, 999, Array.Empty<CsvOutputRow>()) };
        var foreignRow = new[] { new CsvRangeEdit(2, 5, new CsvOutputRow[] { new RawRow(new CsvRecord(0, 999, 0, Array.Empty<string>(), null)) }) };

        foreach (var edits in new[] { unsorted, overlapping, outside, foreignRow })
            Assert.Throws<ArgumentException>(() => Apply(file, edits));

        Assert.Equal(original, file.ReadAll());
    }

    [Fact]
    public void Shift_offset_moves_offsets_after_the_edits_they_follow()
    {
        // Original: "h\n" [0,2), "r1\n" [2,5), "r2\n" [5,8), "r3\n" [8,11).
        using var file = new TempCsv(Bytes("h\nr1\nr2\nr3\n", CsvEncoding.Utf8));
        var r = Records(file);
        var edits = new[]
        {
            Edit(r[1], new FieldsRow(new[] { "LONG" })),          // "LONG\n" replaces "r1\n": +2
            new CsvRangeEdit(8, 8, new CsvOutputRow[] { new FieldsRow(new[] { "ins" }) }),   // insertion: +4
            new CsvRangeEdit(8, 11, Array.Empty<CsvOutputRow>()), // deletion of "r3\n": -3
        };
        var result = Apply(file, edits);

        Assert.Equal("h\nLONG\nr2\nins\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(new long[] { 2, 4, -3 }, result.Deltas);
        Assert.Equal(0, CsvFile.ShiftOffset(0, edits, result));
        Assert.Equal(1, CsvFile.ShiftOffset(1, edits, result));
        Assert.Equal(7, CsvFile.ShiftOffset(5, edits, result));   // after the replaced record, before "r2"
        Assert.Equal(9, CsvFile.ShiftOffset(7, edits, result));   // between edits
        Assert.Equal(14, CsvFile.ShiftOffset(8, edits, result));  // at the insertion point: counts as before it
        Assert.Equal(14, CsvFile.ShiftOffset(11, edits, result)); // at the end of the file
    }

    private static CsvRangesResult ReplaceRanges(TempCsv file, CsvEncoding e, IReadOnlyList<CsvRangeEdit> edits) =>
        CsvFile.ReplaceRanges(file.Path, Format(e), edits, "\n");
}
