using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvPagingTests
{
    private const string Text = "id,name\r\n1,\"one, first\"\n2,two\r3,\"multi\r\nline\"\n4,four\r\n5,five\n6,\"six\"";

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Consecutive_pages_are_contiguous_and_match_one_big_read(CsvEncoding e)
    {
        var stream = Stream(Text, e);
        var format = Format(e);
        var whole = CsvFile.ReadRecords(stream, format, 0, int.MaxValue);

        var pages = new List<CsvPage>();
        long start = 0;
        CsvPage page;
        do
        {
            page = CsvFile.ReadRecords(stream, format, start, 2);
            pages.Add(page);
            Assert.Equal(page.Records.Count == 0 ? start : page.Records[^1].End, page.End);
            start = page.End;
        } while (!page.AtEnd);

        var paged = pages.SelectMany(p => p.Records).ToList();
        Assert.Equal(whole.Records.Select(Key), paged.Select(Key));
        Assert.Equal(CsvFile.BomLength(e), pages[0].Start);
        Assert.All(pages.SkipLast(1), p => Assert.False(p.AtEnd));
        Assert.Equal(4, pages.Count);
        Assert.Equal(stream.Length, pages[^1].End);
    }

    private static object Key(CsvRecord r) =>
        (r.Start, r.End, r.TerminatorLength, string.Join('\u0001', r.Fields), r.Error);

    [Fact]
    public void Page_at_end_of_file_is_empty_and_at_end()
    {
        var stream = Stream("a\n", CsvEncoding.Utf8);
        var page = CsvFile.ReadRecords(stream, Format(CsvEncoding.Utf8), 2, 2);
        Assert.Empty(page.Records);
        Assert.Equal(2, page.End);
        Assert.True(page.AtEnd);
    }

    [Fact]
    public void Header_only_file_without_trailing_newline_has_one_unterminated_record()
    {
        var page = ReadAll("a,b", CsvEncoding.Utf8);
        Assert.Single(page.Records);
        Assert.Equal(0, page.Records[0].TerminatorLength);
        Assert.True(page.AtEnd);
    }

    [Fact]
    public void Paging_past_a_malformed_record_resumes_on_the_next_record()
    {
        var stream = Stream("a\n\"bad\nc\nd\n", CsvEncoding.Utf8);
        var first = CsvFile.ReadRecords(stream, Format(CsvEncoding.Utf8), 0, 2);
        Assert.Equal("Unclosed quote", first.Records[1].Error);

        var next = CsvFile.ReadRecords(stream, Format(CsvEncoding.Utf8), first.End, 2);
        Assert.Equal(new[] { new[] { "c" }, new[] { "d" } }, Fields(next));
        Assert.True(next.AtEnd);
    }
}
