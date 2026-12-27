namespace Scratchpad.Core.Canvas;

/// <summary>Cursor movement, and resizing and moving blocks.</summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// An arrow, with <paramref name="extend"/> for Shift+arrow: on an edge it resizes, on a block it moves it, elsewhere it
    /// extends the selection. On the canvas it goes <paramref name="cells"/> cells, but no further than the edge of a block.
    /// </summary>
    public bool Move(PadDirection direction, bool extend = false, int cells = 1) => Cursor switch
    {
        CanvasCursor canvas => !extend && Command(Run.None, () => Walk(Ahead(canvas.Cell, direction, cells), null)),
        EdgeCursor edge => extend
            ? Command(Run.Resizing, () => Resize(edge, direction))
            : Command(Run.None, () => Walk(edge.Cell.Step(direction), edge.Block)),
        OnBlockCursor on => extend
            ? Command(Run.Moving, () => MoveBlock(on, direction))
            : Command(Run.None, () => ToEdge(on, direction)),
        ItemCursor item => Command(Run.None, () => MoveOnItems(item, direction, extend)),
        GridCursor cell => Command(Run.None, () => MoveOnCells(cell, direction, extend)),
        _ => Command(Run.None, () => MoveCaret((TextCursor)Cursor, direction, extend)),
    };

    /// <summary>The cursor at a canvas cell, as a click places it.</summary>
    public bool PlaceAt(PadPoint cell) => Command(Run.None, () => Walk(cell, (Cursor as BlockBoundCursor)?.Block));

    /// <summary>The cursor on the block with an id, as the outline does it.</summary>
    public bool GoTo(int id) => Command(Run.None, () => Find(id) is { } block && Select(OnFirstCell(block)));

    /// <summary>
    /// Puts back a cursor that was kept, or the nearest one that there is now; <paramref name="cell"/> is where it was on the
    /// canvas, for a cursor whose block is gone.
    /// </summary>
    public bool MoveTo(PadCursor cursor, PadPoint cell)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        return Command(Run.None, () => Select(Valid(cursor, cell)));
    }

    /// <summary>Ctrl+A: the whole text or all items, with the cursor at the end, or all cells, with the current one kept.</summary>
    public bool SelectAll() => Command(Run.None, () => Cursor switch
    {
        TextCursor text => Select(text with
        {
            Anchor = 0,
            Offset = TextOf(Find(text.Block)!, text.Place).Length,
            Wanted = null,
        }),
        ItemCursor item => Select(item with { Anchor = 0, Item = ((ListBlock)Find(item.Block)!).Items.Length - 1 }),
        GridCursor cell => Select(At(cell, cell.Row, cell.Column) with { All = true }),
        _ => false,
    });

    /// <summary>
    /// Ctrl+arrow: the nearest block in a direction, or back where a jump in the opposite direction came from. Inside a text,
    /// Left and Right move by word, and <paramref name="extend"/> selects.
    /// </summary>
    public bool Jump(PadDirection direction, bool extend = false)
    {
        if (Cursor is TextCursor text)
        {
            return direction is PadDirection.Left or PadDirection.Right
                && Command(Run.None, () => MoveWord(text, direction == PadDirection.Right, extend));
        }

        return !extend && Command(Run.None, () => JumpTo(direction), jump: true);
    }

    /// <summary>Home: the first item, the first cell of the row, or the start of the shown row.</summary>
    public bool Home(bool extend = false) => Command(Run.None, () => Cursor switch
    {
        ItemCursor item => ToItem(item, 0, extend),
        GridCursor cell => ToCell(cell, extend ? cell.EndRow : cell.Row, 0, extend),
        TextCursor text => ToRowEnd(text, end: false, extend),
        _ => false,
    });

    /// <summary>End: the last item, the last cell of the row, or the end of the shown row.</summary>
    public bool End(bool extend = false) => Command(Run.None, () => Cursor switch
    {
        ItemCursor item => ToItem(item, int.MaxValue, extend),
        GridCursor cell => ToCell(cell, extend ? cell.EndRow : cell.Row, int.MaxValue, extend),
        TextCursor text => ToRowEnd(text, end: true, extend),
        _ => false,
    });

    /// <summary>Ctrl+Home: the first item or cell, or the start of the text.</summary>
    public bool ToStart(bool extend = false) => Command(Run.None, () => Cursor switch
    {
        ItemCursor item => ToItem(item, 0, extend),
        GridCursor cell => ToCell(cell, 0, 0, extend),
        TextCursor text => Caret(text, text.Place, 0, extend),
        _ => false,
    });

    /// <summary>Ctrl+End: the last item or cell, or the end of the text.</summary>
    public bool ToEnd(bool extend = false) => Command(Run.None, () => Cursor switch
    {
        ItemCursor item => ToItem(item, int.MaxValue, extend),
        GridCursor cell => ToCell(cell, int.MaxValue, int.MaxValue, extend),
        TextCursor text => Caret(text, text.Place, int.MaxValue, extend),
        _ => false,
    });

    /// <summary>PageUp inside a text: up by the shown rows of the block.</summary>
    public bool PageUp(bool extend = false) => Page(-1, extend);

    /// <summary>PageDown inside a text.</summary>
    public bool PageDown(bool extend = false) => Page(1, extend);

    /// <summary>One level in: from an edge onto the block, from there into the content, and in a text a new line.</summary>
    public bool Enter() => Reversibly(() => Command(Run.None, () => Cursor switch
    {
        EdgeCursor edge => Select(new OnBlockCursor(edge.Block, Rect(Find(edge.Block)!).NearestInner(edge.Cell))),
        OnBlockCursor on => Into(on),
        ItemCursor item => Inside(TextPlace.Item(item.Item), item),
        GridCursor cell => Inside(TextPlace.Cell(cell.Row, cell.Column), cell),
        TextCursor text => EnterInside(text),
        _ => false,
    }));

    /// <summary>One level out, the reverse of <see cref="Enter"/>.</summary>
    public bool Esc() => Command(Run.None, () => Cursor switch
    {
        TextCursor { Place.Kind: TextPlaceKind.Item } text =>
            Select(new ItemCursor(text.Block, text.Place.Row, text.Place.Row) { Entry = text.Entry }),
        TextCursor { Place.Kind: TextPlaceKind.Cell } text =>
            Select(new GridCursor(text.Block, text.Place.Row, text.Place.Column, text.Place.Row, text.Place.Column) { Entry = text.Entry }),
        ContentCursor content => ToBlock(content),
        _ => false,
    });

    /// <summary>
    /// Tab, or Shift+Tab with <paramref name="back"/>: the level of items, the indentation of the lines of a text block, the
    /// next cell of a grid, and outside of these the next block.
    /// </summary>
    public bool Tab(bool back = false) => Command(Run.None, () => Cursor switch
    {
        ItemCursor item => ChangeLevel(item.Item, item.Anchor, back ? -1 : 1),
        GridCursor cell => NextCell(cell, back),
        TextCursor { Place.Kind: TextPlaceKind.Item } text => ChangeLevel(text.Place.Row, text.Place.Row, back ? -1 : 1),
        TextCursor { Place.Kind: TextPlaceKind.Cell } text => NextCellInside(text, back),
        TextCursor text => LevelItems(text, back) ?? Indent(text, back),
        _ => NextBlock(back),
    });

    private bool Select(PadCursor cursor)
    {
        // No caret in formatted text is in a marker.
        if (cursor is TextCursor { Source: false } caret && caret.Offset == caret.Anchor && Placed(caret, caret.Offset) is var stop)
        {
            cursor = caret with { Offset = stop, Anchor = stop };
        }

        if (cursor == Cursor)
        {
            return false;
        }

        if (cursor is TextCursor changed && (Cursor is not TextCursor previous || changed.Offset != previous.Offset || changed.Anchor != previous.Anchor || changed.Place != previous.Place || changed.Block != previous.Block || changed.Source != previous.Source))
        {
            _typingStyle = null;
            cursor = changed with { Editing = null };
        }

        Cursor = cursor;
        return true;
    }

    private bool Walk(PadPoint cell, int? current)
    {
        PadCursor cursor = PlaceOn(cell, current);
        return (cursor is not CanvasCursor || WithinLimits(cell)) && Select(cursor);
    }

    // The cell some cells ahead, or the first one before that which is on a block.
    private PadPoint Ahead(PadPoint cell, PadDirection direction, int cells)
    {
        PadPoint next = cell.Step(direction);
        while (--cells > 0 && BlockAt(next, null) is null && WithinLimits(next.Step(direction)))
        {
            next = next.Step(direction);
        }

        return next;
    }

    private bool ToEdge(OnBlockCursor on, PadDirection direction)
    {
        PadRect rect = Rect(Find(on.Block)!);
        PadPoint cell = direction switch
        {
            PadDirection.Left => new PadPoint(rect.X, on.Cell.Y),
            PadDirection.Right => new PadPoint(rect.Right, on.Cell.Y),
            PadDirection.Up => new PadPoint(on.Cell.X, rect.Y),
            _ => new PadPoint(on.Cell.X, rect.Bottom),
        };
        return Select(new EdgeCursor(on.Block, cell));
    }

    private bool Resize(EdgeCursor cursor, PadDirection direction)
    {
        PadBlock block = Find(cursor.Block)!;
        PadRect rect = Rect(block);
        PadEdges edges = rect.EdgesAt(cursor.Cell);
        bool sideways = direction is PadDirection.Left or PadDirection.Right;
        bool forward = direction is PadDirection.Right or PadDirection.Down;
        PadEdges near = sideways ? PadEdges.Left : PadEdges.Top;
        PadEdges far = sideways ? PadEdges.Right : PadEdges.Bottom;
        if ((edges & (near | far)) == 0)
        {
            return false;
        }

        // The near side moves the position too.
        bool moves = (edges & near) != 0;
        int size = (sideways ? rect.Width : rect.Height) + (forward == moves ? -1 : 1);
        int position = (sideways ? block.X : block.Y) + (moves ? forward ? 1 : -1 : 0);
        if (size is < PadLimits.MinSize or > PadLimits.MaxSize || Math.Abs(position) > PadLimits.MaxCoordinate)
        {
            return false;
        }

        PadBlock changed = sideways ? block with { Width = size, X = position } : block with { Height = size, Y = position };
        Pad pad = Pad.With(changed);
        PadRect next = Rect(pad.Blocks[IndexOf(block.Id)]);
        return Apply(pad, cursor with { Cell = next.NearestOn(edges, cursor.Cell.Step(direction)) });
    }

    private bool MoveBlock(OnBlockCursor cursor, PadDirection direction)
    {
        PadBlock block = Find(cursor.Block)!;
        PadPoint corner = new PadPoint(block.X, block.Y).Step(direction);
        return WithinLimits(corner)
            && Apply(Pad.With(block with { X = corner.X, Y = corner.Y }), cursor with { Cell = cursor.Cell.Step(direction) });
    }

    private bool MoveOnItems(ItemCursor cursor, PadDirection direction, bool extend)
    {
        var list = (ListBlock)Find(cursor.Block)!;
        int item = cursor.Item;
        int level = list.Items[item].Level;
        switch (direction)
        {
            case PadDirection.Up:
                return ToItem(cursor, item - 1, extend);
            case PadDirection.Down:
                return ToItem(cursor, item + 1, extend);
            case PadDirection.Left when !extend:
                int parent = item - 1;
                while (parent >= 0 && list.Items[parent].Level >= level)
                {
                    parent--;
                }

                return parent >= 0 && ToItem(cursor, parent, false);
            case PadDirection.Right when !extend:
                return item + 1 < list.Items.Length && list.Items[item + 1].Level > level && ToItem(cursor, item + 1, false);
            default:
                return false;
        }
    }

    private bool ToItem(ItemCursor cursor, int item, bool extend)
    {
        item = Math.Clamp(item, 0, ((ListBlock)Find(cursor.Block)!).Items.Length - 1);
        return Select(cursor with { Item = item, Anchor = extend ? cursor.Anchor : item });
    }

    private bool MoveOnCells(GridCursor cursor, PadDirection direction, bool extend)
    {
        PadPoint from = extend ? new PadPoint(cursor.EndColumn, cursor.EndRow) : new PadPoint(cursor.Column, cursor.Row);
        PadPoint cell = from.Step(direction);
        return ToCell(cursor, cell.Y, cell.X, extend);
    }

    // Extending moves the opposite corner of the selection: the cell where it started stays the current one.
    private bool ToCell(GridCursor cursor, int row, int column, bool extend)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        row = Math.Clamp(row, 0, grid.Rows.Length - 1);
        column = Math.Clamp(column, 0, grid.ColumnWidths.Length - 1);
        return Select(extend ? cursor with { EndRow = row, EndColumn = column, All = false, ShowsCurrent = false } : At(cursor, row, column));
    }

    private bool NextCell(GridCursor cursor, bool back)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        int columns = grid.ColumnWidths.Length;
        int index = (cursor.Row * columns) + cursor.Column + (back ? -1 : 1);
        return index >= 0 && index < grid.Rows.Length * columns && ToCell(cursor, index / columns, index % columns, false);
    }

    private bool NextCellInside(TextCursor cursor, bool back)
    {
        if (Neighbour(cursor.Block, cursor.Place, back ? -1 : 1, vertical: false) is not { } place)
        {
            return false;
        }

        int length = TextOf(Find(cursor.Block)!, place).Length;
        return Select(cursor with { Place = place, Anchor = 0, Offset = length, Wanted = null });
    }

    private bool Into(OnBlockCursor on)
    {
        PadBlock block = Find(on.Block)!;
        PadRect rect = Rect(block);
        var entry = new PadPoint(on.Cell.X - rect.X, on.Cell.Y - rect.Y);
        switch (block)
        {
            case TextBlock:
                return Select(new TextCursor(block.Id, TextPlace.Whole, 0, 0, null) { Entry = entry });
            case ListBlock:
                return Select(new ItemCursor(block.Id, 0, 0) { Entry = entry });
            case GridBlock { Rows.Length: > 0 } grid:
                (int row, int column) = _lastCells.TryGetValue(block.Id, out (int Row, int Column) last)
                    && last.Row < grid.Rows.Length && last.Column < grid.ColumnWidths.Length ? last : (0, 0);
                return Select(new GridCursor(block.Id, row, column, row, column) { Entry = entry });
            default:
                return false;
        }
    }

    private bool Inside(TextPlace place, ContentCursor from)
    {
        int length = TextOf(Find(from.Block)!, place).Length;
        return Select(new TextCursor(from.Block, place, length, length, null) { Entry = from.Entry });
    }

    private bool ToBlock(ContentCursor cursor)
    {
        PadRect rect = Rect(Find(cursor.Block)!);
        var cell = new PadPoint(rect.X + cursor.Entry.X, rect.Y + cursor.Entry.Y);
        return Select(new OnBlockCursor(cursor.Block, rect.NearestInner(cell)));
    }

    private OnBlockCursor OnFirstCell(PadBlock block) => new(block.Id, new PadPoint(block.X + 1, block.Y + 1));

    private bool NextBlock(bool back)
    {
        List<PadBlock> order = [.. InOrder()];
        if (order.Count == 0)
        {
            return false;
        }

        int next;
        if (Cursor is BlockBoundCursor bound)
        {
            next = order.FindIndex(block => block.Id == bound.Block) + (back ? -1 : 1);
        }
        else
        {
            PadPoint cell = ((CanvasCursor)Cursor).Cell;
            bool After(PadBlock block) => block.Y > cell.Y || (block.Y == cell.Y && block.X > cell.X);
            next = order.FindIndex(After);
            next = next < 0 ? order.Count : next;
            next -= back ? 1 : 0;
        }

        PadBlock target = order[(next + order.Count) % order.Count];

        // With one block, Tab from its edge goes onto it, and from the block itself nowhere.
        return !(Cursor is OnBlockCursor on && on.Block == target.Id) && Select(OnFirstCell(target));
    }

    private bool JumpTo(PadDirection direction)
    {
        PadDirection opposite = direction switch
        {
            PadDirection.Left => PadDirection.Right,
            PadDirection.Right => PadDirection.Left,
            PadDirection.Up => PadDirection.Down,
            _ => PadDirection.Up,
        };
        if (_jumps.TryPeek(out Jumped? back) && back.Direction == opposite)
        {
            _jumps.Pop();
            Cursor = Valid(back.Cursor, back.Cell);
            return true;
        }

        PadPoint from = CursorCell();
        int? current = (Cursor as BlockBoundCursor)?.Block;
        PadRect range = current is { } id ? Rect(Find(id)!) : new PadRect(from.X, from.Y, 1, 1);
        PadBlock? best = null;
        (bool Apart, long Distance) score = default;
        foreach (PadBlock block in Pad.Blocks)
        {
            PadRect rect = Rect(block);
            bool beyond = direction switch
            {
                PadDirection.Left => rect.X < range.X && rect.Right < range.Right,
                PadDirection.Right => rect.X > range.X && rect.Right > range.Right,
                PadDirection.Up => rect.Y < range.Y && rect.Bottom < range.Bottom,
                _ => rect.Y > range.Y && rect.Bottom > range.Bottom,
            };
            if (!beyond || block.Id == current)
            {
                continue;
            }

            long gapX = Math.Max(0, Math.Max((long)rect.X - range.Right - 1, (long)range.X - rect.Right - 1));
            long gapY = Math.Max(0, Math.Max((long)rect.Y - range.Bottom - 1, (long)range.Y - rect.Bottom - 1));
            bool overlaps = direction is PadDirection.Left or PadDirection.Right
                ? rect.Y <= range.Bottom && rect.Bottom >= range.Y
                : rect.X <= range.Right && rect.Right >= range.X;

            // A row counts as two columns.
            (bool Apart, long Distance) found = (!overlaps, gapX + (2 * gapY));
            if (best is null || found.CompareTo(score) < 0)
            {
                (best, score) = (block, found);
            }
        }

        if (best is null)
        {
            return false;
        }

        _jumps.Push(new Jumped(direction, Cursor, from));
        Cursor = new OnBlockCursor(best.Id, Rect(best).NearestInner(from));
        return true;
    }

    /// <summary>The text before or after one, or null: for a grid the next in reading order, or the one above or below.</summary>
    private TextPlace? Neighbour(int id, TextPlace place, int step, bool vertical)
    {
        switch (Find(id))
        {
            case ListBlock list:
                int item = place.Row + step;
                return item >= 0 && item < list.Items.Length ? TextPlace.Item(item) : null;
            case GridBlock grid:
                int columns = grid.ColumnWidths.Length;
                int index = (place.Row * columns) + place.Column + (vertical ? step * columns : step);
                return index >= 0 && index < grid.Rows.Length * columns ? TextPlace.Cell(index / columns, index % columns) : null;
            default:
                return null;
        }
    }

    /// <summary>Puts the caret at an offset of a text, clamped to it.</summary>
    private bool Caret(TextCursor cursor, TextPlace place, int offset, bool extend, int? wanted = null)
    {
        string text = TextOf(Find(cursor.Block)!, place);
        offset = Graphemes.Snap(text, offset);
        return Select(cursor with { Place = place, Offset = offset, Anchor = extend ? cursor.Anchor : offset, Wanted = wanted });
    }

    private bool MoveCaret(TextCursor cursor, PadDirection direction, bool extend)
    {
        if (direction is PadDirection.Up or PadDirection.Down)
        {
            return Vertical(cursor, direction == PadDirection.Down ? 1 : -1, 1, extend);
        }

        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        bool forward = direction == PadDirection.Right;
        if (!extend && cursor.Offset == cursor.Anchor && cursor.Editing is { HasUnnormalizedStyle: true } editing && cursor.Offset == editing.Caret)
        {
            _typingStyle = null;
            if (editing.StepInWhitespace(forward) is { } next)
            {
                Cursor = cursor with { Editing = next, Offset = next.Caret, Anchor = next.Caret, Wanted = null };
                return true;
            }
            if (forward) return Select(cursor with { Editing = null, ActiveSpan = null });
        }
        if (!extend && cursor.Offset != cursor.Anchor)
        {
            // Without extending, a selection collapses to its side.
            int side = forward ? Math.Max(cursor.Offset, cursor.Anchor) : Math.Min(cursor.Offset, cursor.Anchor);
            return Caret(cursor, cursor.Place, side, false);
        }

        if (forward ? cursor.Offset < text.Length : cursor.Offset > 0)
        {
            int offset;
            if (cursor.Source)
            {
                offset = forward ? Graphemes.Next(text, cursor.Offset) : Graphemes.Previous(text, cursor.Offset);
            }
            else
            {
                TextRows rows = Body(Find(cursor.Block)!, cursor).Unit(cursor.Place).Rows;
                if (extend)
                {
                    offset = rows.VisibleStep(text, cursor.Offset, forward);
                    // Returning over the last selected character also crosses any hidden markup at the anchor.
                    bool towardAnchor = forward ? cursor.Offset < cursor.Anchor : cursor.Offset > cursor.Anchor;
                    if (towardAnchor && !rows.HasVisibleBetween(text, offset, cursor.Anchor))
                    {
                        offset = cursor.Anchor;
                    }
                }
                else
                {
                    int? stop = null;
                    for (int at = cursor.Offset; stop is null || stop == cursor.Offset;)
                    {
                        int next = rows.NextBoundary(text, at, forward);
                        if (next == at)
                        {
                            return false;
                        }

                        at = next;
                        stop = ListStop(cursor, at);
                    }

                    offset = stop.Value;
                }
            }
            return Caret(cursor, cursor.Place, offset, extend);
        }

        return !extend && Neighbour(cursor.Block, cursor.Place, forward ? 1 : -1, vertical: false) is { } place
            && Caret(cursor, place, forward ? 0 : int.MaxValue, false);
    }

    private bool MoveWord(TextCursor cursor, bool forward, bool extend)
    {
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        if (forward ? cursor.Offset < text.Length : cursor.Offset > 0)
        {
            int offset = cursor.Source ? (forward ? Graphemes.NextWord(text, cursor.Offset) : Graphemes.PreviousWord(text, cursor.Offset)) : VisibleWord(cursor, forward);
            return Caret(cursor, cursor.Place, offset, extend);
        }

        if (extend || Neighbour(cursor.Block, cursor.Place, forward ? 1 : -1, vertical: false) is not { } place)
        {
            return false;
        }

        return Caret(cursor, place, forward ? Graphemes.SkipBlanks(TextOf(Find(cursor.Block)!, place), 0) : int.MaxValue, false);
    }

    private bool ToRowEnd(TextCursor cursor, bool end, bool extend)
    {
        TextRows rows = Body(Find(cursor.Block)!, cursor).Unit(cursor.Place).Rows;
        int row = rows.PositionOf(cursor.Offset).Row;
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        return Caret(cursor, cursor.Place, cursor.Source ? (end ? rows.LastOffset(row) : rows.FirstOffset(row))
            : rows.FormattedOffsetAt(row, end ? int.MaxValue : 0, text), extend);
    }

    private bool Page(int step, bool extend) => Cursor is TextCursor text
        && Command(Run.None, () => Vertical(text, step, Body(Find(text.Block)!, text.Place).Rect.Height - 2, extend));

    /// <summary>Moves the caret by shown rows, over texts when not extending.</summary>
    private bool Vertical(TextCursor cursor, int step, int count, bool extend)
    {
        PadBlock block = Find(cursor.Block)!;
        TextPlace place = cursor.Place;
        BodyUnit unit = Body(block, cursor.Source ? place : null, cursor.Source ? null : place).Unit(place);
        (int row, int column) = unit.Rows.PositionOf(cursor.Offset);
        int wanted = cursor.Wanted ?? unit.Left + column;
        int offset = cursor.Offset;
        while (true)
        {
            int room = step > 0 ? unit.Rows.Count - 1 - row : row;
            if (count <= room)
            {
                if (cursor.Source)
                {
                    offset = unit.Rows.OffsetAt(row + (step * count), wanted - unit.Left);
                    break;
                }

                // A row of a table's or block's structure alone is passed over.
                int target = row + (step * count);
                do
                {
                    offset = unit.Rows.FormattedOffsetAt(unit.Rows.StopRow(target, step), wanted - unit.Left, TextOf(block, place));
                    target += step;
                }
                while (target >= 0 && target < unit.Rows.Count && OnStructure(cursor, offset));

                break;
            }

            if (extend || Neighbour(block.Id, place, step, vertical: true) is not { } next)
            {
                if (extend)
                {
                    offset = step < 0 ? 0 : TextOf(block, place).Length;
                }
                else if (room > 0 || place != cursor.Place)
                {
                    offset = cursor.Source ? unit.Rows.OffsetAt(row + (step * room), wanted - unit.Left) : unit.Rows.FormattedOffsetAt(row + (step * room), wanted - unit.Left, TextOf(block, place));
                }

                break;
            }

            count -= room + 1;
            place = next;
            unit = Body(block, cursor.Source ? place : null, cursor.Source ? null : place).Unit(place);
            row = step > 0 ? 0 : unit.Rows.Count - 1;
            if (count == 0)
            {
                offset = cursor.Source ? unit.Rows.OffsetAt(row, wanted - unit.Left) : unit.Rows.FormattedOffsetAt(row, wanted - unit.Left, TextOf(block, place));
                break;
            }
        }

        if (place == cursor.Place && offset == cursor.Offset && (extend || cursor.Anchor == offset))
        {
            return false;
        }

        return Select(cursor with { Place = place, Offset = offset, Anchor = extend ? cursor.Anchor : offset, Wanted = wanted });
    }
}
