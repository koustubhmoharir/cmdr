using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Xunit;

namespace Mdedit.Core.Tests;

public class MarkdownTypingTests
{
    [Theory]
    [InlineData("**hello**")]
    [InlineData("*hello*")]
    [InlineData("~~hello~~")]
    [InlineData("`hello`")]
    [InlineData("[hello](url)")]
    [InlineData("# ")]
    [InlineData("- ")]
    [InlineData("1. ")]
    [InlineData("> ")]
    public void CompleteTypingProducesTwoEdits(string input)
    {
        string source = "";
        MarkdownTypingPlan? plan = null;
        foreach (char c in input)
        {
            plan = MarkdownTyping.Plan(RenderDocument.Parse(source), source.Length, c.ToString());
            source = Apply(source, plan.Literal);
            if (c != input[^1]) Assert.Null(plan.Format);
        }
        Assert.NotNull(plan!.Format);
        Assert.Equal(input, Apply(source, plan.Format!));
    }

    [Fact]
    public void IncompleteStrongIsLiteral()
    {
        var plan = MarkdownTyping.Plan(RenderDocument.Parse(@"\*\*hello"), 9, "*");
        Assert.Null(plan.Format);
    }

    [Fact]
    public void PasteCanRecognizeMarkup()
    {
        var plan = MarkdownTyping.Plan(RenderDocument.Parse(""), 0, "**hello**");
        Assert.NotNull(plan.Format);
        Assert.Equal("**hello**", Apply(Apply("", plan.Literal), plan.Format!));
    }

    [Fact]
    public void FormatsInsideListAndPreservesEscapedContent()
    {
        string source = @"- \*hello \[x\]";
        var plan = MarkdownTyping.Plan(RenderDocument.Parse(source), source.Length, "*");
        Assert.NotNull(plan.Format);
        Assert.Equal(@"- *hello \[x\]*", Apply(Apply(source, plan.Literal), plan.Format!));
    }

    private static string Apply(string source, ViewEditResult.Replacement edit) => source.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
}
