using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

public sealed class FormulaMathTests
{
    [Fact]
    public void ValuesKeepTypesAndInvariantText()
    {
        Assert.Equal(FormulaValue.Blank, FormulaValue.FromText(""));
        Assert.Equal("123.45", FormulaValue.FromDecimal(123.4500m).ToText());
        Assert.Equal("TRUE", FormulaValue.FromBoolean(true).ToText());
        Assert.Equal("2024-01-02T03:04:05Z", FormulaValue.FromDateTime(new DateTime(2024, 1, 2, 3, 4, 5), TimeSpan.Zero).ToText());
        Assert.Equal(FormulaValueKind.Integer, FormulaMath.Literal("123").Kind);
        Assert.Equal(FormulaValueKind.Decimal, FormulaMath.Literal("1.25").Kind);
        Assert.Equal(FormulaValueKind.Number, FormulaMath.Literal("1e2").Kind);
    }

    [Fact]
    public void ArithmeticWidensAndRounds()
    {
        Assert.Equal(FormulaValue.FromDecimal((decimal)long.MaxValue + 1), FormulaMath.Binary(FormulaTokenKind.Plus, FormulaValue.FromInteger(long.MaxValue), FormulaValue.FromInteger(1)));
        Assert.Equal(FormulaValue.FromDecimal(0.5m), FormulaMath.Binary(FormulaTokenKind.Divide, FormulaValue.FromInteger(1), FormulaValue.FromInteger(2)));
        Assert.Equal(FormulaValue.FromDecimal(3m), FormulaMath.Invoke("ROUND", [FormulaValue.FromDecimal(2.5m)]));
        Assert.Equal(FormulaValue.DivideByZero, FormulaMath.Binary(FormulaTokenKind.Divide, FormulaValue.FromInteger(1), FormulaValue.FromInteger(0)));
    }

    [Theory]
    [InlineData("(12.5%)", "-0.125")]
    public void ParsesStrictDecimal(string input, string expected)
        => Assert.Equal(expected, FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText(input)]).ToText());

    [Theory]
    [InlineData("12,34")]
    [InlineData("0.12345678901234567890123456789")]
    [InlineData("")]
    public void RejectsInvalidDecimal(string input)
        => Assert.Equal(FormulaValue.ValueError, FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText(input)]));
    [Fact]
    public void RejectsPrecisionLossAndFallsBackForLiterals()
    {
        const string tooPrecise = "0.12345678901234567890123456789";
        Assert.Equal(FormulaValueKind.Number, FormulaMath.Literal(tooPrecise).Kind);
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("0.0000000000000000000000000001%")]));
        Assert.Equal(FormulaValue.FromDecimal(0.0000000000000000000000000001m),
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("0.00000000000000000000000001%")]));
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("1e999999999999999999999")]));
    }

    [Fact]
    public void ExactMultipleFunctionsPreserveLargeIntegers()
    {
        FormulaValue large = FormulaValue.FromInteger(9_007_199_254_740_993);
        FormulaValue two = FormulaValue.FromInteger(2);
        Assert.Equal(FormulaValue.FromInteger(1), FormulaMath.Invoke("MOD", [large, two]));
        Assert.Equal(FormulaValue.FromInteger(4_503_599_627_370_496),
            FormulaMath.Invoke("QUOTIENT", [large, two]));
        Assert.Equal(FormulaValue.FromInteger(9_007_199_254_740_994),
            FormulaMath.Invoke("CEILING", [large, two]));
        Assert.Equal(FormulaValue.FromInteger(9_007_199_254_740_992),
            FormulaMath.Invoke("FLOOR", [large, two]));
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("FLOOR", [large, FormulaValue.FromInteger(-1)]));
    }

    [Fact]
    public void ParsingUsesExplicitGroupingAndValueReturnsNumber()
    {
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("1,234.50")]));
        Assert.Equal(FormulaValue.FromDecimal(1234.5m),
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("1,234.50"),
                FormulaValue.FromText("."), FormulaValue.FromText(",")]));
        Assert.Equal(FormulaValue.FromInteger(1234),
            FormulaMath.Invoke("PARSEINTEGER", [FormulaValue.FromText("1.234"), FormulaValue.FromText(".")]));
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEINTEGER", [FormulaValue.FromText("12.34"), FormulaValue.FromText(".")]));
        Assert.Equal(FormulaValueKind.Number,
            FormulaMath.Invoke("VALUE", [FormulaValue.FromText("123")]).Kind);
    }

    [Theory]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData("e")]
    [InlineData("%")]
    public void RejectsReservedSeparators(string separator)
    {
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEDECIMAL", [FormulaValue.FromText("1"), FormulaValue.FromText(separator)]));
        Assert.Equal(FormulaValue.ValueError,
            FormulaMath.Invoke("PARSEINTEGER", [FormulaValue.FromText("1"), FormulaValue.FromText(separator)]));
    }

    [Fact]
    public void RoundingManyDigitsDoesNotOverflowUnchangedDecimal()
    {
        FormulaValue value = FormulaValue.FromDecimal(decimal.MaxValue);
        Assert.Equal(value, FormulaMath.Invoke("ROUND", [value, FormulaValue.FromInteger(28)]));
        Assert.Equal(value, FormulaMath.Invoke("ROUNDUP", [value, FormulaValue.FromInteger(28)]));
        Assert.Equal(value, FormulaMath.Invoke("ROUNDDOWN", [value, FormulaValue.FromInteger(28)]));
    }

}
