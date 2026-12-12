using Dbx.Core.Catalog;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>What a line of the Tables and views outline is.</summary>
internal enum OutlineLineKind
{
    /// <summary>An object: its fold glyph, kind symbol, name, and its row estimate or a filter snippet.</summary>
    Object,

    /// <summary>One metadata entry of an expanded object: its key and value.</summary>
    Metadata,

    /// <summary>A section of an expanded object: its name and count, or why it has no content.</summary>
    Section,

    /// <summary>The header of a section's table: the column names.</summary>
    TableHeader,

    /// <summary>One item of a section's table. Its cells, with their headers, are <see cref="OutlineLine.Cells"/>.</summary>
    TableRow,

    /// <summary>One line of a view's definition.</summary>
    Text,

    /// <summary>A status: loading, a failure, or a message such as not found.</summary>
    Message,
}

/// <summary>What a span of a line is, for the colour the view gives it.</summary>
internal enum OutlineRole
{
    /// <summary>A fold glyph: open or closed.</summary>
    Fold,

    /// <summary>The kind symbol of an object.</summary>
    KindSymbol,

    /// <summary>The schema and dot of a qualified object name.</summary>
    Schema,

    /// <summary>The name of an object, index, or key.</summary>
    Name,

    /// <summary>Secondary text: a metadata key, a row estimate, a filter snippet, and padding.</summary>
    Dim,

    /// <summary>A section's name and count, such as "Columns (5)", or "Definition".</summary>
    SectionName,

    /// <summary>The header row of a section's table: the column names.</summary>
    TableHeader,

    /// <summary>The name cell of a row of the Columns table.</summary>
    ColumnName,

    /// <summary>The type cell of a row of the Columns table.</summary>
    ColumnType,

    /// <summary>A value: a metadata value, a table cell, or a line of a definition.</summary>
    Value,

    /// <summary>A value that the database reports as null. The outline shows an absent value as empty, so no line uses it yet.</summary>
    Null,

    /// <summary>A status or an explanation, such as loading or not available.</summary>
    Message,

    /// <summary>The message of a failed read.</summary>
    Error,
}

/// <summary>A piece of a line's text with its role.</summary>
/// <param name="Text">The text, with control characters already replaced (see <see cref="TextWidth.Clean"/>).</param>
/// <param name="Role">The role the view colours the text by.</param>
internal sealed record OutlineSpan(string Text, OutlineRole Role);

/// <summary>
/// One visible line of the outline. The line is its spans' text in order. A line is not cut to the width here: the view scrolls
/// sideways, and <see cref="Width"/> says how wide it is.
/// </summary>
/// <param name="Kind">What the line is.</param>
/// <param name="Depth">0 for an object and for a listing status; 1 for an object's metadata, sections and messages; 2 for the content of a section.</param>
/// <param name="Object">The object the line belongs to; null for a listing status.</param>
/// <param name="Section">The section the line is or belongs to; null when the line is not part of a section.</param>
/// <param name="CanFold">True when the line can be folded: an object, and a section that has content.</param>
/// <param name="Expanded">True when the line is folded open. Meaningful only when <paramref name="CanFold"/> is true.</param>
/// <param name="Spans">The text of the line, in order.</param>
/// <param name="Cells">For a table row, each displayed cell with its column's header and its full value; null for other lines.</param>
internal sealed record OutlineLine(
    OutlineLineKind Kind,
    int Depth,
    CatalogObjectRef? Object,
    CatalogSection? Section,
    bool CanFold,
    bool Expanded,
    IReadOnlyList<OutlineSpan> Spans,
    IReadOnlyList<(string Header, string Value)>? Cells)
{
    /// <summary>The display width of the line, in columns: the sum of its spans' widths.</summary>
    public int Width => Spans.Sum(span => TextWidth.Columns(span.Text));

    /// <summary>The text of the line: its spans' text in order, as the view draws it before the cut to the width.</summary>
    public string Text => string.Concat(Spans.Select(span => span.Text));
}
