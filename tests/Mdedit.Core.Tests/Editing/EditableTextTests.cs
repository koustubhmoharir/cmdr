using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests.Editing;

public sealed class EditableTextTests
{
    [Theory]
    [InlineData(false, "**", "**")]
    [InlineData(false, "_", "_")]
    [InlineData(false, "~~", "~~")]
    [InlineData(true, "*", "*")]
    [InlineData(true, "_", "_")]
    [InlineData(true, "[.red]#", "#")]
    public void Each_keystroke_preserves_the_logical_run_and_round_trips(bool adoc, string open, string close)
    {
        IDocumentSyntax syntax = adoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        const string suffix = "\n\nnext";
        string logical = "a";
        string source = open + logical + close + suffix;
        var leaf = EditableText.At(FormatSource.Of(syntax, source), open.Length + 1, adoc)!;
        var identity = leaf.Identity;
        foreach (char key in "s  b c   de ")
        {
            var transaction = leaf.Insert(key.ToString())!;
            var change = transaction.Change;
            source = source.Remove(change.Start, change.Length).Insert(change.Start, change.Text);
            logical += key;
            string body = logical.TrimEnd();
            Assert.Equal(open + body + close + logical[body.Length..] + suffix, source);
            var saved = FormatSource.Of(syntax, source);
            var mark = Assert.Single(saved.Document.Blocks[0].InlineSpans);
            Assert.Equal(body, source[mark.InnerStart..mark.InnerEnd]);
            leaf = EditableText.At(saved, change.Caret, adoc, transaction.After)!;
            Assert.Same(identity, leaf.Identity);
            Assert.Equal(logical, leaf.Text);
            Assert.Equal(logical.Length, leaf.Position);
            Assert.Equal(key == ' ', leaf.HasUnnormalizedStyle);
            Assert.Equal((open.Length, change.Caret), leaf.ActiveSpan);
        }
    }

    [Theory]
    [InlineData("*a*", "**a**x")]
    [InlineData("_a_", "__a__x")]
    [InlineData("[.red]#a#", "[.red]##a##x")]
    public void Only_unsaved_generated_widening_can_be_removed(string original, string widened)
    {
        var syntax = AsciidocSyntax.Instance;
        var plan = AsciidocEditing.Replace(FormatSource.Of(syntax, original), original.Length, original.Length, "x");
        var fragments = SourceFragments.FromSaved(original);
        foreach (var (at, value, origin) in plan.Insertions) fragments = fragments.Replace(at, 0, value, origin);
        Assert.Equal(widened, fragments.Text);
        Assert.Empty(AsciidocNormalization.RedundantMarks(syntax.Parse(widened), fragments));
        fragments = fragments.Replace(widened.Length - 1, 1, "", SourceOrigin.Authored);
        var doc = syntax.Parse(fragments.Text);
        Assert.Empty(AsciidocNormalization.RedundantMarks(doc, fragments.MarkSaved()));
        Assert.Empty(AsciidocNormalization.RedundantMarks(doc, SourceFragments.FromSaved(doc.Text)));
        foreach (int at in AsciidocNormalization.RedundantMarks(doc, fragments))
            fragments = fragments.Replace(at, 1, "", SourceOrigin.Generated);
        Assert.Equal(original, fragments.Text);
    }
    [Theory]
    [InlineData(false, "o ¦_a_", " q")]
    [InlineData(false, "o ¦**a**", " q")]
    [InlineData(true, "o ¦*a*", " q")]
    [InlineData(true, "o ¦`a`", " q")]
    [InlineData(true, "¦*a*", "q")]
    [InlineData(true, "*a*¦", "q")]
    [InlineData(true, "*a*¦ o", "q")]
    public void A_run_never_writes_a_word_against_the_span_at_its_edge(bool adoc, string marked, string typed)
    {
        IDocumentSyntax syntax = adoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        string source = marked.Replace("¦", "");
        int caret = marked.IndexOf('¦');
        var leaf = EditableText.At(FormatSource.Of(syntax, source), caret, adoc)!;
        foreach (char key in typed[..^1])
        {
            var change = leaf.Insert(key.ToString())!;
            source = source.Remove(change.Change.Start, change.Change.Length).Insert(change.Change.Start, change.Change.Text);
            leaf = EditableText.At(FormatSource.Of(syntax, source), change.Change.Caret, adoc, change.After)!;
        }
        Assert.Null(leaf.Insert(typed[^1..]));
    }

    [Theory]
    [InlineData(true, "o¦ *a*", "xy", "oxy¦ *a*")]
    [InlineData(false, "o¦ _a_", "xy", "oxy¦ _a_")]
    public void A_run_writes_text_that_stays_clear_of_its_edges(bool adoc, string marked, string typed, string expected)
    {
        IDocumentSyntax syntax = adoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        string source = marked.Replace("¦", "");
        int caret = marked.IndexOf('¦');
        EditableText? previous = null;
        foreach (char key in typed)
        {
            var change = EditableText.At(FormatSource.Of(syntax, source), caret, adoc, previous)!.Insert(key.ToString())!;
            source = source.Remove(change.Change.Start, change.Change.Length).Insert(change.Change.Start, change.Change.Text);
            (caret, previous) = (change.Change.Caret, change.After);
        }
        Assert.Equal(expected, source.Insert(caret, "¦"));
    }

    [Theory]
    [InlineData(false, "**a\\¦*b**", "q", "**aq¦\\*b**")]
    [InlineData(false, "a \\¦*", "q", "a q¦\\*")]
    [InlineData(false, "# \\¦*T", "q", "# q¦\\*T")]
    [InlineData(false, "- - t\\¦_", "q", "- - tq¦\\_")]
    [InlineData(false, "* ¦[ ] o", "x", "* [ ] x¦o")]
    [InlineData(false, "- [¦ ] \\*", "x", "- [ ] x¦\\*")]
    [InlineData(true, "* ¦[ ] o", "x", "* [ ] x¦o")]
    public void Text_never_lands_inside_an_escape_or_a_task_box(bool adoc, string marked, string typed, string expected)
    {
        IDocumentSyntax syntax = adoc ? AsciidocSyntax.Instance : MarkdownSyntax.Instance;
        string source = marked.Replace("¦", "");
        var change = EditableText.At(FormatSource.Of(syntax, source), marked.IndexOf('¦'), adoc)!.Insert(typed)!.Change;
        Assert.Equal(expected, source.Remove(change.Start, change.Length).Insert(change.Start, change.Text).Insert(change.Caret, "¦"));
    }

}
