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
        string? clean = caption is null ? null : Clean(caption).Replace('\n', ' ');
        clean = string.IsNullOrEmpty(clean) ? null : clean;
        return ChangeFrame(block => block with { Caption = clean });
    }

    /// <summary>Removes the given width and height of the block that the cursor is on or in.</summary>
    public bool FitToContent() => ChangeFrame(block => block with { Width = null, Height = null });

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
