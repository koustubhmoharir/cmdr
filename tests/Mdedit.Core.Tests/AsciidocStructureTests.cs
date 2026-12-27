using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests;

public sealed class AsciidocStructureTests
{
    [Theory]
    [InlineData("hello world", 5, false, "hello\n\n{empty} world", 14)]
    [InlineData("hello world", 5, true, "hello +\n world", 8)]
    [InlineData("hello\r\nworld", 5, false, "hello\r\n\r\nworld", 9)]
    public void SplitsProse(string text, int at, bool hard, string expected, int caret)
    {
        var plan = AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse(text), at, hard);
        Assert.NotNull(plan);
        Assert.Equal(expected, plan.Text);
        Assert.Equal(caret, plan.Caret);
    }

    private static AsciidocPlan? Enter(string marked, bool hard = false) =>
        AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse(marked.Replace("¦", "")), marked.IndexOf('¦'), hard);

    private static void Splits(string marked, string expected, bool hard = false)
    {
        var plan = Enter(marked, hard);
        Assert.NotNull(plan);
        Assert.Equal(expected, plan.Text.Insert(plan.Caret, "¦"));
    }

    [Theory]
    [InlineData("a *o¦ne* b", "a *o*\n\n*¦ne* b")]
    [InlineData("a _o¦ne_ b", "a _o_\n\n_¦ne_ b")]
    [InlineData("a #o¦ne# b", "a #o#\n\n#¦ne# b")]
    [InlineData("a `o¦ne` b", "a `o`\n\n`¦ne` b")]
    [InlineData("a [.red]#te¦xt# b", "a [.red]#te#\n\n[.red]#¦xt# b")]
    [InlineData("a *_o¦ne_* b", "a *_o_*\n\n*_¦ne_* b")]
    [InlineData("*on ¦e*", "*on* \n\n*¦e*")]
    [InlineData("a *¦one* b", "a \n\n*¦one* b")]
    [InlineData("a *one¦* b", "a *one*\n\n{empty}¦ b")]
    [InlineData("a *o¦ne*\r\n", "a *o*\r\n\r\n*¦ne*\r\n")]
    [InlineData("* *a¦b*", "* *a*\n* *¦b*")]
    [InlineData("== *a¦b*", "== *a*\n\n== *¦b*")]
    public void SplitsFormattedPhrases(string marked, string expected) => Splits(marked, expected);

    [Theory]
    [InlineData("a link:page.adoc[li¦nk] b")]
    [InlineData("a https://x.org[li¦nk] b")]
    [InlineData("a <<id,li¦nk>> b")]
    [InlineData("a image:p.png[a¦lt] b")]
    [InlineData("a footnote:[no¦te] b")]
    public void RefusesSplitInsideLinksAndMacros(string marked)
    {
        Assert.Null(Enter(marked));
        Assert.Null(Enter(marked, hard: true));
    }

    [Theory]
    [InlineData("one ¦* two", "one \n\n{empty}¦* two")]
    [InlineData("one ¦== two", "one \n\n{empty}¦== two")]
    [InlineData("one ¦. two", "one \n\n{empty}¦. two")]
    [InlineData("one ¦- two", "one \n\n{empty}¦- two")]
    [InlineData("one ¦1. two", "one \n\n{empty}¦1. two")]
    [InlineData("one ¦|===", "one \n\n{empty}¦|===")]
    [InlineData("one ¦----", "one \n\n{empty}¦----")]
    [InlineData("one ¦.Title", "one \n\n{empty}¦.Title")]
    [InlineData("one ¦// c", "one \n\n{empty}¦// c")]
    [InlineData("one¦ two", "one\n\n{empty}¦ two")]
    [InlineData("one ¦two", "one \n\n¦two")]
    [InlineData("one ¦*two*", "one \n\n¦*two*")]
    [InlineData("one\r\n¦* two", "one\r\n\r\n{empty}¦* two")]
    [InlineData("* one ¦- two", "* one \n* ¦- two")]
    public void ProtectsTextThatWouldStartABlock(string marked, string expected) => Splits(marked, expected);

    [Fact]
    public void RefusesWhatNoPrefixKeepsAsText() => Assert.Null(Enter("one ¦term:: x"));

    [Theory]
    [InlineData("one¦\ntwo", "one\n\n¦two")]
    [InlineData("one\n¦two", "one\n\n¦two")]
    [InlineData("one¦ +\ntwo", "one\n\n¦two")]
    [InlineData("one +\n¦two", "one\n\n¦two")]
    [InlineData("one¦ +\r\ntwo", "one\r\n\r\n¦two")]
    [InlineData("*one¦ +\ntwo*", "*one*\n\n*¦two*")]
    [InlineData("* one¦ +\ntwo", "* one\n* ¦two")]
    [InlineData("* one\n¦two", "* one\n* ¦two")]
    public void ReplacesALineBreakWithTheSeparator(string marked, string expected) => Splits(marked, expected);

    [Theory]
    [InlineData("== a¦b", "== a\n\n== ¦b")]
    [InlineData("=== a¦b\r\n", "=== a\r\n\r\n=== ¦b\r\n")]
    public void SplitsAHeading(string marked, string expected)
    {
        Splits(marked, expected);
        Splits(marked, expected, hard: true);
    }

    [Theory]
    [InlineData("term¦:: x")]
    [InlineData("te¦rm:: x")]
    public void LeavesADescriptionTermToTheSourceEditor(string marked) => Assert.Null(Enter(marked));

    [Theory]
    [InlineData("* one¦", "* one +\n¦")]
    [InlineData("* one¦\r\n* two", "* one +\r\n¦\r\n* two")]
    [InlineData("____\nab¦\n____", "____\nab +\n¦\n____")]
    [InlineData("one ¦* two", "one  +\n¦* two")]
    [InlineData("a *o¦ne* b", "a *o +\n¦ne* b")]
    [InlineData("a _o¦ne_ b", "a _o +\n¦ne_ b")]
    [InlineData("a `o¦ne` b", "a `o +\n¦ne` b")]
    [InlineData("a *one¦* b", "a *one* +\n¦ b")]
    [InlineData("one¦\ntwo", "one +\n¦two")]
    public void WritesAHardBreak(string marked, string expected) => Splits(marked, expected, hard: true);

    [Fact]
    public void RefusesAnUnwrapThatDoesNotReadAsOne()
    {
        var plan = AsciidocStructure.Join(AsciidocSyntax.Instance.Parse("* one\n* two\n+\n----\nx\n----"), 8, true);
        Assert.NotNull(plan?.Refusal);
    }

    [Fact]
    public void ContinuesListAndTask()
    {
        var plan = AsciidocStructure.Enter(AsciidocSyntax.Instance.Parse("* [x] hello"), 11, false);
        Assert.NotNull(plan);
        Assert.Equal("* [x] hello\n* [ ] {empty}", plan.Text);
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

    [Theory]
    [InlineData("* one¦", "* one\n* ¦{empty}")]
    [InlineData("* one¦\r\n* two", "* one\r\n* ¦{empty}\r\n* two")]
    [InlineData(". one¦", ". one\n. ¦{empty}")]
    [InlineData("1. one¦", "1. one\n2. ¦{empty}")]
    [InlineData("- one¦", "- one\n- ¦{empty}")]
    [InlineData("* a\n** one¦", "* a\n** one\n** ¦{empty}")]
    [InlineData("* [ ] one¦", "* [ ] one\n* [ ] ¦{empty}")]
    [InlineData("* ¦one", "* {empty}\n* ¦one")]
    public void AnItemMadeWithoutTextHoldsAnEmptyAttribute(string marked, string expected) => Splits(marked, expected);

    [Theory]
    [InlineData("* one\n* ¦{empty}", "* one\n\n¦")]
    [InlineData("* one\r\n* ¦{empty}", "* one\r\n\r\n¦")]
    [InlineData("* one\n* ¦{empty}\n* two", "* one\n\n¦\n\n* two")]
    [InlineData("* ¦{empty}", "¦")]
    public void EnterOnAnEmptyItemEndsTheList(string marked, string expected) => Splits(marked, expected);

    [Theory]
    [InlineData("* one +\n¦two", "* one¦two")]
    [InlineData("* one +\r\n¦two", "* one¦two")]
    [InlineData("* *one +\n¦two*", "* *one¦two*")]
    public void BackspaceAfterAHardBreakInAnItemRemovesIt(string marked, string expected)
    {
        var plan = AsciidocStructure.Join(AsciidocSyntax.Instance.Parse(marked.Replace("¦", "")), marked.IndexOf('¦'), true);
        Assert.NotNull(plan);
        Assert.Null(plan.Refusal);
        Assert.Equal(expected, plan.Text.Insert(plan.Caret, "¦"));
    }

    [Theory]
    [InlineData("* ¦one\n* two", "¦one\n\n* two")]
    [InlineData("* one\n* ¦two", "* one\n\n¦two")]
    [InlineData("* one\n* ¦two\n* three", "* one\n\n¦two\n\n* three")]
    [InlineData("* one\r\n* ¦two\r\n* three", "* one\r\n\r\n¦two\r\n\r\n* three")]
    [InlineData(". one\n. ¦two\n. three", ". one\n\n¦two\n\n. three")]
    [InlineData("1. one\n2. ¦two", "1. one\n\n¦two")]
    [InlineData("- one\n- ¦two", "- one\n\n¦two")]
    [InlineData("* one\n* [ ] ¦two", "* one\n\n¦two")]
    [InlineData("* one\n* ¦two\nmore\n* three", "* one\n\n¦two\nmore\n\n* three")]
    [InlineData("* one\n* ¦== x", "* one\n\n{empty}¦== x")]
    [InlineData("* one\n* ¦two\n** child", "* one\n\n¦two\n\n** child")]
    [InlineData("* one\n* ¦two\n** child\n* three", "* one\n\n¦two\n\n* child\n* three")]
    [InlineData("* one\n* ¦two\n** child\n*** grand\n* three", "* one\n\n¦two\n\n* child\n** grand\n* three")]
    public void BackspaceAtTheStartOfAnItemUnwrapsIt(string marked, string expected)
    {
        var plan = AsciidocStructure.Join(AsciidocSyntax.Instance.Parse(marked.Replace("¦", "")), marked.IndexOf('¦'), true);
        Assert.NotNull(plan);
        Assert.Null(plan.Refusal);
        Assert.Equal(expected, plan.Text.Insert(plan.Caret, "¦"));
    }

    [Theory]
    // The first item has none before it to move under.
    [InlineData("* one\n* two", "* one\n* two", false, "* one\n* two", "")]
    [InlineData("* one\n* two\n* three", "* two\n* three", false, "* one\n** two\n** three", "6,12")]
    [InlineData("* one\n** two\n** three", "** two\n** three", true, "* one\n* two\n* three", "6,13")]
    [InlineData("* one\n* two", "* one", false, "* one\n* two", "")]
    public void TheItemsOfASelectionChangeTheirLevel(string text, string selected, bool backwards, string expected, string markers)
    {
        int from = text.IndexOf(selected, StringComparison.Ordinal);
        var result = AsciidocStructure.IndentItems(AsciidocSyntax.Instance.Parse(text), from, from + selected.Length, backwards);
        Assert.NotNull(result);
        Assert.Equal(expected, result.Value.Text);
        Assert.Equal(markers, string.Join(',', result.Value.Markers));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("intro\n\n* one")]
    public void ASelectionWithOtherLinesHasNoLevel(string text) =>
        Assert.Null(AsciidocStructure.IndentItems(AsciidocSyntax.Instance.Parse(text), 0, text.Length, false));

    [Theory]
    [InlineData("* a\n* ¦{empty}", true, "* a")]
    [InlineData("* a\r\n* ¦{empty}", true, "* a")]
    [InlineData("* a\n* ¦{empty}\n* b", false, "* a\n* b")]
    [InlineData("* a\n* ¦{empty}", false, null)]
    public void AnEmptyItemIsRemoved(string marked, bool backward, string? expected)
    {
        int at = marked.IndexOf('¦');
        string text = marked.Remove(at, 1);
        var prefix = AsciidocStructure.EmptyPrefix(text, at, asciidoc: true);
        Assert.NotNull(prefix);
        var removal = AsciidocStructure.EmptyRemoval(text, at, prefix, backward);
        Assert.Equal(expected, removal is var (start, end) ? text.Remove(start, end - start) : null);
    }
}
