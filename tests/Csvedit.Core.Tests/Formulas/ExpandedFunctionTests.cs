using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Exercises functions through parsing, binding and evaluation against typed cells.</summary>
public sealed class ExpandedFunctionTests
{
    private static readonly ColumnId[] View =
        [ColumnId.File(0), ColumnId.File(1), ColumnId.File(2), ColumnId.File(3), ColumnId.File(4), ColumnId.Formula(7)];

    [Theory]
    [InlineData("=TYPE(A1)", "Integer")]
    [InlineData("=TYPE(B1)", "Decimal")]
    [InlineData("=TYPE(C1)", "Text")]
    [InlineData("=TYPE(D1)", "Date")]
    [InlineData("=TYPE(E1)", "Boolean")]
    [InlineData("=TYPE(NA())", "Error")]
    [InlineData("=RAW(A1)", "002")]
    [InlineData("=COLUMNTYPE(B1)", "Decimal")]
    [InlineData("=TEXT(DATE(2024,2,29),\"yyyy-MM-dd\")", "2024-02-29")]
    [InlineData("=TEXT(B1+B2,\"0.00\")", "0.30")]
    [InlineData("=TEXT(B1,\"0%\")", "10%")]
    [InlineData("=CONCAT(C1:C3)", "alphabeta")]
    [InlineData("=TEXTJOIN(\"|\",TRUE,C1:C3)", "alpha|beta")]
    [InlineData("=TEXTJOIN(\"|\",FALSE,C1:C3)", "alpha|beta|")]
    public void ReturnsText(string formula, string expected) => Assert.Equal(FormulaValue.FromText(expected), Evaluate(formula));

    [Theory]
    [InlineData("=ISINTEGER(A1)", true)]
    [InlineData("=ISDECIMAL(B1)", true)]
    [InlineData("=ISNUMBER(B1)", true)]
    [InlineData("=ISNUMBER(C1)", false)]
    [InlineData("=ISINTEGER(B1)", false)]
    [InlineData("=ISTEXT(A1)", false)]
    [InlineData("=ISTEXT(C1)", true)]
    [InlineData("=ISLOGICAL(E1)", true)]
    [InlineData("=ISDATE(D1)", true)]
    [InlineData("=ISDATETIME(D1)", false)]
    [InlineData("=ISBLANK(C3)", true)]
    [InlineData("=ISERROR(NA())", true)]
    [InlineData("=ISNOTERROR(A1)", true)]
    [InlineData("=ISNA(NA())", true)]
    [InlineData("=A1<4", true)]
    [InlineData("=C1=\"ALPHA\"", true)]
    [InlineData("=A1=\"2\"", false)]
    [InlineData("=B1+B2=0.3", true)]
    [InlineData("=AND(NA(),FALSE)", false)]
    [InlineData("=OR(NA(),TRUE)", true)]
    public void ReturnsLogicalValues(string formula, bool expected) => Assert.Equal(FormulaValue.FromBoolean(expected), Evaluate(formula));

    [Theory]
    [InlineData("=IF(TRUE,7,1/0)", "7")]
    [InlineData("=IFS(FALSE,1/0,TRUE,8)", "8")]
    [InlineData("=IFERROR(1/0,NA(),9)", "9")]
    [InlineData("=IFNA(NA(),10)", "10")]
    [InlineData("=COALESCE(C3,\"\",0,1/0)", "0")]
    [InlineData("=SUM(A1:A3)", "6")]
    [InlineData("=MIN(A1:A3)", "2")]
    [InlineData("=MAX(A1:A3)", "4")]
    [InlineData("=AVERAGE(A1:A3)", "3")]
    [InlineData("=SUM(C3:C3)", "0")]
    [InlineData("=COUNT(A1:C3)", "4")]
    [InlineData("=COUNTA(A1:C3)", "6")]
    [InlineData("=COUNTBLANK(A1:C3)", "3")]
    [InlineData("=COUNTIF(A1:A3,\">2\")", "1")]
    [InlineData("=SUMIF(A1:A3,\">2\",B1:B3)", "0.2")]
    [InlineData("=MATCH(\"BETA\",C1:C3)", "2")]
    [InlineData("=XLOOKUP(4,A1:A3,C1:C3,1/0)", "beta")]
    [InlineData("=XLOOKUP(9,A1:A3,C1:C3,\"missing\")", "missing")]
    [InlineData("=INDEX(A1:C3,2,3)", "beta")]
    [InlineData("=ROW(C2)", "2")]
    [InlineData("=COLUMN(C2)", "3")]
    [InlineData("=ROW()", "1")]
    [InlineData("=COLUMN()", "6")]
    [InlineData("=ROWS(A1:C3)", "3")]
    [InlineData("=COLUMNS(A1:C3)", "3")]
    [InlineData("=50%*A2", "2")]
    public void EvaluatesFunctions(string formula, string expected) => Assert.Equal(expected, Evaluate(formula).ToText());

    [Theory]
    [InlineData("=MIN(C3:C3)", "#N/A")]
    [InlineData("=MAX(C3:C3)", "#N/A")]
    [InlineData("=AVERAGE(C3:C3)", "#N/A")]
    [InlineData("=COALESCE(C3,\"\")", "#N/A")]
    [InlineData("=COALESCE(NA(),4)", "#N/A")]
    [InlineData("=IFNA(1/0,4)", "#DIV/0!")]
    [InlineData("=IFS(FALSE,1,FALSE,2)", "#N/A")]
    [InlineData("=AND(NA(),TRUE)", "#N/A")]
    [InlineData("=OR(NA(),FALSE)", "#N/A")]
    [InlineData("=MATCH(9,A1:A3)", "#N/A")]
    public void ReturnsExpectedErrors(string formula, string expected)
    {
        FormulaValue result = Evaluate(formula);
        Assert.Equal(FormulaValueKind.Error, result.Kind);
        Assert.Equal(expected, result.ToText());
    }

    [Fact]
    public void PreservesDecimalPrecision()
    {
        FormulaValue result = Evaluate("=B1+B2");
        Assert.Equal(FormulaValueKind.Decimal, result.Kind);
        Assert.Equal(0.3m, result.Decimal);
    }

    [Theory]
    [InlineData("=IF(TRUE,1,A1)")]
    [InlineData("=IFERROR(1,A1)")]
    [InlineData("=IFNA(1,A1)")]
    [InlineData("=COALESCE(0,A1)")]
    [InlineData("=AND(FALSE,A1)")]
    [InlineData("=OR(TRUE,A1)")]
    [InlineData("=XLOOKUP(4,A1:A3,C1:C3,B1)")]
    public void SkipsUnneededReads(string formula)
    {
        var cells = new Table();
        Evaluate(formula, cells);
        Assert.DoesNotContain((View[1], 1), cells.Reads);
        if (!formula.StartsWith("=XLOOKUP", StringComparison.Ordinal)) Assert.Empty(cells.Reads);
    }

    [Theory]
    [InlineData("=IFERROR(A1,7)")]
    [InlineData("=IFNA(A1,7)")]
    [InlineData("=ISERROR(A1)")]
    [InlineData("=AND(A1,FALSE)")]
    public void UnavailableIsNeverIntercepted(string formula)
    {
        var cells = new Table { First = FormulaValue.Unavailable };
        Assert.Equal(FormulaValue.Unavailable, Evaluate(formula, cells));
    }

    private static FormulaValue Evaluate(string text, Table? cells = null) => FormulaEvaluator.Evaluate(
        FormulaSyntaxTests.Parse(text, View, View[5], 1), 1, cells ?? new Table());

    private sealed class Table : IFormulaCells
    {
        public IReadOnlyList<ColumnId> View => ExpandedFunctionTests.View;
        public int RowCount => 3;
        public DateTimeOffset Now => new(2024, 2, 29, 12, 30, 0, TimeSpan.Zero);
        public FormulaValue First { get; init; } = FormulaValue.FromInteger(2);
        public List<(ColumnId, int)> Reads { get; } = [];
        public int PositionOf(ColumnId column) => Array.IndexOf(ExpandedFunctionTests.View, column);
        public CsvColumnType ColumnType(ColumnId column) => PositionOf(column) switch
        {
            0 => CsvColumnType.Integer, 1 => CsvColumnType.Decimal, 2 => CsvColumnType.Text,
            3 => CsvColumnType.Date, 4 => CsvColumnType.Boolean, _ => CsvColumnType.Text,
        };
        public FormulaValue Raw(ColumnId column, int row) => column == View[0] && row == 1
            ? FormulaValue.FromText("002") : Cell(column, row);
        public FormulaValue Cell(ColumnId column, int row)
        {
            Reads.Add((column, row));
            return (PositionOf(column), row) switch
            {
                (0, 1) => First, (0, 2) => FormulaValue.FromInteger(4),
                (1, 1) => FormulaValue.FromDecimal(0.1m), (1, 2) => FormulaValue.FromDecimal(0.2m),
                (2, 1) => FormulaValue.FromText("alpha"), (2, 2) => FormulaValue.FromText("beta"),
                (3, 1) => FormulaValue.FromDate(new DateTime(2024, 2, 29)),
                (4, 1) => FormulaValue.FromBoolean(true), _ => FormulaValue.Blank,
            };
        }
    }
}
