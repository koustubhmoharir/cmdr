using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Csv;

namespace Csvedit.Core.Tests.Document;

public class RecordIndexTests
{
    private static readonly CsvLayout HeaderLayout = new(',', 0, true, CsvEncoding.Utf8, "\n", false);

    /// <summary>Rows "r0000,v0000" with numbers from first.</summary>
    private static string Rows(int count, int first = 0) =>
        string.Concat(Enumerable.Range(first, count).Select(i => $"r{i:D4},v{i:D4}\n"));

    private static byte[] WithHeader(string body) => Encoding.UTF8.GetBytes("id,value\n" + body);

    private static DataStart StartOf(byte[] bytes, CsvLayout layout)
    {
        using var stream = new MemoryStream(bytes);
        return DataStart.Find(stream, layout);
    }

    /// <summary>The oracle: one full read of the data rows.</summary>
    private static CsvRecord[] FullRead(byte[] bytes, DataStart start, CsvFormat format)
    {
        using var stream = new MemoryStream(bytes);
        return CsvFile.ReadRecords(stream, format, start.Offset, int.MaxValue).Records.ToArray();
    }

    private static RecordIndex BuildSync(byte[] bytes, DataStart start, CsvFormat format)
    {
        using var stream = new MemoryStream(bytes);
        return RecordIndex.Build(stream, format, start);
    }

    /// <summary>Checks the pages against the oracle: contiguous rows and the record offsets of the full read.</summary>
    private static void AssertPagesMatchOracle(RecordIndex index, CsvRecord[] oracle)
    {
        Assert.Equal(oracle.Length, index.RowCount);
        int row = 0;
        foreach (IndexPage page in index.Pages)
        {
            Assert.Equal(row, page.FirstRow);
            Assert.True(page.Count > 0);
            Assert.Equal(oracle[row].Start, page.Offset);
            row += page.Count;
        }
        Assert.Equal(oracle.Length, row);
    }

    /// <summary>Checks every row read through the cache against the oracle.</summary>
    private static void AssertRowsMatchOracle(byte[] bytes, RecordIndex index, CsvRecord[] oracle)
    {
        var format = HeaderLayout.Format;
        using var source = new MemorySource(bytes);
        using var cache = new PageCache(source, format, index);
        for (int row = 0; row < oracle.Length; row++)
        {
            CsvRecord record = cache.Record(row);
            Assert.Equal(oracle[row].Start, record.Start);
            Assert.Equal(oracle[row].Fields, record.Fields);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(255, 1)]
    [InlineData(256, 1)]
    [InlineData(257, 2)]
    [InlineData(513, 3)]
    public void PagesCoverEveryRecordInOrder(int records, int expectedPages)
    {
        byte[] bytes = WithHeader(Rows(records));
        DataStart start = StartOf(bytes, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start, HeaderLayout.Format);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(expectedPages, index.Pages.Count);
        Assert.Equal(records, oracle.Length);
        AssertPagesMatchOracle(index, oracle);
        Assert.True(index.Complete);
        Assert.Null(index.Failure);
        AssertRowsMatchOracle(bytes, index, oracle);
    }

    [Fact]
    public void PagesHoldAtMostPageRecordsRecords()
    {
        byte[] bytes = WithHeader(Rows(513));
        DataStart start = StartOf(bytes, HeaderLayout);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(new[] { 256, 256, 1 }, index.Pages.Select(p => p.Count).ToArray());
        Assert.Equal(new[] { 0, 256, 512 }, index.Pages.Select(p => p.FirstRow).ToArray());
    }

    [Fact]
    public void QuotedFieldWithLineBreaksSpanningTheReadWindowIsIndexedWhole()
    {
        // The quoted record starts before the 64 KB read window and ends after it.
        string longValue = string.Concat(Enumerable.Repeat("line of text\n", 1500));
        string body = Rows(5000) + "x,\"" + longValue + "\"\n" + Rows(100, 5000);
        byte[] bytes = WithHeader(body);
        DataStart start = StartOf(bytes, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start, HeaderLayout.Format);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.True(oracle[5000].Start < 65_536 && oracle[5000].End > 65_536);
        Assert.Equal(longValue, oracle[5000].Fields[1]);
        Assert.Equal(5101, index.RowCount);
        AssertPagesMatchOracle(index, oracle);
        AssertRowsMatchOracle(bytes, index, oracle);
    }

    [Fact]
    public void PageEndsAfterTheRecordThatReachesPageChars()
    {
        // Each record has four 30,000-char values (under the 32,767 limit) and a 3-digit number: 120,003 chars.
        // Nine records reach 1,000,000 chars; 8 do not. 25 records give pages of 9, 9 and 7.
        string value = new('x', 30_000);
        string body = string.Concat(Enumerable.Range(0, 25).Select(i => $"{i:D3},{value},{value},{value},{value}\n"));
        byte[] bytes = WithHeader(body);
        DataStart start = StartOf(bytes, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start, HeaderLayout.Format);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(new[] { 9, 9, 7 }, index.Pages.Select(p => p.Count).ToArray());
        Assert.Equal(new[] { 0, 9, 18 }, index.Pages.Select(p => p.FirstRow).ToArray());
        AssertPagesMatchOracle(index, oracle);
        AssertRowsMatchOracle(bytes, index, oracle);
    }

    [Fact]
    public void MaxFieldCountIncludesHiddenFields()
    {
        // A record with 1,010 fields returns 1,000 and counts 10 hidden.
        string wide = string.Join(',', Enumerable.Range(0, 1010).Select(i => $"f{i}")) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes("a,b,c\n" + wide);
        DataStart start = StartOf(bytes, HeaderLayout);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(1010, index.MaxFieldCount);
    }

    [Fact]
    public void MaxFieldCountStartsFromAWideHeader()
    {
        // The header has 1,005 fields (1,000 returned, 5 hidden); the data is narrower.
        string header = string.Join(',', Enumerable.Range(0, 1005).Select(i => $"c{i}")) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(header + "1,2\n3,4\n");
        DataStart start = StartOf(bytes, HeaderLayout);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(1005, index.MaxFieldCount);
        Assert.Equal(2, index.RowCount);
    }

    [Fact]
    public void MaxFieldCountIsTheHeaderCountWithoutRows()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("a,b,c\n");
        DataStart start = StartOf(bytes, HeaderLayout);

        RecordIndex index = BuildSync(bytes, start, HeaderLayout.Format);

        Assert.Equal(3, index.MaxFieldCount);
        Assert.Equal(0, index.RowCount);
        Assert.True(index.Complete);
    }

    [Fact]
    public void HasMalformedIsSetByAMalformedRecord()
    {
        byte[] clean = WithHeader(Rows(3));
        byte[] malformed = WithHeader(Rows(3) + "1,\"open\n");
        DataStart cleanStart = StartOf(clean, HeaderLayout);
        DataStart malformedStart = StartOf(malformed, HeaderLayout);
        CsvRecord[] oracle = FullRead(malformed, malformedStart, HeaderLayout.Format);

        Assert.NotNull(oracle[^1].Error);
        Assert.False(BuildSync(clean, cleanStart, HeaderLayout.Format).HasMalformed);
        Assert.True(BuildSync(malformed, malformedStart, HeaderLayout.Format).HasMalformed);
    }

    [Fact]
    public async Task EmptyDataRegionGivesOneCompleteBatchWithNoPages()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("a,b\n");
        var queued = new List<Action>();
        using var source = new MemorySource(bytes);
        DataStart start = StartOf(bytes, HeaderLayout);
        var index = new RecordIndex(start);

        await RecordIndex.BuildAsync(source, HeaderLayout.Format, start, index, queued.Add, CancellationToken.None);

        Assert.Single(queued);
        queued[0]();
        Assert.Empty(index.Pages);
        Assert.True(index.Complete);
    }

    [Fact]
    public async Task BuildAsyncGivesTheSameIndexAsBuildAndPostsFirstPageFirstAndCompleteLast()
    {
        byte[] bytes = WithHeader(Rows(600));
        DataStart start = StartOf(bytes, HeaderLayout);
        var queued = new List<Action>();
        using var source = new MemorySource(bytes);
        var index = new RecordIndex(start);

        await RecordIndex.BuildAsync(source, HeaderLayout.Format, start, index, queued.Add, CancellationToken.None);

        // Nothing is applied until the UI thread runs the posted actions.
        Assert.Empty(index.Pages);
        Assert.True(queued.Count >= 2);

        queued[0]();
        Assert.Single(index.Pages);
        Assert.Equal(256, index.Pages[0].Count);
        Assert.False(index.Complete);

        for (int i = 1; i < queued.Count - 1; i++) queued[i]();
        Assert.False(index.Complete);

        queued[^1]();
        Assert.True(index.Complete);

        RecordIndex expected = BuildSync(bytes, start, HeaderLayout.Format);
        Assert.Equal(expected.Pages.ToArray(), index.Pages.ToArray());
        Assert.Equal(expected.RowCount, index.RowCount);
        Assert.Equal(expected.MaxFieldCount, index.MaxFieldCount);
        Assert.Equal(expected.HasMalformed, index.HasMalformed);
        Assert.Equal(600, index.RowCount);
        Assert.Null(index.Failure);
    }

    [Fact]
    public async Task CancelledBeforeStartPostsNothingAndTheTaskIsCancelled()
    {
        byte[] bytes = WithHeader(Rows(600));
        DataStart start = StartOf(bytes, HeaderLayout);
        var queued = new List<Action>();
        using var source = new MemorySource(bytes);
        var index = new RecordIndex(start);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Task task = RecordIndex.BuildAsync(source, HeaderLayout.Format, start, index, queued.Add, cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(task.IsCanceled);
        Assert.Empty(queued);
        Assert.Empty(index.Pages);
        Assert.False(index.Complete);
    }

    [Fact]
    public async Task AReadErrorMidScanIsPostedAsFailure()
    {
        // The file is 240 KB; reads fail from byte 100,000 on, after the first 64 KB window has been read.
        byte[] bytes = WithHeader(Rows(20_000));
        DataStart start = StartOf(bytes, HeaderLayout);
        var queued = new List<Action>();
        using var source = new FailingSource(bytes, failFrom: 100_000);
        var index = new RecordIndex(start);

        await RecordIndex.BuildAsync(source, HeaderLayout.Format, start, index, queued.Add, CancellationToken.None);

        Assert.Empty(index.Pages);
        foreach (Action action in queued) action();
        Assert.IsType<IOException>(index.Failure);
        Assert.False(index.Complete);
        Assert.True(index.RowCount > 0 && index.RowCount < 20_000);
    }

    [Fact]
    public void ASynchronousReadErrorIsRecordedAsFailure()
    {
        byte[] bytes = WithHeader(Rows(20_000));
        DataStart start = StartOf(bytes, HeaderLayout);
        using var stream = new FailingStream(bytes, failFrom: 100_000);

        RecordIndex index = RecordIndex.Build(stream, HeaderLayout.Format, start);

        Assert.IsType<IOException>(index.Failure);
        Assert.False(index.Complete);
    }

    /// <summary>A source whose streams throw an IOException from a given byte on, as a file that shrank would.</summary>
    private sealed class FailingSource(byte[] bytes, long failFrom) : IByteSource
    {
        public long Length => bytes.Length;

        public Stream OpenRead() => new FailingStream(bytes, failFrom);

        public void Dispose()
        {
        }
    }

    /// <summary>A read-only stream over bytes that throws IOException for reads starting at or after failFrom.</summary>
    private sealed class FailingStream(byte[] bytes, long failFrom) : Stream
    {
        private readonly MemoryStream _inner = new(bytes, writable: false);

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_inner.Position >= failFrom) throw new IOException("The file changed while it was read.");
            return _inner.Read(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
