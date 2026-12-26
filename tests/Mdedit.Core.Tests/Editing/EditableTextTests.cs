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
}
