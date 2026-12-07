using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Csvedit.Core.Tests.Csv;

namespace Csvedit.Core.Tests.Document;

public class LayoutGuessTests
{
    [Fact]
    public void CommaFileIsAccepted()
    {
        var result = Guess("a,b,c\n1,2,3\n", CsvEncoding.Utf8, "data.csv");

        Assert.True(result.Accepted);
        Assert.Null(result.Reason);
        Assert.Null(result.Error);
        Assert.Equal(',', result.Layout!.Delimiter);
        Assert.Equal(0, result.Layout.SkipLines);
        Assert.True(result.Layout.HasHeader);
        Assert.Equal(CsvEncoding.Utf8, result.Layout.Encoding);
        Assert.False(result.Layout.QuoteAll);
    }

    [Fact]
    public void SemicolonFileGuessesSemicolon()
    {
        var result = Guess("a;b;c\n1;2;3\n4;5;6\n", CsvEncoding.Utf8, "data.csv");

        Assert.True(result.Accepted);
        Assert.Equal(';', result.Layout!.Delimiter);
    }

    [Theory]
    [InlineData("data.tsv")]
    [InlineData("data.TSV")]
    [InlineData("data.tab")]
    [InlineData("data.Tab")]
    public void TabExtensionGuessesTabEvenWhenCommasDominate(string fileName)
    {
        // Every line has three commas and one tab: the extension wins.
        var result = Guess("a,b,c,d\tx\n1,2,3,4\ty\n5,6,7,8\tz\n", CsvEncoding.Utf8, fileName);

        Assert.True(result.Accepted);
        Assert.Equal('\t', result.Layout!.Delimiter);
    }

    [Fact]
    public void Utf16LeFileIsAccepted()
    {
        var result = Guess("a,b,c\r\n1,2,3\r\n", CsvEncoding.Utf16LE, "data.csv");

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Equal(CsvEncoding.Utf16LE, result.Layout!.Encoding);
        Assert.Equal(',', result.Layout.Delimiter);
        Assert.Equal("\r\n", result.Layout.Newline);
    }

    [Fact]
    public void TitleLineAboveTableIsNotAcceptedWithFieldCountReason()
    {
        var result = Guess("Report title\na,b,c\n1,2,3\n", CsvEncoding.Utf8, "report.csv");

        Assert.False(result.Accepted);
        Assert.Equal("Row 1 has 1 field, row 2 has 3 fields.", result.Reason);
        Assert.NotNull(result.Layout);
        Assert.Null(result.Error);
    }

    [Fact]
    public void MalformedRowReportsItsNumberAndError()
    {
        // Rows 1 to 11 are "a,b"; row 12 opens a quote that is never closed.
        string text = string.Concat(Enumerable.Repeat("a,b\n", 11)) + "c,\"open\nd,e\n";

        var result = Guess(text, CsvEncoding.Utf8, "data.csv");

        Assert.False(result.Accepted);
        Assert.Equal("Row 12 is malformed: Unclosed quote.", result.Reason);
    }

    [Fact]
    public void FileLargerThan64MbReportsSize()
    {
        using var stream = new RepeatingStream(LayoutGuess.MaxAutoOpenBytes + 1, "a,b\n"u8.ToArray());

        var result = LayoutGuess.Guess(stream, "big.csv");

        Assert.False(result.Accepted);
        Assert.Equal("The file is larger than 64 MB.", result.Reason);
        Assert.NotNull(result.Layout);
    }

    [Fact]
    public void FileOf64MbIsAccepted()
    {
        using var stream = new RepeatingStream(LayoutGuess.MaxAutoOpenBytes, "a,b\n"u8.ToArray());

        var result = LayoutGuess.Guess(stream, "big.csv");

        Assert.True(result.Accepted);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void InvalidUtf8IsAnError()
    {
        using var stream = new MemoryStream([0x61, 0x2C, 0xFF, 0x0A]);

        var result = LayoutGuess.Guess(stream, "bad.csv");

        Assert.Null(result.Layout);
        Assert.False(result.Accepted);
        Assert.Null(result.Reason);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void ZipWorkbookIsAnError()
    {
        using var stream = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00]);

        var result = LayoutGuess.Guess(stream, "book.xlsx");

        Assert.Null(result.Layout);
        Assert.Equal(CsvFile.ZipWorkbookMessage, result.Error);
    }

    [Fact]
    public void OleWorkbookIsAnError()
    {
        using var stream = new MemoryStream([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x00]);

        var result = LayoutGuess.Guess(stream, "book.xls");

        Assert.Null(result.Layout);
        Assert.Equal(CsvFile.OleWorkbookMessage, result.Error);
    }

    [Fact]
    public void EmptyFileIsAccepted()
    {
        using var stream = new MemoryStream();

        var result = LayoutGuess.Guess(stream, "empty.csv");

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Equal(',', result.Layout!.Delimiter);
        Assert.Equal(Environment.NewLine, result.Layout.Newline);
        Assert.False(result.Layout.QuoteAll);
    }

    [Fact]
    public void EmptyTsvFileIsAcceptedWithTab()
    {
        using var stream = new MemoryStream();

        var result = LayoutGuess.Guess(stream, "empty.tsv");

        Assert.True(result.Accepted);
        Assert.Equal('\t', result.Layout!.Delimiter);
    }

    [Fact]
    public void BomOnlyFileIsAccepted()
    {
        using var stream = new MemoryStream(TestCsv.Bytes("", CsvEncoding.Utf8Bom));

        var result = LayoutGuess.Guess(stream, "bom.csv");

        Assert.True(result.Accepted);
        Assert.Null(result.Error);
        Assert.Equal(CsvEncoding.Utf8Bom, result.Layout!.Encoding);
        Assert.Equal(',', result.Layout.Delimiter);
        Assert.Equal(Environment.NewLine, result.Layout.Newline);
    }

    [Fact]
    public void FullyQuotedFileIsQuoteAll()
    {
        var result = Guess("\"a\",\"b\"\n\"1\",\"2\"\n", CsvEncoding.Utf8, "quoted.csv");

        Assert.True(result.Accepted);
        Assert.True(result.Layout!.QuoteAll);
    }

    [Fact]
    public void LfFileDetectsLfNewline()
    {
        var result = Guess("a,b\n1,2\n", CsvEncoding.Utf8, "lf.csv");

        Assert.Equal("\n", result.Layout!.Newline);
    }

    [Fact]
    public void CrLfFileDetectsCrLfNewline()
    {
        var result = Guess("a,b\r\n1,2\r\n", CsvEncoding.Utf8, "crlf.csv");

        Assert.Equal("\r\n", result.Layout!.Newline);
    }

    [Theory]
    [InlineData(1, 1, 9, "Row 1 has 1 field, row 2 has 9 fields.")]
    [InlineData(1, 3, 9, "Rows 1–3 have 1 field, row 4 has 9 fields.")]
    [InlineData(2, 1, 1, "Row 1 has 2 fields, row 2 has 1 field.")]
    [InlineData(3, 2, 1, "Rows 1–2 have 3 fields, row 3 has 1 field.")]
    [InlineData(4, 5, 2, "Rows 1–5 have 4 fields, row 6 has 2 fields.")]
    public void FieldCountReasonUsesSingularAndPluralNouns(int first, int rowsBefore, int changed, string expected)
    {
        Assert.Equal(expected, LayoutGuess.FieldCountReason(first, rowsBefore, changed));
    }

    private static LayoutGuessResult Guess(string text, CsvEncoding encoding, string fileName)
    {
        using var stream = TestCsv.Stream(text, encoding);
        return LayoutGuess.Guess(stream, fileName);
    }

    // A stream of the given length whose bytes repeat the pattern. It keeps the test of the size limit cheap.
    private sealed class RepeatingStream(long length, byte[] pattern) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length { get; } = length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, Math.Max(0, Length - _position));
            for (int i = 0; i < n; i++)
            {
                buffer[offset + i] = pattern[(_position + i) % pattern.Length];
            }
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => Length + offset,
            };
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
