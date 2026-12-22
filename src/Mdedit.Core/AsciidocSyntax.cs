using System.Collections.Immutable;
using Mdedit.Core.Asciidoc;
using Mdedit.Core.Render;

namespace Mdedit.Core;

/// <summary>
/// AsciiDoc, read by the rules of Asciidoctor and shown as written: the text is not converted, so that every shown character
/// keeps its place in the source. Its rendered view is read only. Its anchors are the ids of the document and of its sections.
/// </summary>
public sealed class AsciidocSyntax : IDocumentSyntax
{
    private AsciidocSyntax()
    {
    }

    /// <summary>The shared instance.</summary>
    public static AsciidocSyntax Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "AsciiDoc";

    /// <inheritdoc/>
    public bool CanEditView => false;

    /// <inheritdoc/>
    public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Emitter.Lower(text, colorizer, includes);
    }

    /// <summary>
    /// The source of <c>[start, end)</c> with the markup of the inline containers it is cut from added again; a range inside a
    /// table is as written. No prefix of the containers around the range is added.
    /// </summary>
    /// <inheritdoc/>
    public string CopySource(RenderDocument doc, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(doc);

        start = Math.Clamp(start, 0, doc.Text.Length);
        end = Math.Clamp(end, start, doc.Text.Length);
        foreach (RenderBlock block in doc.Blocks)
        {
            if (block.Table is not null && block.Start <= start && end <= block.End)
            {
                return doc.Text[start..end];
            }
        }

        return SpanCopy.Of(doc, start, end);
    }

    /// <inheritdoc/>
    public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);

        return doc.Anchors;
    }
}
