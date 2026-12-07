using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvReplaceTests
{
    private static CsvSaveResult Replace(TempCsv file, CsvEncoding e, CsvPage page, IReadOnlyList<CsvRowEdit> rows,
        string newline = "\n", char delimiter = ',') =>
        CsvFile.ReplaceRange(file.Path, Format(e, delimiter), page.Start, page.End, page.Records, rows, newline);

    private static CsvPage PageAll(TempCsv file, CsvEncoding e, char delimiter = ',') =>
        CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(e, delimiter), 0, int.MaxValue);

    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Keeping_every_row_leaves_the_file_byte_identical(CsvEncoding e)
    {
        var original = Bytes("h1,h2\r\n1,\"a\nb\"\n3,4\r5,6", e);
        using var file = new TempCsv(original);
        var page = PageAll(file, e);
        var rows = Enumerable.Range(0, page.Records.Count).Select(i => (CsvRowEdit)new KeepRow(i)).ToList();

        var result = Replace(file, e, page, rows, "\r\n");

        Assert.Equal(original, file.ReadAll());
        Assert.Equal(original.Length, result.NewEnd);
        Assert.Equal(0, result.Delta);
    }

    [Fact]
    public void Editing_one_row_changes_only_that_row()
    {
        using var file = new TempCsv(Bytes("h1,h2\r\n1,2\r\n3,4\n5,6\r\n", CsvEncoding.Utf8));
        var page = PageAll(file, CsvEncoding.Utf8);

        var result = Replace(file, CsvEncoding.Utf8, page,
            new CsvRowEdit[] { new KeepRow(0), new NewValues(new[] { "9", "8" }), new KeepRow(2), new KeepRow(3) });

        Assert.Equal("h1,h2\r\n9,8\n3,4\n5,6\r\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(result.NewEnd, file.ReadAll().Length);
    }

    [Fact]
    public void Inserting_and_deleting_rows()
    {
        using var file = new TempCsv(Bytes("h1,h2\r\n1,2\r\n3,4\n5,6\r\n", CsvEncoding.Utf8));
        var page = PageAll(file, CsvEncoding.Utf8);
        Replace(file, CsvEncoding.Utf8, page, new CsvRowEdit[]
        {
            new KeepRow(0), new KeepRow(1), new NewValues(new[] { "ins", "x" }), new KeepRow(2), new KeepRow(3),
        });
        Assert.Equal("h1,h2\r\n1,2\r\nins,x\n3,4\n5,6\r\n", Decode(file.ReadAll(), CsvEncoding.Utf8));

        page = PageAll(file, CsvEncoding.Utf8);
        Replace(file, CsvEncoding.Utf8, page, new CsvRowEdit[] { new KeepRow(0), new KeepRow(3), new KeepRow(4) });
        Assert.Equal("h1,h2\r\n3,4\n5,6\r\n", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Theory]
    [InlineData(new[] { "A", "B", "C" }, 2)]
    [InlineData(new[] { "Z" }, -2)]
    public void Resized_middle_page_is_followed_by_the_original_records(string[] replacement, int expectedDelta)
    {
        using var file = new TempCsv(Bytes("h\n1\n2\n3\n4\n5\n", CsvEncoding.Utf8));
        var page = CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(CsvEncoding.Utf8), 2, 2);
        Assert.Equal(6, page.End);

        var rows = replacement.Select(v => (CsvRowEdit)new NewValues(new[] { v })).ToList();
        var result = Replace(file, CsvEncoding.Utf8, page, rows);

        Assert.Equal(expectedDelta, result.Delta);
        Assert.Equal(page.End + result.Delta, result.NewEnd);
        var following = CsvFile.ReadRecords(new MemoryStream(file.ReadAll()), Format(CsvEncoding.Utf8), page.End + result.Delta, 2);
        Assert.Equal(new[] { new[] { "3" }, new[] { "4" } }, Fields(following));
    }

    [Fact]
    public void Keeping_a_file_without_trailing_terminator_adds_no_terminator()
    {
        using var file = new TempCsv(Bytes("h\n1,2", CsvEncoding.Utf8));
        var page = PageAll(file, CsvEncoding.Utf8);
        Replace(file, CsvEncoding.Utf8, page, new CsvRowEdit[] { new KeepRow(0), new KeepRow(1) });
        Assert.Equal("h\n1,2", Decode(file.ReadAll(), CsvEncoding.Utf8));
    }

    [Fact]
    public void Appending_after_a_file_without_trailing_terminator_terminates_the_old_last_row()
    {
        using var file = new TempCsv(Bytes("h\n1,2", CsvEncoding.Utf8));
        var page = PageAll(file, CsvEncoding.Utf8);
        var result = Replace(file, CsvEncoding.Utf8, page, new CsvRowEdit[] { new KeepRow(0), new KeepRow(1), new NewValues(new[] { "3", "4" }) });
        Assert.Equal("h\n1,2\n3,4", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(result.NewEnd, file.ReadAll().Length);
    }

    [Fact]
    public void Empty_range_at_end_of_header_only_file_without_newline_starts_a_new_line()
    {
        using var file = new TempCsv(Bytes("a,b", CsvEncoding.Utf8));
        var result = CsvFile.ReplaceRange(file.Path, Format(CsvEncoding.Utf8), 3, 3, Array.Empty<CsvRecord>(),
            new CsvRowEdit[] { new NewValues(new[] { "1", "2" }) }, "\r\n");

        Assert.Equal("a,b\r\n1,2", Decode(file.ReadAll(), CsvEncoding.Utf8));
        Assert.Equal(8, result.NewEnd);
        Assert.Equal(5, result.Delta);
    }

    [Fact]
    public void Tab_delimited_utf16_rows_are_written_in_the_file_encoding()
    {
        using var file = new TempCsv(Bytes("a\tb\n1\t2", CsvEncoding.Utf16BE));
        var page = PageAll(file, CsvEncoding.Utf16BE, '\t');
        Replace(file, CsvEncoding.Utf16BE, page,
            new CsvRowEdit[] { new KeepRow(0), new NewValues(new[] { "x\ty", "é" }) }, "\n", '\t');

        Assert.Equal("a\tb\n\"x\ty\"\té", Decode(file.ReadAll(), CsvEncoding.Utf16BE));
        Assert.Equal(Bytes("a\tb\n\"x\ty\"\té", CsvEncoding.Utf16BE), file.ReadAll());
    }

    [Fact]
    public void A_long_unterminated_quoted_value_at_end_of_file_is_kept_without_an_added_newline()
    {
        string text = "a,b\n\"" + new string('x', 1_100_000);
        var original = Bytes(text, CsvEncoding.Utf8);
        using var file = new TempCsv(original);
        var page = PageAll(file, CsvEncoding.Utf8);
        Assert.Equal("Quoted value too long", page.Records[1].Error);
        Assert.Equal(0, page.Records[1].TerminatorLength);
        Assert.Equal(original.Length, page.Records[1].End);

        var rows = Enumerable.Range(0, page.Records.Count).Select(i => (CsvRowEdit)new KeepRow(i)).ToList();
        Replace(file, CsvEncoding.Utf8, page, rows);

        Assert.Equal(original, file.ReadAll());
    }
}
