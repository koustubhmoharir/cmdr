using Shared.Core;

namespace Cfgedit.Core.Schema;

/// <summary>A schema document as the <see cref="SchemaResolver"/> holds it: its URI, its root instance and its source text.</summary>
public sealed class SchemaDocument
{
    internal SchemaDocument(Uri uri, Instance root, SourceText source)
    {
        Uri = uri;
        Root = root;
        Source = source;
    }

    /// <summary>The document's key: its absolute URI without the fragment.</summary>
    public Uri Uri { get; }

    /// <summary>The root value of the document, as schema validation reads it.</summary>
    public Instance Root { get; }

    /// <summary>The document's text, as parsed.</summary>
    public SourceText Source { get; }

    /// <summary>The 1-based line and 1-based UTF-16 column of an offset in <see cref="Source"/>.</summary>
    /// <param name="offset">The offset in the text. An offset past the end is the position just after the last character.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="offset"/> is negative.</exception>
    public (int Line, int Column) PositionOf(int offset)
    {
        LinePosition position = Source.GetPosition(offset);
        return (position.Line, position.Column);
    }
}
