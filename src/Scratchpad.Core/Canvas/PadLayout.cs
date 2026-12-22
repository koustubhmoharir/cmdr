using System.Collections.Immutable;

namespace Scratchpad.Core.Canvas;

/// <summary>A scratchpad as it is drawn for one state of the editor.</summary>
public sealed class PadLayout
{
    internal PadLayout(ImmutableArray<PadBlockView> blocks, PadPoint cursorCell, bool hasCaret)
    {
        Blocks = blocks;
        CursorCell = cursorCell;
        HasCaret = hasCaret;
    }

    /// <summary>The blocks in the order to draw them: that of the file, the block of the cursor last.</summary>
    public ImmutableArray<PadBlockView> Blocks { get; }

    /// <summary>The canvas cell of the cursor, or of the text cursor.</summary>
    public PadPoint CursorCell { get; }

    /// <summary>Whether the cursor is inside a text, so that <see cref="CursorCell"/> is that of a caret.</summary>
    public bool HasCaret { get; }

    /// <summary>The block with an id, or null.</summary>
    public PadBlockView? Block(int id) => Blocks.FirstOrDefault(block => block.Id == id);

    /// <summary>The block that is in front at a canvas cell, or null.</summary>
    public PadBlockView? BlockAt(PadPoint cell)
    {
        for (int index = Blocks.Length - 1; index >= 0; index--)
        {
            if (Blocks[index].Rect.Contains(cell))
            {
                return Blocks[index];
            }
        }

        return null;
    }

    /// <summary>
    /// What is drawn at a canvas cell, or null on the empty canvas. In the second column of a wide character it is that
    /// character.
    /// </summary>
    public PadCell? CellAt(PadPoint cell)
    {
        if (BlockAt(cell) is not { } block)
        {
            return null;
        }

        int column = block.Rect.X;
        foreach (PadCell drawn in block.Row(cell.Y - block.Rect.Y))
        {
            column += drawn.Width;
            if (cell.X < column)
            {
                return drawn;
            }
        }

        return null;
    }
}
