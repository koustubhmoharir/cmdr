using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests;

public sealed class AsciidocStructureTests
{
    [Theory]
    [InlineData("hello world", 5, false, "hello\n\n{empty} world", 14)]
    [InlineData("hello world", 5, true, "hello +\n world", 8)]
    [InlineData("hello\r\nworld", 5, false, "hello\r\n\r\n\r\nworld", 9)]
    public void SplitsProse(string text, int at, bool hard, string expected, int caret)
    {
        var plan = AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse(text), at, hard);
        Assert.NotNull(plan);
        Assert.Equal(expected, plan.Text);
        Assert.Equal(caret, plan.Caret);
    }

    [Fact]
    public void RefusesSplitInsideFormatting()
    {
        Assert.Null(AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse("a *bold* word"), 5, false));
    }

    [Fact]
    public void ContinuesListAndTask()
    {
        var plan = AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse("* [x] hello"), 11, false);
        Assert.NotNull(plan);
        Assert.Equal("* [x] hello\n* [ ] ", plan.Text);
    }

    [Fact]
    public void JoinsParagraphs()
    {
        var plan = AsciidocStructure.Join(AsciidocSyntax.Instance.Parse("first\n\nsecond"), 7, true);
        Assert.NotNull(plan);
        Assert.Equal("first second", plan.Text);
        Assert.Equal(6, plan.Caret);
    }
    [Fact]
    public void DoesNotJoinSoftLineBreak()
    {
        Assert.Null(AsciidocStructure.Join(AsciidocSyntax.Instance.Parse("first\nsecond"), 6, true));
    }

    [Fact]
    public void HeadingEndsWithNewParagraph()
    {
        var plan = AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse("= Title"), 7, false);
        Assert.NotNull(plan);
        Assert.Equal("= Title\n\n", plan.Text);
    }

    [Fact]
    public void IndentRequiresPreviousItem()
    {
        Assert.Null(AsciidocStructure.Indent(AsciidocSyntax.Instance.Parse("* first"), 7, false));
    }

}
