using System.Text;
using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvScanTests
{
    // Records 2, 4 (two physical lines), 5, 7, 8 and 11 contain "match"; the last one has no terminator.
    private const string Text =
        "id,name\r\n1,match\n2,no\r3,\"multi\r\nmatch line\"\n4,match\r\n5,five\n6,\"match\"\n7,match\n8,\"x\ny\"\n9,ok\r\n10,match";

    private static readonly long[] MatchRows = { 2, 4, 5, 7, 8, 11 };

    private static CsvSearch Match() => new("match", CsvSearchMode.Contains, true, null);

    public static IEnumerable<object[]> Encodings =>
        Enum.GetValues<CsvEncoding>().Select(e => new object[] { e });

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Batches_of_two_resume_where_the_previous_batch_stopped(CsvEncoding e)
    {
        var stream = Stream(Text, e);
        var format = Format(e);
        var whole = CsvFile.Scan(stream, format, 0, 1, Match(), int.MaxValue);

        var batches = new List<CsvScanResult>();
        long offset = 0, row = 1;
        CsvScanResult batch;
        do
        {
            batch = CsvFile.Scan(stream, format, offset, row, Match(), 2);
            Assert.True(batch.Matches.Count <= 2);
            batches.Add(batch);
            offset = batch.ResumeOffset;
            row = batch.ResumeRowNumber;
        } while (!batch.AtEnd);

        Assert.Equal(3, batches.Count);
        var paged = batches.SelectMany(b => b.Matches).ToList();
        Assert.Equal(whole.Matches.Select(m => (m.Record.Start, m.RowNumber)), paged.Select(m => (m.Record.Start, m.RowNumber)));
        Assert.Equal(MatchRows, paged.Select(m => m.RowNumber));
    }

    [Fact]
    public void Row_numbers_count_multi_line_records_once()
    {
        var result = CsvFile.Scan(Stream(Text, CsvEncoding.Utf8), Format(CsvEncoding.Utf8), 0, 1, Match(), int.MaxValue);
        Assert.Equal(MatchRows, result.Matches.Select(m => m.RowNumber));
        var multiLine = result.Matches.Single(m => m.RowNumber == 4).Record;
        Assert.Equal(2, multiLine.Fields[1].Split('\n').Length);
    }

    [Fact]
    public void Scan_from_the_middle_uses_the_given_row_number()
    {
        long start = Offset(CsvEncoding.Utf8, "id,name\r\n1,match\n2,no\r");
        var result = CsvFile.Scan(Stream(Text, CsvEncoding.Utf8), Format(CsvEncoding.Utf8), start, 40, Match(), 1);
        Assert.Equal(new long[] { 40 }, result.Matches.Select(m => m.RowNumber));
    }

    [Fact]
    public void Scan_stops_after_the_last_wanted_match_and_resumes_at_its_end()
    {
        var stream = Stream(Text, CsvEncoding.Utf8);
        var result = CsvFile.Scan(stream, Format(CsvEncoding.Utf8), 0, 1, Match(), 5);

        Assert.Equal(MatchRows[..5], result.Matches.Select(m => m.RowNumber));
        Assert.Equal(result.Matches[^1].Record.End, result.ResumeOffset);
        Assert.Equal(9, result.ResumeRowNumber);
        Assert.False(result.AtEnd);
    }

    [Fact]
    public void Last_match_at_end_of_file_reports_at_end()
    {
        var stream = Stream(Text, CsvEncoding.Utf8);
        var result = CsvFile.Scan(stream, Format(CsvEncoding.Utf8), 0, 1, Match(), 6);

        Assert.True(result.AtEnd);
        Assert.Equal(stream.Length, result.ResumeOffset);
        Assert.Equal(12, result.ResumeRowNumber);
    }

    [Fact]
    public void Scan_without_matches_reads_to_the_end()
    {
        var stream = Stream(Text, CsvEncoding.Utf8);
        var result = CsvFile.Scan(stream, Format(CsvEncoding.Utf8), 0, 1,
            new CsvSearch("zzz", CsvSearchMode.Contains, true, null), 3);

        Assert.Empty(result.Matches);
        Assert.True(result.AtEnd);
        Assert.Equal(stream.Length, result.ResumeOffset);
        Assert.Equal(12, result.ResumeRowNumber);
    }

    [Fact]
    public void Malformed_record_can_match_on_its_naive_fields()
    {
        var stream = Stream("a\n\"bad,match\nc\n", CsvEncoding.Utf8);
        var result = CsvFile.Scan(stream, Format(CsvEncoding.Utf8), 0, 1, Match(), 5);

        var match = Assert.Single(result.Matches);
        Assert.Equal(2, match.RowNumber);
        Assert.Equal("Unclosed quote", match.Record.Error);
        Assert.Equal(new[] { "\"bad", "match" }, match.Record.Fields);
    }

    [Fact]
    public void Scan_of_a_pre_cancelled_token_throws()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            CsvFile.Scan(Stream(Text, CsvEncoding.Utf8), Format(CsvEncoding.Utf8), 0, 1, Match(), 1, cancellation: cancelled.Token));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public void Count_equals_the_number_of_matches_of_a_full_scan(CsvEncoding e)
    {
        var stream = Stream(Text, e);
        var format = Format(e);
        int full = CsvFile.Scan(stream, format, 0, 1, Match(), int.MaxValue).Matches.Count;

        Assert.Equal(6, full);
        Assert.Equal(full, CsvFile.Count(stream, format, 0, Match()));
        long fromMiddle = Offset(e, "id,name\r\n1,match\n2,no\r3,\"multi\r\nmatch line\"\n4,match\r\n5,five\n");
        Assert.Equal(3, CsvFile.Count(stream, format, fromMiddle, Match()));
    }

    [Fact]
    public void Count_of_a_pre_cancelled_token_throws()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            CsvFile.Count(Stream(Text, CsvEncoding.Utf8), Format(CsvEncoding.Utf8), 0, Match(), cancelled.Token));
    }

    [Fact]
    public void Count_handles_a_utf16_file_with_non_ascii_text()
    {
        var stream = Stream("id,v\n1,é match\n2,ü\n3,match\n", CsvEncoding.Utf16LE);
        var search = new CsvSearch("é", CsvSearchMode.Contains, true, new[] { 1 });
        Assert.Equal(1, CsvFile.Count(stream, Format(CsvEncoding.Utf16LE), 0, search));
    }
}
