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
    private static string Typed(string marked, string typed)
    {
        string source = marked.Replace("¦", "");
        var edit = MarkdownTyping.Plan(RenderDocument.Parse(source), marked.IndexOf('¦'), typed).Literal;
        return source.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text).Insert(edit.Caret, "¦");
    }

    [Theory]
    [InlineData("\\¦*", "q", "q¦\\*")]
    [InlineData("\\¦*", "*", "\\*¦\\*")]
    [InlineData("# \\¦*T", "q", "# q¦\\*T")]
    [InlineData("- - t\\¦_", "q", "- - tq¦\\_")]
    [InlineData("* ¦[ ] o", "x", "* [ ] x¦o")]
    [InlineData("- ¦[ ] o", "x", "- [ ] x¦o")]
    [InlineData("- [ ¦] \\*o", "x", "- [ ] x¦\\*o")]
    [InlineData("`\\¦*`", "q", "`\\q¦*`")]
    [InlineData("\\\\¦x", "q", "\\\\q¦x")]
    public void Text_never_lands_inside_an_escape_or_a_task_box(string before, string typed, string after) =>
        Assert.Equal(after, Typed(before, typed));

    [Theory]
    [InlineData("`` a` ¦``", "`` a`x ¦``")]
    [InlineData("``¦ a` ``", "`` x¦a` ``")]
    [InlineData("`a ¦`", "`a x¦`")]
    public void Text_for_code_goes_among_its_characters(string before, string after) =>
        Assert.Equal(after, Typed(before, "x"));

    [Theory]
    [InlineData("`a¦b`", "``a`¦b``")]
    [InlineData("`ab¦`", "`` ab` ¦``")]
    [InlineData("`¦ab`", "`` `¦ab ``")]
    [InlineData("x ``a`¦b`` y", "x `a``¦b` y")]
    public void A_backtick_typed_in_code_stays_code(string before, string after) => Assert.Equal(after, Typed(before, "`"));

}
