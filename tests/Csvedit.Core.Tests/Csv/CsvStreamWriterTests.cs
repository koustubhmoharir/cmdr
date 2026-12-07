using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvStreamWriterTests
{
    private sealed record WriterCase(string Name, CsvEncoding Encoding, string Text, string Newline,
        Func<IReadOnlyList<CsvRecord>, long, CsvRangeEdit[]> Edits, CsvReadLimits? Limits = null);

    private static readonly WriterCase[] Cases =
    [
        new("utf-8 CRLF, edit in the middle", CsvEncoding.Utf8, "a,b\r\nc,d\r\ne,f\r\n", "\r\n",
            (r, _) => [Edit(r[1], new FieldsRow(["x", "y, z"]))]),
        new("utf-8 BOM, LF, edit the first record", CsvEncoding.Utf8Bom, "a,b\nc,d\n", "\n",
            (r, _) => [Edit(r[0], new FieldsRow(["1", "2"]))]),
        new("utf-16 LE, CRLF, edit the last record", CsvEncoding.Utf16LE, "a,b\r\nc,d\r\n", "\r\n",
            (r, _) => [Edit(r[r.Count - 1], new FieldsRow(["z", "q"]))]),
        new("utf-16 BE, lone CR, keep one record and replace the next", CsvEncoding.Utf16BE, "a,b\rc,d\re,f\r", "\r",
            (r, _) => [Edit(r[0], new RawRow(r[0])), Edit(r[1], new FieldsRow(["c", "D"]))]),
        new("utf-8, no final terminator, edited row", CsvEncoding.Utf8, "a,b\r\nc,d", "\r\n",
            (r, _) => [Edit(r[1], new EditedRow(r[1], ["c", "D"]))]),
        new("utf-16 LE, no final terminator, two rows for the last record", CsvEncoding.Utf16LE, "a,b\nc,d", "\n",
            (r, _) => [Edit(r[1], new FieldsRow(["x"]), new FieldsRow(["y"]))]),
        new("utf-8, insertion before the second record", CsvEncoding.Utf8, "a,b\nc,d\n", "\n",
            (r, _) => [Insert(r[1].Start, new FieldsRow(["new", "row"]))]),
        new("utf-8, deletion of the middle record", CsvEncoding.Utf8, "a,b\r\nc,d\r\ne,f\r\n", "\r\n",
            (r, _) => [Delete(r[1])]),
        new("utf-8 BOM, insertion at the end of a file without a terminator", CsvEncoding.Utf8Bom, "a,b\r\nc,d", "\r\n",
            (_, length) => [Insert(length, new FieldsRow(["e", "f"]))]),
        new("utf-8, hidden fields in two edited rows", CsvEncoding.Utf8, "a,b,c,d\nx,y,z,w\n", "\n",
            (r, _) => [Edit(r[0], new EditedRow(r[0], ["A", null])), Edit(r[1], new EditedRow(r[1], [null, "Y"]))],
            new CsvReadLimits(CsvLimits.MaxFieldChars, 2, CsvLimits.MaxQuotedUnits)),
        new("utf-16 BE, CRLF, hidden fields of a one-field edit", CsvEncoding.Utf16BE, "a,b,c\r\nd,e,f\r\n", "\r\n",
            (r, _) => [Edit(r[0], new EditedRow(r[0], ["Q"]))],
            new CsvReadLimits(CsvLimits.MaxFieldChars, 1, CsvLimits.MaxQuotedUnits)),
        new("utf-8 BOM, CR, a deletion and a replacement", CsvEncoding.Utf8Bom, "a,b\rc,d\re,f\r", "\r",
            (r, _) => [Delete(r[0]), Edit(r[2], new FieldsRow(["g", "h"]))]),
        new("utf-8, a CR that ends the output before an LF", CsvEncoding.Utf8, "a\r\nc\n", "\r",
            (_, _) => [new CsvRangeEdit(0, 2, [new FieldsRow(["x"])])]),
        new("utf-8, insertion into an empty file", CsvEncoding.Utf8, "", "\r\n",
            (_, _) => [Insert(0, new FieldsRow(["a"]))]),
    ];

    public static IEnumerable<object[]> CaseNames => Cases.Select(c => new object[] { c.Name });

    private static CsvRangeEdit Edit(CsvRecord record, params CsvOutputRow[] rows) => new(record.Start, record.End, rows);

    private static CsvRangeEdit Insert(long at, params CsvOutputRow[] rows) => new(at, at, rows);

    private static CsvRangeEdit Delete(CsvRecord record) => new(record.Start, record.End, []);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_stream_writer_gives_the_bytes_and_deltas_of_the_path_writer(string name)
    {
        var c = Cases.Single(x => x.Name == name);
        byte[] original = Bytes(c.Text, c.Encoding);
        var format = Format(c.Encoding) with { Limits = c.Limits ?? CsvReadLimits.Default };
        var records = CsvFile.ReadRecords(new MemoryStream(original), format, 0, int.MaxValue).Records;
        var edits = c.Edits(records, original.Length);

        using var file = new TempCsv(original);
        var pathDeltas = CsvFile.ReplaceRanges(file.Path, format, edits, c.Newline).Deltas;
        byte[] fromPath = file.ReadAll();

        using var source = new MemoryStream(original);
        using var target = new MemoryStream();
        var streamDeltas = CsvFile.ReplaceRanges(source, target, format, edits, c.Newline).Deltas;

        Assert.NotEqual(original, fromPath);
        Assert.Equal(fromPath, target.ToArray());
        Assert.Equal(pathDeltas, streamDeltas);
    }

    [Fact]
    public void ReplaceRanges_writes_to_a_write_only_non_seekable_target()
    {
        const string text = "a,b\r\nc,d\r\ne,f\r\n";
        byte[] original = Bytes(text, CsvEncoding.Utf8);
        var format = Format(CsvEncoding.Utf8);
        var edits = new[] { new CsvRangeEdit(Offset(CsvEncoding.Utf8, "a,b\r\n"), Offset(CsvEncoding.Utf8, "a,b\r\nc,d\r\n"), [new FieldsRow(["x", "y, z"])]) };
        using var source = new MemoryStream(original);
        var target = new WriteOnlyStream();

        var result = CsvFile.ReplaceRanges(source, target, format, edits, "\r\n");

        Assert.Equal(new long[] { 5 }, result.Deltas);
        Assert.Equal(Bytes("a,b\r\nx,\"y, z\"\r\ne,f\r\n", CsvEncoding.Utf8), target.Written.ToArray());
    }

    [Fact]
    public void ReplaceAll_writes_to_a_write_only_non_seekable_target()
    {
        byte[] original = Bytes("a,b\r\nc,d\r\ne,f\r\n", CsvEncoding.Utf8);
        using var source = new MemoryStream(original);
        var target = new WriteOnlyStream();
        var search = new CsvSearch("d", CsvSearchMode.Contains, true, null);

        var result = CsvFile.ReplaceAll(source, target, Format(CsvEncoding.Utf8), 0, search, "D");

        Assert.Equal(1, result.RowsChanged);
        Assert.Equal(Bytes("a,b\r\nc,D\r\ne,f\r\n", CsvEncoding.Utf8), target.Written.ToArray());
    }

    [Fact]
    public void ReplaceAll_stream_gives_the_path_bytes_and_result_when_rows_change()
    {
        byte[] original = Bytes("name,city\r\nann,Paris\r\nbob,Rome\r\n", CsvEncoding.Utf8);
        var format = Format(CsvEncoding.Utf8);
        var search = new CsvSearch("Paris", CsvSearchMode.Contains, true, null);
        using var file = new TempCsv(original);
        var pathResult = CsvFile.ReplaceAll(file.Path, format, 0, search, "Lyon");

        using var source = new MemoryStream(original);
        using var target = new MemoryStream();
        var streamResult = CsvFile.ReplaceAll(source, target, format, 0, search, "Lyon");

        Assert.Equal(1, pathResult.RowsChanged);
        Assert.Equal(pathResult, streamResult);
        Assert.Equal(file.ReadAll(), target.ToArray());
    }

    [Fact]
    public void ReplaceAll_stream_writes_the_source_bytes_when_nothing_changes_and_the_path_leaves_the_file()
    {
        byte[] original = Bytes("name,city\r\nann,Paris\r\nbob,Rome\r\n", CsvEncoding.Utf8);
        var format = Format(CsvEncoding.Utf8);
        var search = new CsvSearch("zzz", CsvSearchMode.Contains, true, null);
        using var file = new TempCsv(original);
        var pathResult = CsvFile.ReplaceAll(file.Path, format, 0, search, "q");

        using var source = new MemoryStream(original);
        using var target = new MemoryStream();
        var streamResult = CsvFile.ReplaceAll(source, target, format, 0, search, "q");

        Assert.Equal(0, pathResult.RowsChanged);
        Assert.Equal(pathResult, streamResult);
        Assert.Equal(original, target.ToArray());
        Assert.Equal(original, file.ReadAll());
    }

    /// <summary>A write-only stream that cannot seek and does not know its length or position.</summary>
    private sealed class WriteOnlyStream : Stream
    {
        public List<byte> Written { get; } = new();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => Written.AddRange(new ArraySegment<byte>(buffer, offset, count));
    }
}
