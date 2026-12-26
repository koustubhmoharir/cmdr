using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Editing;

public sealed class MarkdownTypingTests
{
    [Theory]
    [InlineData("_word_", 6, "a", "*word*a", 7)]
    [InlineData("_word_", 0, "a", "a*word*", 1)]
    [InlineData("__word__", 8, "a", "**word**a", 9)]
    [InlineData("__word__", 0, "a", "a**word**", 1)]
    [InlineData("_Comment:_", 10, " ", "_Comment:_ ", 11)]
    [InlineData("_word_", 6, "!", "_word_!", 7)]
    [InlineData("_word_", 0, "!", "!_word_", 1)]
    [InlineData("before _word_ after", 13, "a", "before *word*a after", 14)]
    public void Typing_outside_underscore_emphasis_preserves_the_formatting(string source, int at, string typed, string expected, int caret)
    {
        MarkdownTypingPlan plan = MarkdownTyping.Plan(RenderDocument.Parse(source), at, typed);
        ViewEditResult.Replacement edit = plan.Literal;
        string actual = source.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
        Assert.Equal(expected, actual);
        var span = Assert.Single(RenderDocument.Parse(actual).Blocks.Single().InlineSpans);
        Assert.Equal(source.StartsWith("__") ? InlineSpanKind.Strong : InlineSpanKind.Emphasis, span.Kind);
        Assert.Equal(caret, edit.Caret);
        Assert.Null(plan.Format);
    }
}
