using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>What a cell of a block's drawing is, which the view turns into colours.</summary>
public enum PadCellKind
{
    /// <summary>A border or a line of a grid.</summary>
    Border,

    /// <summary>The border and the lines of the block that the cursor is on or in.</summary>
    CursorBorder,

    /// <summary>A line at the place of the cursor itself: the side it is on, a notch, or a line around the current cell.</summary>
    CursorLine,

    /// <summary>A line around several selected cells of a grid, where it is not around the current one.</summary>
    SelectionLine,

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

    /// <summary>The bullet of the current item.</summary>
    Current = 1,

    /// <summary>The bullet of a selected item, or a selected character.</summary>
    Selected = 2,

    /// <summary>A cell of a grid's header row.</summary>
    Header = 4,

    /// <summary>A character of a caption or of an overflow mark where the border has a notch.</summary>
    Notch = 8,

    /// <summary>A character of a match of the open search that is not the active one.</summary>
    Match = 16,

    /// <summary>A character of the active match of the open search.</summary>
    ActiveMatch = 32,
}

/// <summary>One cell of a drawn row: one grapheme cluster and the columns it takes.</summary>
/// <param name="Text">The grapheme cluster.</param>
/// <param name="Width">Its columns, at least 1.</param>
/// <param name="Style">The look of the text, as mdedit styles it.</param>
/// <param name="Kind">What the cell is.</param>
/// <param name="Flags">The marks.</param>
/// <param name="Color">The name of the text's colour combination (see <see cref="PadTextColors"/>), or null.</param>
/// <param name="ActiveSpan">Whether the character is in the inline span under the caret.</param>
/// <param name="Link">The destination of the link that the character is in, or null.</param>
public readonly record struct PadCell(string Text, int Width, CellStyle Style, PadCellKind Kind, PadCellFlags Flags, string? Color = null, bool ActiveSpan = false, string? Link = null);

/// <summary>A cell that is drawn on the canvas beside a block.</summary>
/// <param name="Cell">The canvas cell.</param>
/// <param name="Drawn">What is drawn there.</param>
public readonly record struct PadTick(PadPoint Cell, PadCell Drawn);
