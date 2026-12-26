using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests;

public sealed class AsciidocEditingTests
{
    private static FormatSource Read(string text) => FormatSource.Of(AsciidocSyntax.Instance, text);

    private static void AssertLiteral(string? source, string expected)
    {
        Assert.NotNull(source);
        var doc = AsciidocSyntax.Instance.Parse(source);
        var cells = doc.Blocks.SelectMany(b => b.Runs).SelectMany(r => r.Cells).ToArray();
        Assert.Equal(expected, string.Concat(cells.Select(c => c.Text)));
        Assert.All(cells, c => Assert.Equal(InlineStyle.None, c.Style.Inline));
        Assert.Empty(doc.Blocks.SelectMany(b => b.InlineSpans));
    }

    [Theory]
    [InlineData("`word`", 1, "`new`")]
    [InlineData("----\nword\n----", 5, "----\nnew\n----")]
    public void ReplaceSelectedCode(string source, int start, string expected)
    {
        var plan = AsciidocEditing.Replace(Read(source), start, start + 4, "new");
        Assert.Null(plan.Refusal);
        Assert.Equal(expected, plan.Text);
    }

    [Fact]
    public void StyleAtReadsNestedStyles()
    {
        var style = AsciidocEditing.StyleAt(Read("*[.red]#word#*"), 9);
        Assert.True(style.Bold);
        Assert.Equal("red", style.Color);
    }

    [Fact]
    public void SelectionRemovesEmptyWrapper()
    {
        var plan = AsciidocEditing.Replace(Read("a *word* b"), 3, 7, "");
        Assert.Equal("a  b", plan.Text);
    }

    [Theory]
    [InlineData("*word", "*", "*word*")]
    [InlineData("_word", "_", "_word_")]
    [InlineData("`word", "`", "`word`")]
    [InlineData("[.red]#word", "#", "[.red]#word#")]
    public void CompletionHasLiteralUndo(string before, string typed, string expected)
    {
        var plan = AsciidocEditing.Replace(Read(before), before.Length, before.Length, typed);
        Assert.Equal(expected, plan.Text);
        AssertLiteral(plan.Literal, expected);
    }

    [Fact]
    public void PasteIsSource()
    {
        var plan = AsciidocEditing.Replace(Read("a "), 2, 2, "*word*", paste: true);
        Assert.Equal("a *word*", plan.Text);
        AssertLiteral(plan.Literal, "a *word*");
    }
    [Fact]
    public void TypingInsideAndBesideBoldKeepsBold()
    {
        var inside = AsciidocEditing.Replace(Read("*word*"), 3, 3, "x");
        Assert.Equal("*woxrd*", inside.Text);
        var beside = AsciidocEditing.Replace(Read("*word*"), 6, 6, "x");
        Assert.Equal("**word**x", beside.Text);
        Assert.True(AsciidocEditing.StyleAt(Read(beside.Text), 4).Bold);
        var spaced = AsciidocEditing.Replace(Read("*word*"), 6, 6, " ");
        Assert.Equal("*word* ", spaced.Text);
    }

    [Fact]
    public void RemovesHiddenWhitespace()
    {
        var plan = AsciidocEditing.Replace(Read("hello "), 5, 6, "");
        Assert.Equal("hello", plan.Text);
    }

    [Fact]
    public void WrappedSourceUsesLocalOffsets()
    {
        FormatSource Wrapped(string text)
        {
            const string prefix = "Header\n\n";
            return new FormatSource(text, AsciidocSyntax.Instance.Parse(prefix + text), Wrapped)
            { From = prefix.Length, At = offset => Math.Clamp(offset - prefix.Length, 0, text.Length) };
        }
        Assert.True(AsciidocEditing.StyleAt(Wrapped("*word*"), 3).Bold);
        Assert.Equal("", AsciidocEditing.Replace(Wrapped("*word*"), 1, 5, "").Text);
    }
    [Fact]
    public void DeletesSelectedTrailingBlank()
    {
        Assert.Equal("one ", AsciidocEditing.Replace(Read("one two "), 4, 8, "").Text);
    }

    [Fact]
    public void SpaceAtEndOfBoldKeepsExistingMarkup()
    {
        var plan = AsciidocEditing.Replace(Read("*hello*"), 6, 6, " ");
        Assert.Equal("*hello* ", plan.Text);
    }
}
