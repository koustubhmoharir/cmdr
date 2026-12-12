using Csvedit.Tui;

namespace Csvedit.Tests;

public sealed class FormulaCompletionTests
{
    [Fact]
    public void CompletionReplacesWholeWordAtCaret()
    {
        var result = FormulaCompletion.Insert("=sux(A1)", 3, "SUM", "SUM(number, ...)");
        Assert.Equal("=SUM(A1)", result.Text);
        Assert.Equal(5, result.Caret);
    }

    [Fact]
    public void CompletionAddsParenthesesForZeroArgumentFunction()
    {
        var result = FormulaCompletion.Insert("=no+1", 3, "NOW", "NOW()");
        Assert.Equal("=NOW()+1", result.Text);
        Assert.Equal(6, result.Caret);
    }

    [Fact]
    public void CompletionAddsOpeningParenthesisForArguments()
    {
        var result = FormulaCompletion.Insert("=i", 2, "IF", "IF(test, yes, no)");
        Assert.Equal("=IF(", result.Text);
        Assert.Equal(4, result.Caret);
    }

    [Fact]
    public void SignatureTracksNestedCallsAndIgnoresQuotedParentheses()
    {
        const string text = "=IF(1, NOW(), \"(\" & IF(2, 3, 4))";
        Assert.StartsWith("NOW(", FormulaCompletion.EnclosingSignature(text, text.IndexOf("NOW(", StringComparison.Ordinal) + 4));
        Assert.StartsWith("IF(", FormulaCompletion.EnclosingSignature(text, text.Length - 1));
        Assert.Null(FormulaCompletion.EnclosingSignature(text, text.Length));
    }

    [Fact]
    public void SignatureFindsOuterFunctionInsideGrouping()
    {
        Assert.StartsWith("IF(", FormulaCompletion.EnclosingSignature("=if((1+2", 8));
    }
}
