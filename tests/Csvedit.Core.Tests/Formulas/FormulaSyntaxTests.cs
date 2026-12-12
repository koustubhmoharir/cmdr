using Csvedit.Core.Formulas;

namespace Csvedit.Core.Tests.Formulas;

/// <summary>Verifies formula tokens, binding and A1 display.</summary>
public sealed class FormulaSyntaxTests
{
    /// <summary>The owner follows three file columns and precedes another file column.</summary>
    private static readonly ColumnId[] View =
        [ColumnId.File(0), ColumnId.File(1), ColumnId.File(2), ColumnId.Formula(5), ColumnId.File(3)];

    /// <summary>Checks each lexical kind, including adjacent characters, whitespace and source spans.</summary>
    [Theory]
    [InlineData("  = 1", "Equal", 2, 1)]
    [InlineData("\u2003.12e-2+", "Number", 1, 6)]
    [InlineData("1E+", "Number", 0, 3)]
    [InlineData("\"a\"\"b\"", "String", 0, 6)]
    [InlineData("\"a\"\"", "Invalid", 0, 4)]
    [InlineData("$b$05:", "Word", 0, 5)]
    [InlineData("#ref!+", "BrokenReference", 0, 5)]
    [InlineData(":", "Colon", 0, 1)]
    [InlineData(",", "Comma", 0, 1)]
    [InlineData("(", "Open", 0, 1)]
    [InlineData(")", "Close", 0, 1)]
    [InlineData("+", "Plus", 0, 1)]
    [InlineData("-", "Minus", 0, 1)]
    [InlineData("*", "Multiply", 0, 1)]
    [InlineData("/", "Divide", 0, 1)]
    [InlineData("^", "Power", 0, 1)]
    [InlineData("&", "Concat", 0, 1)]
    [InlineData("?", "Invalid", 0, 1)]
    [InlineData(" \t", "End", 2, 0)]
    public void LexesTheToken(string text, string kind, int position, int length)
    {
        FormulaToken token = new FormulaLexer(text).Next();
        Assert.Equal(kind, token.Kind.ToString());
        Assert.Equal(position, token.Position);
        Assert.Equal(length, token.Length);
    }

    /// <summary>Checks canonical spelling and row rebasing, and reparses at the displayed row.</summary>
    [Theory]
    [InlineData("= a002 + $b2 + c$4 + $d$2", 5, 5, "=A2+$B2+C$4+$D$2", 5)]
    [InlineData("= a2 + $b2 + c$4 + $d$2", 5, 9, "=A6+$B6+C$4+$D$2", 9)]
    [InlineData("=A2+B5", 5, 1, "=A1+B4", 4)]
    [InlineData("=sum(c3:a2, $b:$b, b$3:$c2)", 5, 1, "=SUM(C2:A1,$B:$B,B$3:$C1)", 4)]
    [InlineData("=SUM(D4:A1)", 5, 5, "=SUM(D4:A1)", 5)]
    [InlineData("=SUM(A1:D4)", 5, 5, "=SUM(A1:D4)", 5)]
    [InlineData("=SUM(C:A)", 5, 5, "=SUM(C:A)", 5)]
    [InlineData("= + - (1.234567890123456e+1) & \"a\"\" b\" & #ref!", 5, 2, "=+-(1.234567890123456e+1)&\"a\"\" b\"&#REF!", 2)]
    [InlineData("=left(\"a\" ,1)& right (\"b\") & MiD(\"c\",1,1)&len(\"d\")", 5, 5, "=LEFT(\"a\",1)&RIGHT(\"b\")&MID(\"c\",1,1)&LEN(\"d\")", 5)]
    [InlineData("=A02147483647+B$2147483647", 1, 1, "=A2147483647+B$2147483647", 1)]
    [InlineData("=A1+B2147483647", int.MaxValue, 1, "=A1+B2147483647", int.MaxValue)]
    public void FormatsAndRoundTrips(string text, int entryRow, int displayRow, string expected, int shownRow)
    {
        Formula formula = Parse(text, View, View[3], entryRow);
        var display = FormulaFormatter.Format(formula, View, displayRow);
        Assert.Equal(new FormulaDisplay(expected, shownRow), display);
        Formula reparsed = Parse(display.Text, View, View[3], display.Row);
        Assert.Equal(display, FormulaFormatter.Format(reparsed, View, displayRow));
    }

    [Theory]
    [InlineData("=true=false", "=TRUE=FALSE")]
    [InlineData("=1<>2<=3>=4<5>6", "=1<>2<=3>=4<5>6")]
    [InlineData("=-1%+2^3%", "=-1%+2^3%")]
    [InlineData("=1e+2", "=1e+2")]
    [InlineData("=IF(TRUE,SUM(A1:B2),NA())", "=IF(TRUE,SUM(A1:B2),NA())")]
    [InlineData("=XLOOKUP(1,A:A,B:B,#REF!)", "=XLOOKUP(1,A:A,B:B,#REF!)")]
    [InlineData("=COUNTBLANK(#REF!)+ROW()+COLUMN(A1)", "=COUNTBLANK(#REF!)+ROW()+COLUMN(A1)")]
    public void FormatsExtendedSyntax(string text, string expected)
    {
        Formula formula = Parse(text, View, View[3], 5);
        Assert.Equal(expected, FormulaFormatter.Format(formula, View, 5).Text);
    }

    [Theory]
    [InlineData("=IFS(TRUE,1,FALSE)")]
    [InlineData("=COUNTBLANK(1)")]
    [InlineData("=MATCH(1,2)")]
    [InlineData("=XLOOKUP(1,A:A,3)")]
    [InlineData("=RAW(D1)")]
    [InlineData("=COLUMNTYPE(A:B)")]
    [InlineData("=TEXTJOIN(A:A,TRUE,1)")]
    public void RejectsInvalidExtendedSignatures(string text) =>
        Assert.Null(FormulaParser.Parse(text, View, View[3], 5).Formula);

    /// <summary>Checks the display and entry limits independently for a resolved relative reference.</summary>
    [Theory]
    [InlineData(2, "=A2147483648", "A2147483648 is past the last row.")]
    [InlineData(int.MaxValue, "=A4294967293", "A4294967293 is past the last row.")]
    public void FormatsResolvedRowsPastTheEntryLimit(int row, string expectedText, string refusal)
    {
        Formula formula = Parse("=A2147483647", View, View[3], 1);
        FormulaDisplay display = FormulaFormatter.Format(formula, View, row);
        Assert.Equal(new FormulaDisplay(expectedText, row), display);
        Assert.Equal(new FormulaParseResult(null, refusal, 1), FormulaParser.Parse(display.Text, View, View[3], display.Row));
    }

    /// <summary>Checks the exact refusal for out-of-range relative and absolute row tokens.</summary>
    [Theory]
    [InlineData("= A2147483648", 2, "A2147483648 is past the last row.")]
    [InlineData("=A9223372036854775807", 1, "A9223372036854775807 is past the last row.")]
    [InlineData("=SUM(A1:$B$9223372036854775808)", 8, "$B$9223372036854775808 is past the last row.")]
    public void RefusesRowsPastTheEntryLimit(string text, int position, string message) =>
        Assert.Equal(new FormulaParseResult(null, message, position), FormulaParser.Parse(text, View, View[3], 1));

    /// <summary>Checks that all refusals point to the offending token or insertion position.</summary>
    [Theory]
    [InlineData("1", 0, "Start a formula with =.")]
    [InlineData(" =1", 0, "Start a formula with =.")]
    [InlineData("=", 1, "Expected an expression")]
    [InlineData("= E5", 2, "E5 is right of this column.")]
    [InlineData("=SUM(A1:E1)", 8, "E1 is right of this column.")]
    [InlineData("=F5", 1, "F5 is outside this view.")]
    [InlineData("=ZZZZZZZZZZZZZZZZ1", 1, "outside this view")]
    [InlineData("=D5", 1, "earlier row")]
    [InlineData("=$D6", 1, "earlier row")]
    [InlineData("=SUM(A1:D5)", 8, "at or below")]
    [InlineData("=SUM(D4:A5)", 8, "at or below")]
    [InlineData("=SUM(D4:A$2)", 8, "at or below")]
    [InlineData("=SUM(D$2:A4)", 5, "at or below")]
    [InlineData("=SUM(D$2:A$1)", 5, "at or below")]
    [InlineData("=SUM(D:D)", 5, "at or below")]
    [InlineData("=SUM(A:$D)", 5, "at or below")]
    [InlineData("=SUM(B:B2)", 7, "Mismatched range endpoint")]
    [InlineData("=SUM(B2:)", 8, "Expected a range endpoint")]
    [InlineData("=SUM(B2:#REF!)", 8, "Expected a range endpoint")]
    [InlineData("=A:B", 2, "A range is not allowed")]
    [InlineData("=LEN(A1:B2)", 7, "A range is not allowed")]
    [InlineData("=SUM(A1:B2+1)", 10, "A range cannot be used")]
    [InlineData("=B", 1, "Expected a cell or range")]
    [InlineData("=A0", 1, "Invalid row")]
    [InlineData("=A$X", 1, "Invalid row")]
    [InlineData("=A2147483648X", 1, "Invalid row")]
    [InlineData("=$3", 1, "Invalid reference")]
    [InlineData("=SIN(1)", 1, "Unknown function")]
    [InlineData("=LEN()", 1, "wrong number of arguments")]
    [InlineData("=LEN(1,2)", 1, "wrong number of arguments")]
    [InlineData("=LEFT()", 1, "wrong number of arguments")]
    [InlineData("=RIGHT(1,2,3)", 1, "wrong number of arguments")]
    [InlineData("=MID(1,2)", 1, "wrong number of arguments")]
    [InlineData("=SUM()", 1, "wrong number of arguments")]
    [InlineData("=SUM(1,)", 7, "Expected an expression")]
    [InlineData("=(1", 3, "Expected )")]
    [InlineData("=LEN(1", 6, "Expected )")]
    [InlineData("=1 2", 3, "Unexpected token")]
    [InlineData("=@1", 1, "Expected an expression")]
    [InlineData("=\"unfinished", 1, "Expected an expression")]
    [InlineData("=1E-", 1, "Expected a finite number")]
    [InlineData("=1E309", 1, "Expected a finite number")]
    public void RefusesInvalidFormulas(string text, int position, string message)
    {
        FormulaParseResult result = FormulaParser.Parse(text, View, View[3], 5);
        Assert.Null(result.Formula);
        Assert.Equal(position, result.Position);
        Assert.Contains(message, result.Message);
        Assert.EndsWith(".", result.Message);
    }

    /// <summary>Checks that a column bound as AA is displayed as Z when the view shifts.</summary>
    [Fact]
    public void BindsLettersInBijectiveBase26()
    {
        ColumnId[] view = [.. Enumerable.Range(0, 27).Select(ColumnId.File), View[3]];
        Formula formula = Parse("=z1+aa1", view, View[3], 1);
        Assert.Equal("=Z1+AA1", FormulaFormatter.Format(formula, view, 1).Text);
        Assert.Equal("=Y1+Z1", FormulaFormatter.Format(formula, view[1..], 1).Text);
    }

    /// <summary>Checks the entry length boundary and the refusal when the owner is absent.</summary>
    [Fact]
    public void ChecksEntryLimits()
    {
        string text = "=1".PadRight(8_192);
        Assert.NotNull(FormulaParser.Parse(text, View, View[3], 1).Formula);
        FormulaParseResult tooLong = FormulaParser.Parse(text + " ", View, View[3], 1);
        Assert.Null(tooLong.Formula);
        Assert.Equal(8_192, tooLong.Position);
        Assert.Contains("8,192", tooLong.Message);
        Assert.Equal(new FormulaParseResult(null, "The formula column is outside this view.", 0),
            FormulaParser.Parse("=1", View, ColumnId.Formula(9), 1));
    }

    /// <summary>Checks a move or deletion through nested expressions, retaining the original formula.</summary>
    [Theory]
    [InlineData(0, 8, "=SUM($C2:B3)+(-$A1)", 5)]
    [InlineData(0, null, "=SUM(#REF!)+(-$A1)", 5)]
    [InlineData(1, null, "=SUM($B1:A2)+(-#REF!)", 4)]
    public void RewritesReferences(int original, int? replacement, string expected, int shownRow)
    {
        Formula formula = Parse("=SUM($A2:C3)+(-$B1)", View, View[3], 5);
        Formula rewritten = FormulaRewriter.Rewrite(formula, column =>
            column == ColumnId.File(original) ? replacement.HasValue ? ColumnId.File(replacement.Value) : null : column);
        ColumnId[] newView = original == 0
            ? replacement.HasValue ? [View[1], View[2], ColumnId.File(8), View[3]] : [View[1], View[2], View[3]]
            : [View[2], View[0], View[3]];
        Assert.Equal(new FormulaDisplay(expected, shownRow), FormulaFormatter.Format(rewritten, newView, 1));
        Assert.Equal("=SUM($A2:C3)+(-$B1)", FormulaFormatter.Format(formula, View, 5).Text);
    }

    /// <summary>Checks that missing endpoints become a single reference error and no longer affect the display row.</summary>
    [Fact]
    public void FormatsMissingEndpointsWithoutRewriting()
    {
        Formula formula = Parse("=SUM(A1:C3)+C2+B5", View, View[3], 5);
        ColumnId[] newView = [View[0], View[1], View[3]];
        Assert.Equal(new FormulaDisplay("=SUM(#REF!)+#REF!+B1", 1), FormulaFormatter.Format(formula, newView, 1));
    }

    /// <summary>Parses a test formula and includes the refusal in the assertion if one occurs.</summary>
    internal static Formula Parse(string text, IReadOnlyList<ColumnId> view, ColumnId own, int row)
    {
        FormulaParseResult result = FormulaParser.Parse(text, view, own, row);
        Assert.True(result.Formula is not null, result.Message);
        return result.Formula;
    }
}
