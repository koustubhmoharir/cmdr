using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>What a cell of a block's drawing is, which the view turns into colours.</summary>
public enum PadCellKind
{
    /// <summary>A border or a line of a grid.</summary>
    Border,

    /// <summary>A side of the border that shows where the cursor is.</summary>
    CursorBorder,

    /// <summary>The caption in the top border.</summary>
    Caption,

    /// <summary>The bullet of an item, or the mark in a border of rows that do not fit.</summary>
    Marker,

    /// <summary>Formatted content and the blanks around it.</summary>
    Content,

    /// <summary>The source of the text that the cursor is inside.</summary>
    Source,
}

/// <summary>Marks on a cell of the current block.</summary>
[Flags]
public enum PadCellFlags
{
    /// <summary>No mark.</summary>
    None = 0,

    /// <summary>A cell of the current item or grid cell.</summary>
    Current = 1,

    /// <summary>A cell of a selected item, grid cell or character.</summary>
    Selected = 2,

    /// <summary>A cell of a grid's header row.</summary>
    Header = 4,
}

/// <summary>One cell of a drawn row: one grapheme cluster and the columns it takes.</summary>
/// <param name="Text">The grapheme cluster.</param>
/// <param name="Width">Its columns, at least 1.</param>
/// <param name="Style">The look of the text, as mdedit styles it.</param>
/// <param name="Kind">What the cell is.</param>
/// <param name="Flags">The marks.</param>
public readonly record struct PadCell(string Text, int Width, CellStyle Style, PadCellKind Kind, PadCellFlags Flags);
