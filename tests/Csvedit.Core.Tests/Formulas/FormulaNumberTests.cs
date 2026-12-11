using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies invariant number parsing and the 15-digit display rule.</summary>
public sealed class FormulaNumberTests
{
    /// <summary>Checks finite invariant numbers, including Unicode whitespace and exponents.</summary>
    [Theory]
    [InlineData("\u00a0\t +1.25e+2\u2003", 125)]
    [InlineData("-.125", -0.125)]
    [InlineData("1.", 1)]
    [InlineData("-0", 0)]
    [InlineData("1.25E-02", 0.0125)]
    public void ParsesInvariantText(string text, double expected)
    {
        Assert.True(FormulaNumber.TryParse(text, out double value));
        Assert.Equal(expected, value);
    }

    /// <summary>Checks that non-numeric text and non-finite values are refused.</summary>
    [Theory]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("NaN")]
    [InlineData("∞")]
    [InlineData("1E309")]
    [InlineData("1,234")]
    [InlineData("1,2")]
    [InlineData("1E")]
    [InlineData(" ")]
    public void RejectsNonNumbers(string text) => Assert.False(FormulaNumber.TryParse(text, out _));

    /// <summary>Checks display precision, exponent spelling, and the notation boundaries.</summary>
    [Theory]
    [InlineData(-0d, "0")]
    [InlineData(1.234567890123456, "1.23456789012346")]
    [InlineData(123456789012344.5, "123456789012344")]
    [InlineData(-123.45, "-123.45")]
    [InlineData(999999999999999.9, "1000000000000000")]
    [InlineData(1e15, "1E+15")]
    [InlineData(1e-6, "0.000001")]
    [InlineData(1.00000000000001e-6, "0.00000100000000000001")]
    [InlineData(9.999999999999997e-7, "1E-06")]
    [InlineData(1.5e-7, "1.5E-07")]
    [InlineData(double.Epsilon, "4.94065645841247E-324")]
    [InlineData(double.MaxValue, "1.79769313486232E+308")]
    public void FormatsFiniteNumbers(double value, string expected) => Assert.Equal(expected, FormulaNumber.Format(value));

    /// <summary>Checks display rounding after binary floating-point addition.</summary>
    [Fact]
    public void RoundsFloatingPointAddition() => Assert.Equal("0.3", FormulaNumber.Format(0.1 + 0.2));
}
