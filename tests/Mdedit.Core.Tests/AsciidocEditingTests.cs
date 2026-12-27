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
    private static string Marked(AsciidocPlan plan) => plan.Text.Insert(plan.Caret, "¦");

    [Theory]
    [InlineData("¦`e`", "x", "x¦``e``")]
    [InlineData("`e`¦", "x", "``e``x¦")]
    [InlineData("*a*¦", "xy", "**a**xy¦")]
    [InlineData("¦*a*", "b c", "b c¦**a**")]
    [InlineData("¦*a*", "o b", "o b¦**a**")]
    [InlineData("¦[.red]#a#", "x", "x¦[.red]##a##")]
    [InlineData("*a*¦", " x", "*a* x¦")]
    public void TypingAWordAgainstAConstrainedSpanWidensIt(string before, string typed, string after)
    {
        int at = before.IndexOf('¦');
        Assert.Equal(after, Marked(AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at, typed)));
    }

    [Theory]
    [InlineData("x¦ *a*", "x¦**a**")]
    [InlineData("*one*¦ two", "**one**¦two")]
    [InlineData("x¦ `e`", "x¦``e``")]
    [InlineData("*a*¦ *b*", "**a**¦**b**")]
    [InlineData("x¦, *a*", "x¦ *a*")]
    [InlineData("x ¦, *a*", "x ¦ *a*")]
    public void DeletingUpToAConstrainedSpanWidensIt(string before, string after)
    {
        int at = before.IndexOf('¦');
        Assert.Equal(after, Marked(AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at + 1, "")));
    }

    [Theory]
    [InlineData("x¦ *a*", "x**a**", "**a**", "*a*")]
    [InlineData("*one*¦ two", "**one**two", "**one**", "*one*")]
    public void WideningByDeletionIsSimplifiedOnceItIsRedundant(string before, string joined, string alone, string saved)
    {
        string source = before.Replace("¦", "");
        int at = before.IndexOf('¦');
        var plan = AsciidocEditing.Replace(Read(source), at, at + 1, "");
        var fragments = plan.ProjectOnto(SourceFragments.FromSaved(source));
        Assert.Equal(joined, fragments.Text);
        Assert.Empty(AsciidocNormalization.RedundantMarks(AsciidocSyntax.Instance.Parse(joined), fragments));
        int word = joined.IndexOf(alone, StringComparison.Ordinal) == 0 ? alone.Length : 0;
        fragments = fragments.Replace(word, joined.Length - alone.Length, "", SourceOrigin.Authored);
        foreach (int mark in AsciidocNormalization.RedundantMarks(AsciidocSyntax.Instance.Parse(fragments.Text), fragments))
            fragments = fragments.Replace(mark, 1, "", SourceOrigin.Generated);
        Assert.Equal(saved, fragments.Text);
    }

    [Theory]
    [InlineData("q", "¦\\*b*", "q¦\\*b*")]
    [InlineData("q", "\\¦*b*", "q¦\\*b*")]
    [InlineData("x", "* ¦[ ] o", "* [ ] x¦o")]
    [InlineData("x", "* [x¦] \\*o*", "* [x] x¦\\*o*")]
    public void TextNeverLandsInsideAnEscapeOrATaskBox(string typed, string before, string after)
    {
        int at = before.IndexOf('¦');
        Assert.Equal(after, Marked(AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at, typed)));
    }

    [Theory]
    [InlineData("`a¦b`", "`a`¦b`")]
    [InlineData("`ab¦`", "`ab`¦`")]
    [InlineData("`¦ab`", "``¦ab`")]
    [InlineData("`a ¦b`", "`a `¦b`")]
    public void ABacktickTypedInCodeStaysCode(string before, string after)
    {
        int at = before.IndexOf('¦');
        var plan = AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at, "`");
        Assert.Equal(after, Marked(plan));
        var block = Assert.Single(AsciidocSyntax.Instance.Parse(plan.Text).Blocks);
        Assert.Equal(InlineSpanKind.Code, Assert.Single(block.InlineSpans).Kind);
        Assert.Equal(before.Replace("`", "").Replace("¦", "`"), string.Concat(block.Runs.SelectMany(r => r.Cells).Select(c => c.Text)));
        Assert.Null(plan.Literal);
    }

    [Theory]
    [InlineData("*b*¦word", " ", "*b* word", "\\*b* word", 5)]
    [InlineData("_b_¦word", ",", "_b_,word", "\\_b_,word", 5)]
    public void ACompletionByTheNextCharacterHasLiteralUndo(string before, string typed, string text, string literal, int literalCaret)
    {
        int at = before.IndexOf('¦');
        var plan = AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at, typed);
        Assert.Equal((text, literal, literalCaret), (plan.Text, plan.Literal, plan.LiteralCaret));
    }

    [Theory]
    [InlineData("`¦e`", true, false, null, "*`j¦e`*")]
    [InlineData("`¦e`", false, true, null, "`_j¦e_`")]
    [InlineData("`¦e`", false, false, "red", "[.red]#`j¦e`#")]
    [InlineData("`a¦e` z", true, false, null, "*`aj¦e`* z")]
    [InlineData("a ¦b", true, false, null, "a **j¦**b")]
    public void TheCaretStaysAfterTheTypedTextWhenTheFormatWidens(string before, bool bold, bool italic, string? color, string after)
    {
        int at = before.IndexOf('¦');
        Assert.Equal(after, Marked(AsciidocEditing.Replace(Read(before.Replace("¦", "")), at, at, "j", new(bold, italic, color))));
    }

}
