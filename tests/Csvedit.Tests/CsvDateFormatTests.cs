using Csvedit.Core.Formulas;
using Csvedit.Tui;

namespace Csvedit.Tests;

public class CsvDateFormatTests
{
    [Fact]
    public void NumericOrderRequiresEvidence()
    {
        Assert.Null(CsvDateFormat.Infer(["01/02/2024", "03/04/2024"], false));
        var dayFirst = CsvDateFormat.Infer(["01/02/2024", "13/02/2024"], false);
        Assert.NotNull(dayFirst);
        Assert.True(CsvDateFormat.Matches("1/2/2024", dayFirst, false));
        var monthFirst = CsvDateFormat.Infer(["01/02/2024", "02/13/2024"], false);
        Assert.NotNull(monthFirst);
        Assert.True(CsvDateFormat.Matches("2/13/2024", monthFirst, false));
        Assert.Null(CsvDateFormat.Infer(["13/02/2024", "02/13/2024"], false));
    }

    [Theory]
    [InlineData("2024-02-29", "2023-1-2")]
    [InlineData("29 Feb 2024", "1 Jan 2023")]
    [InlineData("February 29, 2024", "January 1, 2023")]
    [InlineData("20240229", "20230101")]
    public void InfersUnambiguousDates(string first, string second)
    {
        var format = CsvDateFormat.Infer([first, second], false);
        Assert.NotNull(format);
        Assert.True(CsvDateFormat.Matches(first, format, false));
        Assert.True(CsvDateFormat.Matches(second, format, false));
    }

    [Theory]
    [InlineData("2024-02-29T12:34:56.123Z")]
    [InlineData("2024-02-29 12:34:56+05:30")]
    [InlineData("2024-02-29 2:34")]
    [InlineData("2024-02-29 2:34 PM")]
    public void InfersTimestamps(string value)
    {
        var format = CsvDateFormat.Infer([value], true);
        Assert.NotNull(format);
        Assert.True(CsvDateFormat.Matches(value, format, true));
    }

    [Fact]
    public void SupportsTwoDigitYearsAndMixedDatesWithTimes()
    {
        var shortYear = CsvDateFormat.Infer(["13/02/24", "01/02/24"], false);
        Assert.NotNull(shortYear);
        Assert.True(CsvDateFormat.Matches("13/02/24", shortYear, false));
        var timestamp = CsvDateFormat.Infer(["2024-02-29", "2024-03-01 12:34"], true);
        Assert.NotNull(timestamp);
        Assert.True(CsvDateFormat.Matches("2024-02-29", timestamp, true));
        Assert.True(CsvDateFormat.Matches("2024-03-01 12:34", timestamp, true));
    }

    [Fact]
    public void ThresholdIgnoresBlankValuesAndLimitsSample()
    {
        var values = Enumerable.Repeat("2024-02-29", 9).Concat(["bad", " "]).ToArray();
        Assert.NotNull(CsvDateFormat.Infer(values, false));
        Assert.Null(CsvDateFormat.Infer(values.Concat(["bad"]).ToArray(), false));
        Assert.NotNull(CsvDateFormat.Infer(Enumerable.Repeat("2024-02-29", 100).Concat(["bad"]).ToArray(), false));
    }

    [Fact]
    public void ExplicitFormatsAreValidatedAndMatchedSafely()
    {
        Assert.True(CsvDateFormat.IsValid("dd/MM/yyyy", false));
        Assert.True(CsvDateFormat.Matches("01/02/2024", "dd/MM/yyyy", false));
        Assert.False(CsvDateFormat.Matches("31/02/2024", "dd/MM/yyyy", false));
        Assert.False(CsvDateFormat.IsValid("MM/yyyy", false));
        Assert.False(CsvDateFormat.IsValid("yyyy-MM-dd", true));
        Assert.False(CsvDateFormat.IsValid("yyyy-MM-dd'", false));
        Assert.False(CsvDateFormat.IsValid("yyyy-MM-dd HH:mm ffffffff", true));
        Assert.True(CsvDateFormat.IsValid("yyyy-MM-dd HH:mm", true));
    }
}
