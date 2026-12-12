using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

public sealed class FormulaTextTests
{
    private static FormulaValue Call(string name, params object[] args) => FormulaText.Invoke(name, args.Select(value => value switch
    {
        string s => FormulaValue.FromText(s),
        bool b => FormulaValue.FromBoolean(b),
        int n => FormulaValue.FromInteger(n),
        double n => FormulaValue.FromNumber(n),
        _ => (FormulaValue)value,
    }).ToArray());

    [Theory]
    [InlineData("LEFT", "x😀y", 2, "x")]
    [InlineData("RIGHT", "x😀y", 2, "y")]
    [InlineData("LEFT", "abc", 2.9, "ab")]
    public void SubstringsRespectUtf16Boundaries(string name, string text, double count, string expected) =>
        Assert.Equal(expected, Call(name, text, count).ToText());

    [Fact]
    public void MidAndLargeCountsRespectBoundaries()
    {
        Assert.Equal("y", Call("MID", "x😀y", 3, 2).ToText());
        Assert.Equal("", Call("MID", "😀😀", 2, 2).ToText());
        Assert.Equal("abc", Call("RIGHT", "abc", 1e308).ToText());
        Assert.Equal(FormulaValue.ValueError, Call("MID", "abc", 1, -1));
    }

    [Fact]
    public void TextTransformsAndComparisons()
    {
        Assert.Equal("Hello World", Call("PROPER", "hELLO WORLD").ToText());
        Assert.Equal("a b", Call("TRIM", " \ta\u00a0\tb ", true).ToText());
        Assert.Equal("a\u00a0\tb", Call("TRIM", " \ta\u00a0\tb ").ToText());
        Assert.Equal("ab", Call("CLEAN", "a\u0085\nb").ToText());
        Assert.False(Call("EXACT", "a", "A").Boolean);
        Assert.True(Call("CONTAINS", "AbC", "bc").Boolean);
        Assert.Equal(FormulaValue.ValueError, Call("TRIM", "x", "maybe"));
    }

    [Fact]
    public void SearchAndLiteralParts()
    {
        Assert.Equal(4, Call("SEARCH", "A", "xxxa", 3).Number);
        Assert.Equal(FormulaValue.NotAvailable, Call("FIND", "A", "xxxa"));
        Assert.Equal("a--b", Call("TEXTBEFORE", "a--b--c", "--", -1).ToText());
        Assert.Equal("c", Call("TEXTAFTER", "a--b--c", "--", -1).ToText());
        Assert.Equal("b", Call("SPLIT", "a--b--c", "--", -2).ToText());
        Assert.Equal(FormulaValue.NotAvailable, Call("SPLIT", "a,b", ",", 3));
        Assert.Equal(FormulaValue.ValueError, Call("SPLIT", "abc", "", 1));
        Assert.Equal(FormulaValue.ValueError, Call("TEXTAFTER", "abc", "b", 0));
    }

    [Fact]
    public void ReplacementAndLimits()
    {
        Assert.Equal("abaX", Call("SUBSTITUTE", "abab", "b", "X", 2).ToText());
        Assert.Equal("aXYd", Call("REPLACE", "abcd", 2, 2, "XY").ToText());
        Assert.Equal("abab", Call("REPT", "ab", 2.9).ToText());
        Assert.Equal(FormulaValue.ValueError, Call("REPT", "ab", 16384));
        Assert.Equal(FormulaValue.ValueError, Call("SUBSTITUTE", new string('a', 32767), "a", "bb"));
        Assert.Equal(FormulaValue.ReferenceError, Call("UPPER", FormulaValue.ReferenceError));
    }
}
