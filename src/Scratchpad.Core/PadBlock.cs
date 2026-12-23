using System.Collections.Immutable;

namespace Scratchpad.Core;

/// <summary>
/// A block of a scratchpad. It is immutable: a change is made with a <c>with</c> expression and given to <see cref="Pad.With"/>.
/// </summary>
/// <remarks>
/// Equality is that of records, so that two arrays with the same elements are not equal.
/// </remarks>
public abstract record PadBlock
{
    private protected PadBlock()
    {
    }

    /// <summary>A number that no other block of the scratchpad has, kept by edits. A new block gets one from <see cref="Pad.Add"/>.</summary>
    public int Id { get; init; }

    /// <summary>
    /// The block title, one line, or null. An empty caption is none: <see cref="Pad"/> makes it null.
    /// </summary>
    public string? Caption { get; init; }

    /// <summary>The column of the top left corner.</summary>
    public int X { get; init; }

    /// <summary>The row of the top left corner.</summary>
    public int Y { get; init; }

    /// <summary>The width with the border, or null for as wide as the content and the caption.</summary>
    public int? Width { get; init; }

    /// <summary>The height with the border, or null for as high as the content.</summary>
    public int? Height { get; init; }

    /// <summary>
    /// The block as it is written in the file, with the blank lines after it. The scratchpad sets it; it is not updated by a
    /// <c>with</c> expression, and <see cref="Pad.With"/> does not read it from the changed block.
    /// </summary>
    public string Source { get; internal init; } = string.Empty;
}

/// <summary>A text block: a sidebar with any AsciiDoc.</summary>
public sealed record TextBlock : PadBlock
{
    /// <summary>
    /// The lines between the delimiters, joined by line feeds and kept as written. A carriage return is a line break, which an
    /// edit makes a line feed. No lines and one empty line are both the empty text.
    /// </summary>
    public string Content { get; init; } = string.Empty;
}

/// <summary>One item of a list.</summary>
/// <param name="Level">The level, 0 for the outermost; at most one more than that of the item before.</param>
/// <param name="Text">
/// The text, lines joined by line feeds. A carriage return is a line break, which an edit makes a line feed.
/// </param>
public sealed record ListItem(int Level, string Text);

/// <summary>A list block: a bullet list.</summary>
public sealed record ListBlock : PadBlock
{
    /// <summary>The items in file order, at least one.</summary>
    public ImmutableArray<ListItem> Items { get; init; } = ImmutableArray<ListItem>.Empty;
}

/// <summary>A grid block: a table.</summary>
public sealed record GridBlock : PadBlock
{
    /// <summary>
    /// The width of each column's text, or null for a column as wide as its text. There is at least one column.
    /// </summary>
    public ImmutableArray<int?> ColumnWidths { get; init; } = ImmutableArray<int?>.Empty;

    /// <summary>
    /// The rows, each with one text per column; lines are joined by line feeds. A carriage return is a line break, which an
    /// edit makes a line feed.
    /// </summary>
    public ImmutableArray<ImmutableArray<string>> Rows { get; init; } = ImmutableArray<ImmutableArray<string>>.Empty;

    /// <summary>Whether the first row is a header.</summary>
    public bool HasHeader { get; init; }
}
