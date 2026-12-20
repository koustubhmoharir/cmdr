using Shared.Core;

public class DelimitedTextTests
{
    [Fact]
    public void RoundTripsFields()
    {
        string[] fields = ["", "a\tb", "a\"b", "line\r\nnext", ""];
        Assert.Equal(fields, DelimitedText.Parse(DelimitedText.Format(fields, '\t'), '\t')[0]);
    }

    [Fact]
    public void ParsesRowsAndTrailingBlanks()
    {
        var rows = DelimitedText.Parse("a\tb\t\r\n\r\nc\td\n", '\t');
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { "a", "b", "" }, rows[0]);
        Assert.Equal(new[] { "" }, rows[1]);
        Assert.Equal(new[] { "c", "d" }, rows[2]);
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("ab\"c")]
    [InlineData("\"a\"b")]
    public void RejectsInvalidQuotes(string input) => Assert.Throws<FormatException>(() => DelimitedText.Parse(input, ','));
}
