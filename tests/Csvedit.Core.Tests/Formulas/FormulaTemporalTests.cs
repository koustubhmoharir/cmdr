using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

public sealed class FormulaTemporalTests
{
    private static readonly DateTimeOffset Now = new(2024, 2, 29, 14, 30, 0, TimeSpan.FromHours(2));
    private static FormulaValue Call(string name, params FormulaValue[] args) => FormulaTemporal.Invoke(name, args, Now);
    private static FormulaValue I(long n) => FormulaValue.FromInteger(n);
    private static FormulaValue S(string s) => FormulaValue.FromText(s);

    [Fact]
    public void InvalidDatesAndOffsetsAreRejected()
    {
        Assert.Equal(FormulaValue.ValueError, Call("DATE", I(2023), I(2), I(29)));
        Assert.Equal(FormulaValue.ValueError, Call("PARSEDATE", S("2023-02-29"), S("yyyy-MM-dd")));
        Assert.Equal(FormulaValue.ValueError, Call("PARSEDATETIME", S("2024-02-29"), S("yyyy-MM-dd H:mm")));
        Assert.Equal(FormulaValue.ValueError, Call("TEXT", Call("TODAY"), S("yyyy-MM-dd zzz")));
        Assert.Equal(FormulaValue.ValueError, Call("TEXT", Call("TODAY"), S("invalid")));
        Assert.Equal(FormulaValue.ValueError, Call("TEXT", I(3), S("0.0.0")));
        Assert.Equal(FormulaValue.ValueError, Call("WITHOFFSET", Call("TODAY"), S("+14:01")));
    }

    [Fact]
    public void MonthArithmeticAndWeekdaysUseCalendarDates()
    {
        var date = Call("DATE", I(2024), I(2), I(29));
        Assert.Equal("2024-03-31", Call("EDATE", date, I(1), FormulaValue.FromBoolean(true)).ToText());
        Assert.Equal("2024-03-31", Call("EOMONTH", date, I(1)).ToText());
        Assert.Equal(I(4), Call("WEEKDAY", date));
    }

    [Fact]
    public void OffsetConversionPreservesInstantAndMixedSubtractionFails()
    {
        var local = Call("WITHOFFSET", Call("DATETIME", I(2024), I(2), I(29), I(12)), S("+02:00"));
        var utc = Call("UTC", local);
        Assert.Equal("2024-02-29T10:00:00Z", utc.ToText());
        Assert.Equal(0, FormulaTemporal.Binary(FormulaTokenKind.Minus, local, utc).Number);
        Assert.Equal(FormulaValue.ValueError, FormulaTemporal.Binary(FormulaTokenKind.Minus, local, Call("REMOVEOFFSET", utc)));
    }

    [Fact]
    public void InferenceUsesBroaderTypesAndRetainsInvalidCells()
    {
        var type = FormulaColumnType.Infer(["1", "2.25", "3"]);
        Assert.Equal(CsvColumnType.Decimal, type.Type);
        Assert.Equal(FormulaValue.FromDecimal(2.25m), type.Parse("2.25"));
        Assert.Equal(S("bad"), type.Parse("bad"));
        Assert.True(type.Matches(I(1)));
        Assert.False(type.Matches(FormulaValue.FromNumber(1.5)));
        Assert.Equal(CsvColumnType.Text, FormulaColumnType.Infer(["01/02/2024", "03/04/2024"]).Type);
    }
}
