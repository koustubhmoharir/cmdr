using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Csv;

namespace Csvedit.Core.Tests.Document;

public class DataStartTests
{
    private static DataStart Find(byte[] bytes, CsvLayout layout)
    {
        using var stream = new MemoryStream(bytes);
        return DataStart.Find(stream, layout);
    }

    [Fact]
    public void NoSkipNoHeaderStartsAtTheFirstByte()
    {
        var layout = new CsvLayout(',', 0, false, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("a,b\n1,2\n"), layout);

        Assert.Equal(0, start.SkippedEnd);
        Assert.Null(start.Header);
        Assert.Equal(0, start.Offset);
    }

    [Fact]
    public void SkipTwoLinesWithHeaderStartsAfterTheHeader()
    {
        var layout = new CsvLayout(',', 2, true, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("# one\n# two\nid,name\n1,x\n"), layout);

        Assert.Equal(12, start.SkippedEnd);
        Assert.NotNull(start.Header);
        Assert.Equal(new[] { "id", "name" }, start.Header.Fields);
        Assert.Equal(12, start.Header.Start);
        Assert.Equal(20, start.Offset);
    }

    [Fact]
    public void SkipTwoLinesWithoutHeaderStartsAfterTheSkippedLines()
    {
        var layout = new CsvLayout(',', 2, false, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("# one\n# two\nid,name\n1,x\n"), layout);

        Assert.Equal(12, start.SkippedEnd);
        Assert.Null(start.Header);
        Assert.Equal(12, start.Offset);
    }

    [Fact]
    public void ByteOrderMarkIsSkippedWithAndWithoutHeader()
    {
        byte[] bytes = TestCsv.Bytes("id,name\n1,x\n", CsvEncoding.Utf8Bom);

        DataStart withHeader = Find(bytes, new CsvLayout(',', 0, true, CsvEncoding.Utf8Bom, "\n", false));
        DataStart withoutHeader = Find(bytes, new CsvLayout(',', 0, false, CsvEncoding.Utf8Bom, "\n", false));

        Assert.Equal(3, withHeader.SkippedEnd);
        Assert.Equal(new[] { "id", "name" }, withHeader.Header!.Fields);
        Assert.Equal(11, withHeader.Offset);
        Assert.Equal(3, withoutHeader.SkippedEnd);
        Assert.Null(withoutHeader.Header);
        Assert.Equal(3, withoutHeader.Offset);
    }

    [Fact]
    public void MoreSkippedLinesThanLinesSkipsEverything()
    {
        var layout = new CsvLayout(',', 5, true, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("one\ntwo\n"), layout);

        Assert.Equal(8, start.SkippedEnd);
        Assert.Null(start.Header);
        Assert.Equal(8, start.Offset);
    }

    [Fact]
    public void SkippingExactlyTheLinesLeavesNoHeader()
    {
        var layout = new CsvLayout(',', 2, true, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("one\ntwo\n"), layout);

        Assert.Equal(8, start.SkippedEnd);
        Assert.Null(start.Header);
        Assert.Equal(8, start.Offset);
    }

    [Fact]
    public void EmptyFileHasNoHeaderAndNoData()
    {
        var layout = new CsvLayout(',', 0, true, CsvEncoding.Utf8, "\n", false);

        DataStart start = Find([], layout);

        Assert.Equal(0, start.SkippedEnd);
        Assert.Null(start.Header);
        Assert.Equal(0, start.Offset);
    }

    [Fact]
    public void CarriageReturnOnlyLinesAreSkippedAndTheHeaderIsTheNextRecord()
    {
        var layout = new CsvLayout(',', 1, true, CsvEncoding.Utf8, "\r", false);

        DataStart start = Find(Encoding.UTF8.GetBytes("a\rb\rc\r"), layout);

        Assert.Equal(2, start.SkippedEnd);
        Assert.Equal(new[] { "b" }, start.Header!.Fields);
        Assert.Equal(4, start.Offset);
    }

    [Fact]
    public void Utf16LittleEndianCountsTwoBytesPerUnit()
    {
        var layout = new CsvLayout(',', 1, true, CsvEncoding.Utf16LE, "\r\n", false);
        byte[] bytes = TestCsv.Bytes("s\r\na,b\r\n1,2\r\n", CsvEncoding.Utf16LE);

        DataStart start = Find(bytes, layout);

        // The BOM (2 bytes) and "s\r\n" (6 bytes) are skipped; the header "a,b\r\n" is 10 bytes.
        Assert.Equal(8, start.SkippedEnd);
        Assert.Equal(new[] { "a", "b" }, start.Header!.Fields);
        Assert.Equal(8, start.Header.Start);
        Assert.Equal(18, start.Offset);
    }
}
