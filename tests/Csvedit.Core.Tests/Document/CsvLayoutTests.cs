using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

public class CsvLayoutTests
{
    [Fact]
    public void FormatCarriesTheLimitsAndQuoteAll()
    {
        var layout = new CsvLayout(';', 2, false, CsvEncoding.Utf8Bom, "\r\n", QuoteAll: true);

        CsvFormat format = layout.Format;

        Assert.Equal(';', format.Delimiter);
        Assert.Equal(CsvEncoding.Utf8Bom, format.Encoding);
        Assert.True(format.QuoteAll);
        Assert.Equal(CsvLimits.MaxFieldChars, format.Limits.MaxFieldChars);
        Assert.Equal(1_000, format.Limits.MaxFields);
        Assert.Equal(CsvLimits.MaxQuotedUnits, format.Limits.MaxQuotedUnits);
    }

    [Fact]
    public void FormatWithoutQuoteAllDoesNotQuote()
    {
        var layout = new CsvLayout(',', 0, true, CsvEncoding.Utf8, "\n", QuoteAll: false);

        Assert.False(layout.Format.QuoteAll);
        Assert.Equal(CsvLayout.Limits, layout.Format.Limits);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\r\r")]
    [InlineData("\n\r")]
    [InlineData("\r\n\n")]
    public void InvalidNewlineThrows(string newline)
    {
        Assert.Throws<ArgumentException>(() => new CsvLayout(',', 0, true, CsvEncoding.Utf8, newline, false));
    }

    [Fact]
    public void NegativeSkipLinesThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CsvLayout(',', -1, true, CsvEncoding.Utf8, "\n", false));
    }

    [Theory]
    [InlineData('"')]
    [InlineData('\r')]
    [InlineData('\n')]
    [InlineData('\uD83D')]
    public void InvalidDelimiterThrows(char delimiter)
    {
        Assert.Throws<ArgumentException>(() => new CsvLayout(delimiter, 0, true, CsvEncoding.Utf16LE, "\n", false));
    }

    [Fact]
    public void NonAsciiDelimiterThrowsForUtf8ButNotForUtf16()
    {
        Assert.Throws<ArgumentException>(() => new CsvLayout('é', 0, true, CsvEncoding.Utf8, "\n", false));
        Assert.Throws<ArgumentException>(() => new CsvLayout('é', 0, true, CsvEncoding.Utf8Bom, "\n", false));

        var utf16 = new CsvLayout('é', 0, true, CsvEncoding.Utf16LE, "\n", false);
        Assert.Equal('é', utf16.Delimiter);
    }

    [Theory]
    [InlineData(',')]
    [InlineData('\t')]
    [InlineData(';')]
    [InlineData('|')]
    public void CommonDelimitersAreAccepted(char delimiter)
    {
        var layout = new CsvLayout(delimiter, 0, true, CsvEncoding.Utf8, "\r\n", false);

        Assert.Equal(delimiter, layout.Delimiter);
    }
}
