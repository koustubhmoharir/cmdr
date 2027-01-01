using System.Collections.Immutable;

namespace Scratchpad.Core.Canvas;

/// <summary>Commands that make, remove and change blocks.</summary>
public sealed partial class PadEditor
{
    /// <summary>A new, empty text block at the canvas cell, with the cursor inside.</summary>
    public bool NewText() => NewBlock(new TextBlock(), TextPlace.Whole);

    /// <summary>A new list of one empty item at the canvas cell, with the cursor inside.</summary>
    public bool NewList() => NewBlock(new ListBlock { Items = [new ListItem(0, string.Empty)] }, TextPlace.Item(0));

    /// <summary>A new grid of 2 columns and 2 rows at the canvas cell, with the cursor in its first cell.</summary>
    public bool NewGrid()
    {
        ImmutableArray<string> row = [string.Empty, string.Empty];
        var grid = new GridBlock { ColumnWidths = [NewColumnWidth, NewColumnWidth], Rows = [row, row] };
        return NewBlock(grid, TextPlace.Cell(0, 0));
    }

    /// <summary>A new item or grid row below the cursor's, or above it; a row also from inside a cell.</summary>
    public bool Insert(bool above = false) => Cursor switch
    {
        ItemCursor item => Command(Run.None, () => InsertItem(item, above)),
        GridCursor or TextCursor { Place.Kind: TextPlaceKind.Cell } => OnCell((grid, cell) =>
            InsertRow(grid, above ? cell.Row : cell.Row + 1, cell.Column, cell.Entry)),

        // A grid without rows has no cell to add one from.
        OnBlockCursor on when Find(on.Block) is GridBlock { Rows.Length: 0 } grid =>
            Command(Run.None, () => InsertRow(grid, 0, 0, new PadPoint(1, 1))),
        _ => false,
    };

    /// <summary>Sets the caption of the block that the cursor is on or in; an empty one is none.</summary>
    public bool SetCaption(string? caption)
    {
        string? clean = caption is null ? null : CaptionOf(caption);
        return ChangeFrame(block => block with { Caption = clean });
    }

    // A caption is one line of plain text; an empty one is no caption.
    private static string? CaptionOf(string text)
    {
        string clean = Clean(text).Replace('\n', ' ');
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>Removes the given width and height of the block that the cursor is on or in.</summary>
    public bool FitToContent() => ChangeFrame(block => block with { Width = null, Height = null });

    /// <summary>Whether the cursor is on a right or bottom edge, where Shift+Enter fits the block to its content.</summary>
    public bool CanFitEdge => Cursor is EdgeCursor edge && Find(edge.Block) is { } block
        && (Rect(block).EdgesAt(edge.Cell) & (PadEdges.Right | PadEdges.Bottom)) != 0;

    /// <summary>
    /// Fits the block on the cursor's right or bottom edge to its content: the width on a right edge, the height on a bottom edge, and on a
    /// corner the width first, so that the height is that of the content at it. One undo step, and the cursor stays on its edge. False where
    /// the cursor is not on such an edge, or nothing changes.
    /// </summary>
    public bool FitEdge()
    {
        if (!CanFitEdge)
        {
            return false;
        }

        PadPoint cell = ((EdgeCursor)Cursor).Cell;
        return ChangeFrame(block => FitEdges(block, cell));
    }

    /// <summary>
    /// The block with the sides at <paramref name="cell"/> fitted. A block that fits within the most a fit gives follows its content again;
    /// a larger one is given the most, and its content wraps or scrolls in it.
    /// </summary>
    private PadBlock FitEdges(PadBlock block, PadPoint cell)
    {
        PadEdges edges = Rect(block).EdgesAt(cell);
        if ((edges & PadEdges.Right) != 0)
        {
            // Laid out without a width, so that the natural width is the content's, caption included.
            int natural = Rect(block with { Width = null }).Width;
            block = block with { Width = natural <= PadLimits.MaxFitWidth ? null : PadLimits.MaxFitWidth };
        }

        if ((edges & PadEdges.Bottom) != 0)
        {
            // At the width the block has now, which the step above may have set.
            int natural = Rect(block with { Height = null }).Height;
            block = block with { Height = natural <= PadLimits.MaxFitHeight ? null : PadLimits.MaxFitHeight };
        }

        return block;
    }

    private bool ChangeFrame(Func<PadBlock, PadBlock> change) => Cursor is BlockBoundCursor && Command(Run.None, () =>
    {
        PadBlock block = Find(((BlockBoundCursor)Cursor).Block)!;
        PadBlock changed = change(block);
        if (changed == block)
        {
            return false;
        }

        PadEdges edges = Cursor is EdgeCursor held ? Rect(block).EdgesAt(held.Cell) : PadEdges.None;
        Pad pad = Pad.With(changed);
        PadRect rect = Rect(pad.Blocks[IndexOf(block.Id)]);

        // A cursor in the content stays where it is in the text.
        PadCursor cursor = Cursor switch
        {
            EdgeCursor edge => edge with { Cell = rect.NearestOn(edges, edge.Cell) },
            OnBlockCursor on => on with { Cell = rect.NearestInner(on.Cell) },
            var content => content,
        };
        return Apply(pad, cursor);
    });

    private bool NewBlock(PadBlock block, TextPlace place) =>
        Cursor is CanvasCursor canvas && Command(Run.None, () => AddBlock(canvas, block, place));

    /// <summary>Makes a block whose first content cell is at the cursor, and goes into its text.</summary>
    private bool AddBlock(CanvasCursor canvas, PadBlock block, TextPlace place)
    {
        var corner = new PadPoint(canvas.Cell.X - 1, canvas.Cell.Y - 1);
        if (!WithinLimits(corner))
        {
            return false;
        }

        List<Step> redo = _redo;
        int depth = _undo.Count;
        Pad pad = Pad.Add(block with { X = corner.X, Y = corner.Y });
        PadBlock added = pad.Blocks[^1];
        string text = TextOf(added, place);
        if (!Apply(pad, new TextCursor(added.Id, place, text.Length, text.Length, null)))
        {
            return false;
        }

        _fresh = text.Length == 0 ? new Fresh(added.Id, depth, redo) : null;
        return true;
    }

    private bool RemoveBlock(OnBlockCursor cursor)
    {
        Pad pad = Pad.Remove(cursor.Block);
        if (!Apply(pad, new CanvasCursor(cursor.Cell)))
        {
            return false;
        }

        // Another block can be at the cell.
        Cursor = PlaceOn(Limited(cursor.Cell), null);
        _undo[^1] = _undo[^1] with { CursorAfter = Cursor };
        _entered = null;
        return true;
    }
}
