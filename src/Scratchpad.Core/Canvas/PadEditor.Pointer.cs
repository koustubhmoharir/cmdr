namespace Scratchpad.Core.Canvas;

/// <summary>
/// The mouse, on canvas cells. A press places the cursor at the level it is at: on a block, and once it is in the content of
/// one, on the items, cells or text there. A drag does what Shift+arrow does at that place, and a click goes one level in.
/// </summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// The button went down on a cell. In the content of the block that the cursor is in, the cursor goes to the item, cell or
    /// character there; elsewhere to the canvas, an edge or a block.
    /// </summary>
    public bool PressAt(PadPoint cell) => Command(Run.None, () =>
    {
        if (Cursor is not ContentCursor content || PlaceUnder(cell) is not { } at)
        {
            return Walk(cell, (Cursor as BlockBoundCursor)?.Block);
        }

        return content switch
        {
            ItemCursor item => ToItem(item, at.Place.Row, false),
            GridCursor on => ToCell(on, at.Place.Row, at.Place.Column, false),
            _ => Caret((TextCursor)content, at.Place, at.Offset, false),
        };
    });

    /// <summary>A click on the block that the cursor was on already: into it, to the item, cell or character at the cell.</summary>
    public bool ClickAt(PadPoint cell) => Command(Run.None, () =>
    {
        if (Cursor is not OnBlockCursor on || PlaceUnder(cell) is not var (place, offset))
        {
            return false;
        }

        PadRect rect = Rect(Find(on.Block)!);
        var entry = new PadPoint(on.Cell.X - rect.X, on.Cell.Y - rect.Y);
        return Select(place.Kind switch
        {
            TextPlaceKind.Item => new ItemCursor(on.Block, place.Row, place.Row) { Entry = entry },
            TextPlaceKind.Cell => new GridCursor(on.Block, place.Row, place.Column, place.Row, place.Column) { Entry = entry },
            _ => new TextCursor(on.Block, place, offset, offset, null) { Entry = entry },
        });
    });

    /// <summary>A double click in the content that the cursor is in: into the item or cell, or the word is selected.</summary>
    public bool DoubleClickAt(PadPoint cell) => Command(Run.None, () =>
    {
        if (Cursor is not ContentCursor content || PlaceUnder(cell) is not var (place, offset))
        {
            return false;
        }

        if (content is not TextCursor)
        {
            return Select(new TextCursor(content.Block, place, offset, offset, null) { Entry = content.Entry });
        }

        (int start, int end) = Graphemes.WordAt(TextOf(Find(content.Block)!, place), offset);
        return Select(new TextCursor(content.Block, place, end, start, null) { Entry = content.Entry });
    });

    /// <summary>
    /// The pointer went to a cell with the button down: the edge or the block follows it, or the selection reaches to it. The
    /// steps of one drag are one step of undo. On the canvas nothing happens.
    /// </summary>
    public bool DragTo(PadPoint cell)
    {
        // What changes nothing is no command, because that would end the undo step.
        switch (Cursor)
        {
            case EdgeCursor edge:
                return DragEdge(edge, cell);

            case OnBlockCursor on when cell != on.Cell:
                PadBlock block = Find(on.Block)!;
                var corner = new PadPoint(block.X + cell.X - on.Cell.X, block.Y + cell.Y - on.Cell.Y);
                return WithinLimits(corner)
                    && Command(Run.Moving, () => Apply(Pad.With(block with { X = corner.X, Y = corner.Y }), on with { Cell = cell }));

            case ContentCursor content when PlaceUnder(cell, beyond: true) is var (place, offset):
                return Command(Run.None, () => content switch
                {
                    ItemCursor item => ToItem(item, place.Row, true),
                    GridCursor grid => ToCell(grid, place.Row, place.Column, true),
                    _ => Caret((TextCursor)content, ((TextCursor)content).Place, offset, true),
                });

            default:
                return false;
        }
    }

    /// <summary>Whether a cell of the canvas lies in the selected text, items or grid cells.</summary>
    public bool IsSelectedAt(PadPoint cell)
    {
        if (Cursor is not ContentCursor content || PlaceUnder(cell) is not var (place, offset))
        {
            return false;
        }

        return content switch
        {
            ItemCursor item => Between(place.Row, item.Item, item.Anchor),
            GridCursor grid => grid.All || Between(place.Row, grid.Row, grid.EndRow) && Between(place.Column, grid.Column, grid.EndColumn),
            TextCursor text => text.Place == place && text.Offset != text.Anchor && Between(offset, text.Offset, text.Anchor),
            _ => false,
        };

        static bool Between(int value, int one, int other) => value >= Math.Min(one, other) && value <= Math.Max(one, other);
    }

    private bool DragEdge(EdgeCursor cursor, PadPoint cell)
    {
        PadBlock block = Find(cursor.Block)!;
        PadRect rect = Rect(block);
        PadEdges edges = rect.EdgesAt(cursor.Cell);
        (int x, int width) = Dragged(rect.X, rect.Width, cell.X, edges.HasFlag(PadEdges.Left), edges.HasFlag(PadEdges.Right));
        (int y, int height) = Dragged(rect.Y, rect.Height, cell.Y, edges.HasFlag(PadEdges.Top), edges.HasFlag(PadEdges.Bottom));
        if (width == rect.Width && height == rect.Height)
        {
            return false;
        }

        // A side that stays keeps following the content.
        PadBlock changed = width == rect.Width ? block : block with { X = x, Width = width };
        changed = height == rect.Height ? changed : changed with { Y = y, Height = height };
        return Command(Run.Resizing, () =>
        {
            Pad pad = Pad.With(changed);

            // Along the edge the cursor stays, so that it does not get onto a corner.
            return Apply(pad, cursor with { Cell = Rect(pad.Blocks[IndexOf(block.Id)]).NearestOn(edges, cursor.Cell) });
        });
    }

    // The position and size of a side after its near or far end was dragged to a position.
    private static (int Position, int Size) Dragged(int position, int size, int to, bool near, bool far)
    {
        if (far)
        {
            return (position, Math.Clamp(to - position + 1, PadLimits.MinSize, PadLimits.MaxSize));
        }

        if (!near)
        {
            return (position, size);
        }

        int end = position + size - 1;
        int next = Math.Clamp(to, end - PadLimits.MaxSize + 1, end - PadLimits.MinSize + 1);
        next = Math.Max(next, -PadLimits.MaxCoordinate);
        return (next, end - next + 1);
    }

    /// <summary>
    /// The text under a canvas cell in the content of the cursor's block, and the offset there in its source. Null on the
    /// border and outside, unless <paramref name="beyond"/> asks for the nearest, and in a grid without rows. For a cursor
    /// inside a text with <paramref name="beyond"/> the offset is one of that text.
    /// </summary>
    private (TextPlace Place, int Offset)? PlaceUnder(PadPoint cell, bool beyond = false)
    {
        if (Cursor is not BlockBoundCursor bound || Find(bound.Block) is not { } block)
        {
            return null;
        }

        BlockBody body = Body(block, Cursor);
        PadRect rect = body.Rect;
        if (!beyond && (!rect.Contains(cell) || rect.EdgesAt(cell) != PadEdges.None))
        {
            return null;
        }

        (int scrollX, int scrollY) = _scroll.Block == block.Id ? (_scroll.X, _scroll.Y) : (0, 0);
        int x = cell.X - rect.X - 1 + scrollX;
        int y = cell.Y - rect.Y - 1 + scrollY;
        TextPlace place;
        switch (block)
        {
            case ListBlock:
                place = TextPlace.Item(body.ItemAt(y));
                break;
            case GridBlock { Rows.Length: 0 }:
                return null;
            case GridBlock:
                place = TextPlace.Cell(LastAt(body.RowTops, y), LastAt(body.ColumnLefts, x));
                break;
            default:
                place = TextPlace.Whole;
                break;
        }

        if (beyond && Cursor is TextCursor inside)
        {
            place = inside.Place;
        }

        BodyUnit unit = body.Unit(place);
        string text = TextOf(block, place);
        return (place, body.Inside == place
            ? unit.Rows.SourceOffsetAt(y - unit.Top, x - unit.Left, text.Length)
            : unit.Rows.FormattedOffsetAt(y - unit.Top, x - unit.Left, text));

        // The last of the ascending starts at or before a position. The line after a row or column belongs to it.
        static int LastAt(int[] starts, int position)
        {
            int index = Array.BinarySearch(starts, position);
            return Math.Max(0, index >= 0 ? index : ~index - 1);
        }
    }
}
