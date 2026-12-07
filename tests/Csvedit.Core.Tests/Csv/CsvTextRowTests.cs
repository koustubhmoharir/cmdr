using System.Text;
using Csvedit.Core.Csv;

namespace Csvedit.Core.Tests.Csv;

/// <summary>TextRow: text written as is, encoded, with no quoting and no terminator added.</summary>
public class CsvTextRowTests
{
    private static readonly CsvFormat Utf8Format = new(CsvEncoding.Utf8, ',');

    private static string Replace(string source, CsvRangeEdit[] edits, CsvFormat? format = null)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(source));
        using var output = new MemoryStream();
        CsvFile.ReplaceRanges(input, output, format ?? Utf8Format, edits, "\n");
        return Encoding.UTF8.GetString(output.ToArray());
    }

    [Fact]
    public void TextIsWrittenAsItIsWithNoTerminatorAdded()
    {
        // The record "x" [0, 2) is replaced by text; the writer adds neither quotes nor a newline.
        string result = Replace("x\ny\n", [new CsvRangeEdit(0, 2, [new TextRow("# text")])]);

        Assert.Equal("# texty\n", result);
    }

    [Fact]
    public void QuotesInTextAreNotDoubled()
    {
        string result = Replace("x\n", [new CsvRangeEdit(0, 2, [new TextRow("say \"hi\", ok")])]);

        Assert.Equal("say \"hi\", ok", result);
    }

    [Fact]
    public void EmptyTextWritesNothing()
    {
        string result = Replace("x\ny\n", [new CsvRangeEdit(0, 2, [new TextRow("")])]);

        Assert.Equal("y\n", result);
    }

    [Fact]
    public void CarriageReturnBeforeAnLfCopyIsNotMerged()
    {
        // The text ends with CR; the copy that follows starts with LF. The LF must stay a line break of its own.
        string result = Replace("\nz\n", [new CsvRangeEdit(0, 0, [new TextRow("a\r")])]);

        Assert.Equal("a\r\n\nz\n", result);
    }

    [Fact]
    public void CarriageReturnBeforeAnLfTextIsNotMerged()
    {
        string result = Replace("q\n", [new CsvRangeEdit(0, 0, [new TextRow("b\r"), new TextRow("\nw")])]);

        Assert.Equal("b\r\n\nwq\n", result);
    }

    [Fact]
    public void TextIsEncodedWithTheFormatsEncoding()
    {
        var utf16 = new CsvFormat(CsvEncoding.Utf16BE, ',');
        using var input = new MemoryStream(Encoding.BigEndianUnicode.GetBytes("﻿a\n"));
        using var output = new MemoryStream();

        CsvFile.ReplaceRanges(input, output, utf16, [new CsvRangeEdit(2, 4, [new TextRow("é")])], "\n");

        Assert.Equal(new byte[] { 0xFE, 0xFF, 0x00, 0xE9, 0x00, 0x0A }, output.ToArray());
    }
}
