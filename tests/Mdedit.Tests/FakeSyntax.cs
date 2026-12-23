using System.Collections.Immutable;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Mdedit.Tui;

namespace Mdedit.Tests;

/// <summary>Markdown as a syntax that cannot edit the view, under another name. It records the include source of each parse.</summary>
internal sealed class FakeSyntax : IDocumentSyntax
{
    public string Name => "Fake";

    public bool CanEditView => false;

    /// <summary>The text and the include source of each parse, in order.</summary>
    public List<(string Text, IIncludeSource? Includes)> Parses { get; } = [];

    public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null)
    {
        Parses.Add((text, includes));
        return MarkdownSyntax.Instance.Parse(text, colorizer, includes);
    }

    public string CopySource(RenderDocument doc, int start, int end) => MarkdownSyntax.Instance.CopySource(doc, start, end);

    public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc) => MarkdownSyntax.Instance.Anchors(doc);

    public IReadOnlyList<InlineCodeForm> InlineCodeForms(string code, bool inTableCell, string around) =>
        MarkdownSyntax.Instance.InlineCodeForms(code, inTableCell, around);

    public ImmutableArray<InlineMark> FormatMarks(InlineFormatKind kind) => MarkdownSyntax.Instance.FormatMarks(kind);

    /// <summary>This syntax as the document window takes it.</summary>
    public DocumentLanguage Language => new(this, Shared.Tui.SyntaxHighlighting.Markdown);
}
