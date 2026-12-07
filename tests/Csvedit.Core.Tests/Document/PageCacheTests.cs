using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Csv;

namespace Csvedit.Core.Tests.Document;

public class PageCacheTests
{
    private static readonly CsvLayout HeaderLayout = new(',', 0, true, CsvEncoding.Utf8, "\n", false);

    /// <summary>Rows "r0000,v0000" with numbers from zero: 10 field characters each.</summary>
    private static byte[] FileOf(int records) =>
        Encoding.UTF8.GetBytes("id,value\n" + string.Concat(Enumerable.Range(0, records).Select(i => $"r{i:D4},v{i:D4}\n")));

    private static CsvRecord[] FullRead(byte[] bytes, DataStart start)
    {
        using var stream = new MemoryStream(bytes);
        return CsvFile.ReadRecords(stream, HeaderLayout.Format, start.Offset, int.MaxValue).Records.ToArray();
    }

    [Fact]
    public void RecordOfEveryRowEqualsTheFullRead()
    {
        byte[] bytes = FileOf(1000);
        DataStart start;
        using (var stream = new MemoryStream(bytes)) start = DataStart.Find(stream, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start);
        using var source = new MemorySource(bytes);
        using var stream2 = new MemoryStream(bytes);
        RecordIndex index = RecordIndex.Build(stream2, HeaderLayout.Format, start);
        using var cache = new PageCache(source, HeaderLayout.Format, index);

        Assert.Equal(1000, index.RowCount);
        for (int row = 0; row < 1000; row++)
        {
            CsvRecord record = cache.Record(row);
            Assert.Equal(oracle[row].Start, record.Start);
            Assert.Equal(oracle[row].Fields, record.Fields);
        }
    }

    [Fact]
    public void SmallBudgetHoldsOnlyRecentPagesAndRereadsEvictedOnes()
    {
        // Pages: 256, 256, 256 and 232 records, of 2,560, 2,560, 2,560 and 2,320 field characters.
        byte[] bytes = FileOf(1000);
        DataStart start;
        using (var stream = new MemoryStream(bytes)) start = DataStart.Find(stream, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start);
        using var stream2 = new MemoryStream(bytes);
        RecordIndex index = RecordIndex.Build(stream2, HeaderLayout.Format, start);
        using var source = new MemorySource(bytes);
        using var cache = new PageCache(source, HeaderLayout.Format, index, budgetChars: 5_120);

        cache.Page(0);
        cache.Page(1);
        Assert.Equal(5_120, cache.HeldChars);

        // Page 0 is evicted when page 2 is read: pages 1 and 2 are held.
        cache.Page(2);
        Assert.Equal(5_120, cache.HeldChars);

        // Touching page 1 makes page 2 the least recently used; reading page 3 evicts page 2.
        cache.Page(1);
        cache.Page(3);
        Assert.Equal(2_560 + 2_320, cache.HeldChars);

        // Page 0 was evicted; reading it again gives the same records and evicts page 1.
        Assert.Equal(oracle[0].Fields, cache.Record(0).Fields);
        Assert.Equal(2_560 + 2_320, cache.HeldChars);

        for (int row = 0; row < oracle.Length; row++)
        {
            Assert.Equal(oracle[row].Fields, cache.Record(row).Fields);
            Assert.True(cache.HeldChars <= 5_120);
        }
    }

    [Fact]
    public void ClearDropsThePagesAndTheyAreReadAgain()
    {
        byte[] bytes = FileOf(300);
        DataStart start;
        using (var stream = new MemoryStream(bytes)) start = DataStart.Find(stream, HeaderLayout);
        CsvRecord[] oracle = FullRead(bytes, start);
        using var stream2 = new MemoryStream(bytes);
        RecordIndex index = RecordIndex.Build(stream2, HeaderLayout.Format, start);
        using var source = new MemorySource(bytes);
        using var cache = new PageCache(source, HeaderLayout.Format, index);

        cache.Page(0);
        Assert.Equal(2_560, cache.HeldChars);
        cache.Clear();
        Assert.Equal(0, cache.HeldChars);
        Assert.Equal(oracle[10].Fields, cache.Record(10).Fields);
        Assert.Equal(2_560, cache.HeldChars);
    }

    [Fact]
    public void PageRereadAfterTheFileWasTruncatedThrowsIOException()
    {
        using var temp = new TempCsv(FileOf(1000));
        var source = new FileSource(temp.Path);
        RecordIndex index;
        DataStart start;
        using (Stream stream = source.OpenRead())
        {
            start = DataStart.Find(stream, HeaderLayout);
            index = RecordIndex.Build(stream, HeaderLayout.Format, start);
        }
        Assert.Equal(1000, index.RowCount);
        using var cache = new PageCache(source, HeaderLayout.Format, index);

        // Keep the header and a few bytes of the first record: page 0 can no longer be read in full.
        File.WriteAllBytes(temp.Path, Encoding.UTF8.GetBytes("id,value\nr0000,v0000\n"));

        Assert.Throws<IOException>(() => cache.Page(0));
        Assert.Throws<IOException>(() => cache.Record(999));
    }
}
