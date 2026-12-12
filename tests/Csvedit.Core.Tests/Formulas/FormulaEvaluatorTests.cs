using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies formula evaluation against an in-memory table with observable cell reads.</summary>
public sealed class FormulaEvaluatorTests
{
    /// <summary>The two file columns and the formula that follows them.</summary>
    private static readonly ColumnId[] View = [ColumnId.File(0), ColumnId.File(1), ColumnId.Formula(7)];

    /// <summary>Checks operators, precedence, associativity and coercion.</summary>
    [Theory]
    [InlineData("=+A1", 2)]
    [InlineData("=-A1", -2)]
    [InlineData("=--A1", 2)]
    [InlineData("=+A99", 0)]
    [InlineData("=A1-3-4", -5)]
    [InlineData("=8/2/2", 2)]
    [InlineData("=A1*3+4/2-1", 7)]
    [InlineData("=1+2*3^2", 19)]
    [InlineData("=(1+2)*3", 9)]
    [InlineData("=-2^2", 4)]
    [InlineData("=-(2^2)", -4)]
    [InlineData("=2^3^2", 64)]
    [InlineData("=2^-2", 0.25)]
    [InlineData("=2*-3", -6)]
    [InlineData("=A1+B1", 5)]
    [InlineData("=A2+1", 1)]
    [InlineData("=A3+1", 1)]
    [InlineData("=LEN(\"a\"\"b\")", 3)]
    [InlineData("=LEN(\"😀x\")", 3)]
    [InlineData("=LEN(0.1+0.2)", 3)]
    [InlineData("=LEN(A99)", 0)]
    [InlineData("=SUM(2,\" 3e0 \",A2,4)", 9)]
    [InlineData("=SUM(A1:B2)", 9)]
    [InlineData("=SUM(B2:A1)", 9)]
    [InlineData("=SUM(B1:A2)", 9)]
    [InlineData("=SUM($A:$B)", 9)]
    [InlineData("=SUM(B:A,2)", 11)]
    [InlineData("=SUM(A$1:A2)", 2)]
    [InlineData("=SUM(A$99:B$100)", 0)]
    [InlineData("=SUM(A$1:A$2147483647)", 2)]
    public void ReturnsNumbers(string text, double expected)
    {
        FormulaValue result = Evaluate(text, new Table(View));
        FormulaValueKind expectedKind = text switch
        {
            "=+A99" or "=A2+1" or "=A3+1" or "=(1+2)*3" or "=2*-3"
                or "=LEN(\"a\"\"b\")" or "=LEN(\"😀x\")" or "=LEN(0.1+0.2)" or "=LEN(A99)"
                or "=SUM(A$99:B$100)" => FormulaValueKind.Integer,
            "=8/2/2" => FormulaValueKind.Decimal,
            _ => FormulaValueKind.Number,
        };
        Assert.Equal(expectedKind, result.Kind);
        Assert.Equal(expected, result.Number);
    }

    /// <summary>Checks text conversion, substring defaults and UTF-16 boundaries.</summary>
    [Theory]
    [InlineData("=1+2&3*2&\"!\"", "36!")]
    [InlineData("=1&0.1+0.2", "10.3")]
    [InlineData("=A99&\"x\"", "x")]
    [InlineData("=\"\"\"\"", "\"")]
    [InlineData("=LEFT(\"abc\")", "a")]
    [InlineData("=RIGHT(\"abc\")", "c")]
    [InlineData("=LEFT(\"abc\",2.9)", "ab")]
    [InlineData("=LEFT(\"abc\",\"2.9\")", "ab")]
    [InlineData("=LEFT(\"abc\",-.5)", "")]
    [InlineData("=RIGHT(\"abc\",2.9)", "bc")]
    [InlineData("=RIGHT(1200,1e308)", "1200")]
    [InlineData("=LEFT(\"abc\",A2)", "")]
    [InlineData("=LEFT(\"😀x\",1)", "")]
    [InlineData("=LEFT(\"x😀y\",2)", "x")]
    [InlineData("=RIGHT(\"x😀y\",2)", "y")]
    [InlineData("=RIGHT(\"😀\",1)", "")]
    [InlineData("=MID(\"abcde\",2.9,2.9)", "bc")]
    [InlineData("=MID(\"abc\",1e308,1e308)", "")]
    [InlineData("=MID(\"x😀y\",2,2)", "😀")]
    [InlineData("=MID(\"x😀y\",3,2)", "y")]
    [InlineData("=MID(\"x😀y\",1,2)", "x")]
    [InlineData("=MID(\"😀😀\",2,2)", "")]
    [InlineData("=MID(\"abc\",4,1)", "")]
    public void ReturnsText(string text, string expected)
    {
        FormulaValue result = Evaluate(text, new Table(View));
        Assert.Equal(FormulaValueKind.Text, result.Kind);
        Assert.Equal(expected, result.ToText());
    }

    /// <summary>Checks errors and their propagation through operators, functions and ranges.</summary>
    [Theory]
    [InlineData("=#REF!", "#REF!")]
    [InlineData("=1/0", "#DIV/0!")]
    [InlineData("=1/-0", "#DIV/0!")]
    [InlineData("=1/A2", "#DIV/0!")]
    [InlineData("=1e308+1e308", "#NUM!")]
    [InlineData("=1e308/1e-308", "#NUM!")]
    [InlineData("=(-1)^.5", "#NUM!")]
    [InlineData("=SUM(1e308,1e308,#REF!)", "#NUM!")]
    [InlineData("=B3+1", "#VALUE!")]
    [InlineData("=+\"Infinity\"", "#VALUE!")]
    [InlineData("=-#REF!", "#REF!")]
    [InlineData("=B3+#REF!", "#VALUE!")]
    [InlineData("=1/0+#REF!", "#DIV/0!")]
    [InlineData("=1+#REF!", "#REF!")]
    [InlineData("=#REF!&1/0", "#REF!")]
    [InlineData("=LEN(#REF!)", "#REF!")]
    [InlineData("=LEFT(\"x\",-1)", "#VALUE!")]
    [InlineData("=RIGHT(\"x\",-1)", "#VALUE!")]
    [InlineData("=MID(\"x\",1,-1)", "#VALUE!")]
    [InlineData("=MID(\"x\",99,-1)", "#VALUE!")]
    [InlineData("=MID(\"x\",.9,1)", "#VALUE!")]
    [InlineData("=MID(\"x\",1,#REF!)", "#REF!")]
    [InlineData("=RIGHT(\"x\",\"bad\")", "#VALUE!")]
    [InlineData("=SUM(B3)", "#VALUE!")]
    [InlineData("=SUM(#REF!,1/0)", "#REF!")]
    [InlineData("=SUM(1/0,#REF!)", "#DIV/0!")]
    public void ReturnsErrors(string text, string expected)
    {
        FormulaValue result = Evaluate(text, new Table(View));
        Assert.Equal(FormulaValueKind.Error, result.Kind);
        Assert.Equal(expected, result.ToText());
    }

    /// <summary>Checks missing rows and own-column cells without calling the source for blanks.</summary>
    [Theory]
    [InlineData("=A1", 5, 1)]
    [InlineData("=A99", 1, 1)]
    [InlineData("=A2147483647", 1, 2)]
    [InlineData("=A1", int.MaxValue, 1)]
    [InlineData("=C$2", 1, 1)]
    [InlineData("=C$2", 1, 2)]
    [InlineData("=C2", 3, 1)]
    public void ReturnsBlankWithoutReading(string text, int entryRow, int evaluationRow)
    {
        var cells = new Table(View);
        Assert.Equal(FormulaValue.Blank, Evaluate(text, cells, entryRow, evaluationRow));
        Assert.Empty(cells.Reads);
    }

    /// <summary>Checks that a range extending beyond int.MaxValue still includes the in-bounds rows.</summary>
    [Fact]
    public void ClipsResolvedRangeBeforeCastingRows()
    {
        var cells = new Table(View);
        Assert.Equal(FormulaValue.FromNumber(2), Evaluate("=SUM(A$1:A2147483647)", cells, evaluationRow: 2));
        Assert.Equal([(View[0], 1), (View[0], 2), (View[0], 3)], cells.Reads);
    }

    /// <summary>Checks the two forms of legal recurrence and a range that crosses into the owner.</summary>
    [Theory]
    [InlineData("=C$2", 1, 3, 8)]
    [InlineData("=C2", 3, 3, 8)]
    [InlineData("=SUM(C2:C1)", 3, 3, 15)]
    [InlineData("=SUM(C2:A1)", 3, 2, 12)]
    public void ReadsEarlierOwnRows(string text, int entryRow, int evaluationRow, double expected)
    {
        var cells = new Table(View);
        Assert.Equal(FormulaValue.FromNumber(expected), Evaluate(text, cells, entryRow, evaluationRow));
        Assert.All(cells.Reads.Where(read => read.Column == View[2]), read => Assert.True(read.Row < evaluationRow));
    }

    /// <summary>Checks row-major order, first error, truncated input and short circuiting.</summary>
    [Fact]
    public void VisitsByRowAndStopsAtTheFirstError()
    {
        var cells = new Table(View);
        cells.Set(View[1], 1, FormulaValue.ValueError);
        cells.Set(View[0], 2, FormulaValue.ReferenceError);
        Assert.Equal(FormulaValue.ValueError, Evaluate("=SUM(B2:A1,A3)", cells));
        Assert.Equal([(View[0], 1), (View[1], 1)], cells.Reads);
    }

    /// <summary>Checks sequential addition over rows and argument boundaries.</summary>
    [Theory]
    [InlineData("=SUM(B2:A1,2)", 3)]
    [InlineData("=SUM(1E16,B1:A2)", 1E16)]
    public void AddsSequentially(string text, double expected)
    {
        var cells = new Table(View);
        cells.Set(View[0], 1, FormulaValue.FromNumber(1E16));
        cells.Set(View[1], 1, FormulaValue.FromNumber(-1E16));
        cells.Set(View[0], 2, FormulaValue.FromNumber(1));
        cells.Set(View[1], 2, FormulaValue.Blank);
        Assert.Equal(FormulaValue.FromNumber(expected), Evaluate(text, cells));
        Assert.Equal([(View[0], 1), (View[1], 1), (View[0], 2), (View[1], 2)], cells.Reads);
    }

    /// <summary>Checks range membership in the current view and missing endpoints.</summary>
    [Theory]
    [InlineData("=SUM(A1:B1)", false, "15")]
    [InlineData("=SUM(A1:B1)", true, "#REF!")]
    [InlineData("=B1", true, "#REF!")]
    public void UsesCurrentView(string text, bool removeEndpoint, string expected)
    {
        Formula formula = FormulaSyntaxTests.Parse(text, View, View[2], 1);
        ColumnId inserted = ColumnId.Formula(10);
        var cells = new Table(removeEndpoint ? [View[0], inserted, View[2]] : [View[1], inserted, View[0], View[2]]);
        cells.Set(inserted, 1, FormulaValue.FromNumber(10));
        Assert.Equal(expected, FormulaEvaluator.Evaluate(formula, 1, cells).ToText());
        if (removeEndpoint)
        {
            Assert.Empty(cells.Reads);
        }
    }

    /// <summary>Checks that rewriting the owner preserves the absolute own-column read guard.</summary>
    [Fact]
    public void RewritesTheOwnerWithItsReferences()
    {
        ColumnId newOwner = ColumnId.Formula(21);
        var cells = new Table([View[0], View[1], newOwner]);
        cells.Set(newOwner, 2, FormulaValue.FromNumber(12));
        Formula formula = FormulaSyntaxTests.Parse("=C$2", View, View[2], 1);
        Formula rewritten = FormulaRewriter.Rewrite(formula, column => column == View[2] ? newOwner : column);
        Assert.Equal(FormulaValue.Blank, FormulaEvaluator.Evaluate(rewritten, 2, cells));
        Assert.Empty(cells.Reads);
        Assert.Equal(FormulaValue.FromNumber(12), FormulaEvaluator.Evaluate(rewritten, 3, cells));
    }

    /// <summary>Checks inclusive text length limits on concatenation.</summary>
    [Theory]
    [InlineData(32_766, FormulaValueKind.Text)]
    [InlineData(32_767, FormulaValueKind.Error)]
    public void LimitsTextResults(int length, FormulaValueKind expectedKind)
    {
        var cells = new Table(View);
        cells.Set(View[0], 1, FormulaValue.FromText(new string('x', length)));
        FormulaValue value = Evaluate("=A1&\"y\"", cells);
        Assert.Equal(expectedKind, value.Kind);
        Assert.Equal(expectedKind == FormulaValueKind.Text ? new string('x', length) + "y" : "#VALUE!", value.ToText());
    }

    /// <summary>Checks cancellation before a range and between cell reads during a range.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CancelsRangeVisits(bool before)
    {
        using var cancellation = new CancellationTokenSource();
        var cells = new Table(View) { OnRead = cancellation.Cancel };
        if (before)
        {
            cancellation.Cancel();
        }

        Formula formula = FormulaSyntaxTests.Parse("=SUM(A:B)", View, View[2], 1);
        Assert.Throws<OperationCanceledException>(() => FormulaEvaluator.Evaluate(formula, 1, cells, cancellation.Token));
        Assert.Equal(before ? 0 : 1, cells.Reads.Count);
    }

    /// <summary>Checks nested groups and calls, unary signs and left-associative chains near the length limit.</summary>
    [Theory]
    [InlineData("groups", 1)]
    [InlineData("signs", 1)]
    [InlineData("addition", 4096)]
    [InlineData("calls", 1)]
    public void HandlesDeepFormulas(string shape, long expected)
    {
        string text = shape switch
        {
            "groups" => "=" + new string('(', 4095) + "1" + new string(')', 4095),
            "signs" => "=" + new string('-', 8190) + "1",
            "calls" => "=" + string.Concat(Enumerable.Repeat("LEN(", 1638)) + "1" + new string(')', 1638),
            _ => "=1" + string.Concat(Enumerable.Repeat("+1", 4095)),
        };
        Formula formula = FormulaSyntaxTests.Parse(text, View, View[2], 1);
        Formula rewritten = FormulaRewriter.Rewrite(formula, column => column);
        Assert.Equal(text, FormulaFormatter.Format(rewritten, View, 1).Text);
        Assert.Equal(FormulaValue.FromInteger(expected), FormulaEvaluator.Evaluate(rewritten, 1, new Table(View)));
    }

    /// <summary>Parses and evaluates a formula using the default view.</summary>
    private static FormulaValue Evaluate(string text, Table cells, int entryRow = 1, int evaluationRow = 1) =>
        FormulaEvaluator.Evaluate(FormulaSyntaxTests.Parse(text, View, View[2], entryRow), evaluationRow, cells);

    /// <summary>A three-row cell source using fixed identities even when the supplied view changes.</summary>
    private sealed class Table(IReadOnlyList<ColumnId> view) : IFormulaCells
    {
        /// <summary>The position of each column in the supplied view.</summary>
        private readonly Dictionary<ColumnId, int> _positions = view.Select((column, position) => (column, position))
            .ToDictionary(entry => entry.column, entry => entry.position);

        /// <summary>The stored cells, with absent entries read as blank.</summary>
        private readonly Dictionary<(ColumnId, int), FormulaValue> _cells = new()
        {
            [(FormulaEvaluatorTests.View[0], 1)] = FormulaValue.FromNumber(2),
            [(FormulaEvaluatorTests.View[1], 1)] = FormulaValue.FromText(" 3 "),
            [(FormulaEvaluatorTests.View[1], 2)] = FormulaValue.FromNumber(4),
            [(FormulaEvaluatorTests.View[1], 3)] = FormulaValue.FromText("oops"),
            [(FormulaEvaluatorTests.View[2], 1)] = FormulaValue.FromNumber(7),
            [(FormulaEvaluatorTests.View[2], 2)] = FormulaValue.FromNumber(8),
        };

        /// <summary>The test's current view.</summary>
        public IReadOnlyList<ColumnId> View { get; } = view;

        /// <summary>The number of addressable rows.</summary>
        public int RowCount => 3;

        /// <summary>The observed cell reads, in order.</summary>
        public List<(ColumnId Column, int Row)> Reads { get; } = [];

        /// <summary>An optional action run on each cell read.</summary>
        public Action? OnRead { get; init; }

        /// <summary>Returns the indexed view position, or -1 for an absent column.</summary>
        public int PositionOf(ColumnId column) => _positions.GetValueOrDefault(column, -1);

        /// <summary>Replaces one stored cell.</summary>
        public void Set(ColumnId column, int row, FormulaValue value) => _cells[(column, row)] = value;

        /// <summary>Returns a value and logs the in-bounds read.</summary>
        public FormulaValue Cell(ColumnId column, int row)
        {
            Assert.InRange(row, 1, RowCount);
            Assert.Contains(column, View);
            Reads.Add((column, row));
            OnRead?.Invoke();
            return _cells.GetValueOrDefault((column, row));
        }
    }
}
