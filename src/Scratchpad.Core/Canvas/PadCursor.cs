using Mdedit.Core.Editing;

namespace Scratchpad.Core.Canvas;

/// <summary>Where the cursor is. Exactly one of the derived records; all are immutable.</summary>
public abstract record PadCursor
{
    private protected PadCursor()
    {
    }
}

/// <summary>On the empty canvas.</summary>
/// <param name="Cell">The canvas cell.</param>
public sealed record CanvasCursor(PadPoint Cell) : PadCursor;

/// <summary>On the block with an id: every cursor that is not on the canvas.</summary>
/// <param name="Block">The <see cref="PadBlock.Id"/>.</param>
public abstract record BlockBoundCursor(int Block) : PadCursor;

/// <summary>On the border of a block. The sides follow from the cell, see <see cref="PadRect.EdgesAt"/>.</summary>
/// <param name="Block">The block.</param>
/// <param name="Cell">The canvas cell of the border.</param>
public sealed record EdgeCursor(int Block, PadPoint Cell) : BlockBoundCursor(Block);

/// <summary>On a block as a whole.</summary>
/// <param name="Block">The block.</param>
/// <param name="Cell">The canvas cell inside the border that the cursor came by.</param>
public sealed record OnBlockCursor(int Block, PadPoint Cell) : BlockBoundCursor(Block);

/// <summary>A cursor on or in the content of a block.</summary>
/// <param name="Block">The block.</param>
public abstract record ContentCursor(int Block) : BlockBoundCursor(Block)
{
    /// <summary>
    /// The cell of <see cref="OnBlockCursor"/> that the cursor came from, relative to the block's top left corner. Esc goes
    /// back to it.
    /// </summary>
    public PadPoint Entry { get; init; } = new(1, 1);
}

/// <summary>On a list item.</summary>
/// <param name="Block">The list.</param>
/// <param name="Item">The index of the item.</param>
/// <param name="Anchor">The item at the other end of the selection; <paramref name="Item"/> without one.</param>
public sealed record ItemCursor(int Block, int Item, int Anchor) : ContentCursor(Block);

/// <summary>On a grid cell.</summary>
/// <param name="Block">The grid.</param>
/// <param name="Row">The row of the current cell, where a selection starts.</param>
/// <param name="Column">The column of the current cell.</param>
/// <param name="EndRow">The row of the opposite corner of the selection, which extending moves.</param>
/// <param name="EndColumn">The column of the opposite corner of the selection.</param>
public sealed record GridCursor(int Block, int Row, int Column, int EndRow, int EndColumn) : ContentCursor(Block)
{
    /// <summary>
    /// Whether every cell is selected, whatever the corners say. The corners are then on the current cell, so that extending
    /// starts there.
    /// </summary>
    public bool All { get; init; }

    /// <summary>Whether the current cell is kept in view and not the opposite corner, as after a paste.</summary>
    public bool ShowsCurrent { get; init; }
}

/// <summary>The kind of text that a <see cref="TextCursor"/> is in.</summary>
public enum TextPlaceKind
{
    /// <summary>The whole text of a text block.</summary>
    Whole,

    /// <summary>A list item.</summary>
    Item,

    /// <summary>A grid cell.</summary>
    Cell,
}

/// <summary>Which text of a block: the whole text, an item or a cell.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Row">The row of a cell, or the index of an item; else 0.</param>
/// <param name="Column">The column of a cell; else 0.</param>
public readonly record struct TextPlace(TextPlaceKind Kind, int Row, int Column)
{
    /// <summary>The text of a text block.</summary>
    public static TextPlace Whole => new(TextPlaceKind.Whole, 0, 0);

    /// <summary>A list item.</summary>
    public static TextPlace Item(int index) => new(TextPlaceKind.Item, index, 0);

    /// <summary>A grid cell.</summary>
    public static TextPlace Cell(int row, int column) => new(TextPlaceKind.Cell, row, column);
}

/// <summary>Inside a text: the text cursor.</summary>
/// <param name="Block">The block.</param>
/// <param name="Place">The text.</param>
/// <param name="Offset">The caret, an offset at a grapheme boundary of the text.</param>
/// <param name="Anchor">The other end of the selection; <paramref name="Offset"/> without one.</param>
/// <param name="Wanted">The column that Up and Down keep, in the content of the block, or null.</param>
public sealed record TextCursor(int Block, TextPlace Place, int Offset, int Anchor, int? Wanted) : ContentCursor(Block)
{
    internal EditableText? Editing { get; init; }

    /// <summary>Whether this text is shown as source.</summary>
    public bool Source { get; init; }

    /// <summary>The source range of the inline span under the caret, if any.</summary>
    public (int Start, int End)? ActiveSpan { get; init; }
}
