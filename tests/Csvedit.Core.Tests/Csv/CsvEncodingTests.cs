using System.Text;
using Csvedit.Core.Csv;
using Xunit;

namespace Csvedit.Core.Tests.Csv;

public class CsvEncodingTests
{
    [Theory]
    [InlineData(CsvEncoding.Utf8, 0)]
    [InlineData(CsvEncoding.Utf8Bom, 3)]
    [InlineData(CsvEncoding.Utf16LE, 2)]
    [InlineData(CsvEncoding.Utf16BE, 2)]
    public void BomLength_matches_encoding(CsvEncoding encoding, int expected) =>
        Assert.Equal(expected, CsvFile.BomLength(encoding));

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Valid_text_is_detected_with_its_encoding(CsvEncoding encoding)
    {
        var check = CsvFile.DetectAndValidate(TestCsv.Stream("a,b\r\nc,é\r\n", encoding));
        Assert.Equal(encoding, check.Encoding);
        Assert.Null(check.Error);
    }

    [Theory]
    [InlineData(CsvEncoding.Utf8)]
    [InlineData(CsvEncoding.Utf8Bom)]
    [InlineData(CsvEncoding.Utf16LE)]
    [InlineData(CsvEncoding.Utf16BE)]
    public void Round_trip_through_encoding_keeps_text(CsvEncoding encoding)
    {
        const string text = "héllo,\U0001F600\r\nx,y";
        var bytes = TestCsv.Bytes(text, encoding);
        Assert.Equal(text, TestCsv.Decode(bytes, encoding));
    }

    [Fact]
    public void Utf16_without_bom_is_read_as_utf8()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream(new byte[] { 0x61, 0x00, 0x62, 0x00 }));
        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
    }

    [Fact]
    public void Invalid_utf8_is_rejected()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream(new byte[] { 0x61, 0xC3, 0x28 }));
        Assert.Equal(CsvEncoding.Utf8, check.Encoding);
        Assert.NotNull(check.Error);
    }

    [Fact]
    public void Truncated_utf8_sequence_at_end_is_rejected()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream(new byte[] { 0x61, 0xE2, 0x82 }));
        Assert.NotNull(check.Error);
    }

    [Fact]
    public void Utf8_sequence_split_across_chunks_is_accepted()
    {
        // The 3-byte euro sign straddles the 64 KB validation chunk boundary.
        string text = new string('a', 65534) + "€" + "b";
        var check = CsvFile.DetectAndValidate(TestCsv.Stream(text, CsvEncoding.Utf8));
        Assert.Null(check.Error);
    }

    [Fact]
    public void Lone_utf8_surrogate_encoding_is_rejected()
    {
        // ED A0 80 is the encoded surrogate U+D800, which is not valid UTF-8.
        var check = CsvFile.DetectAndValidate(new MemoryStream(new byte[] { 0x61, 0xED, 0xA0, 0x80 }));
        Assert.NotNull(check.Error);
    }

    [Fact]
    public void Unpaired_high_surrogate_in_utf16_is_rejected()
    {
        var bytes = new byte[] { 0xFF, 0xFE, 0x61, 0x00, 0x00, 0xD8 };
        var check = CsvFile.DetectAndValidate(new MemoryStream(bytes));
        Assert.Equal(CsvEncoding.Utf16LE, check.Encoding);
        Assert.Contains("surrogate", check.Error);
    }

    [Fact]
    public void Unpaired_low_surrogate_in_utf16_is_rejected()
    {
        var bytes = new byte[] { 0xFE, 0xFF, 0xDC, 0x00 };
        var check = CsvFile.DetectAndValidate(new MemoryStream(bytes));
        Assert.Equal(CsvEncoding.Utf16BE, check.Encoding);
        Assert.NotNull(check.Error);
    }

    [Fact]
    public void Surrogate_pair_in_utf16_is_accepted()
    {
        var check = CsvFile.DetectAndValidate(TestCsv.Stream("\U0001F600", CsvEncoding.Utf16BE));
        Assert.Null(check.Error);
    }

    [Fact]
    public void Odd_byte_length_utf16_is_rejected()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream(new byte[] { 0xFF, 0xFE, 0x61 }));
        Assert.NotNull(check.Error);
    }

    [Fact]
    public void Empty_stream_is_valid_utf8()
    {
        var check = CsvFile.DetectAndValidate(new MemoryStream());
        Assert.Equal(new CsvEncodingCheck(CsvEncoding.Utf8, null), check);
    }

    [Theory]
    [InlineData("a,b\r\nc", "\r\n")]
    [InlineData("a,b\nc\r\n", "\n")]
    [InlineData("a,b\rc\n", "\r")]
    [InlineData("abc", "\r\n")]
    public void DetectNewline_finds_first_terminator(string text, string expected) =>
        Assert.Equal(expected, CsvFile.DetectNewline(TestCsv.Stream(text, CsvEncoding.Utf8), CsvEncoding.Utf8));

    [Fact]
    public void DetectNewline_reads_utf16_terminators()
    {
        var stream = TestCsv.Stream("a\nb", CsvEncoding.Utf16BE);
        Assert.Equal("\n", CsvFile.DetectNewline(stream, CsvEncoding.Utf16BE));
    }

    [Fact]
    public void FormatRecord_quotes_only_when_needed()
    {
        string line = CsvFile.FormatRecord(new[] { "a", "b,c", "d\"e", "f\ng", "", "h" }, ',');
        Assert.Equal("a,\"b,c\",\"d\"\"e\",\"f\ng\",,h", line);
    }

    [Fact]
    public void Delimiter_rules_are_enforced()
    {
        Assert.Throws<ArgumentException>(() => CsvFile.FormatRecord(new[] { "a" }, '"'));
        Assert.Throws<ArgumentException>(() => CsvFile.ReadRecords(TestCsv.Stream("a", CsvEncoding.Utf8),
            new CsvFormat(CsvEncoding.Utf8, 'é'), 0, 1));
        var page = CsvFile.ReadRecords(TestCsv.Stream("aéb", CsvEncoding.Utf16LE),
            new CsvFormat(CsvEncoding.Utf16LE, 'é'), 0, 1);
        Assert.Equal(new[] { "a", "b" }, page.Records[0].Fields);
    }
}
