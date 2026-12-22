using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core;

/// <summary>Markdown, parsed by <see cref="MdPipeline"/>. Its anchors are GitHub's (see <see cref="HeadingAnchors"/>).</summary>
public sealed class MarkdownSyntax : IDocumentSyntax
{
    private MarkdownSyntax()
    {
    }

    /// <summary>The shared instance.</summary>
    public static MarkdownSyntax Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "Markdown";

    /// <inheritdoc/>
    public bool CanEditView => true;

    /// <inheritdoc/>
    public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null) => RenderDocument.Parse(text, colorizer);

    /// <inheritdoc/>
    public string CopySource(RenderDocument doc, int start, int end) => TextExtraction.Markdown(doc, start, end);

    /// <inheritdoc/>
    public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc) => HeadingAnchors.Of(doc);
}
