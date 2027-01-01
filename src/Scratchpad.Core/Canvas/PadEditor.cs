using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Scratchpad.Core.Tests")]

namespace Scratchpad.Core.Canvas;

/// <summary>
/// The state of one open scratchpad: the pad, the cursor, undo and redo, and a method for every command. A command returns
/// false when it does nothing, so that a caller can let the key go on. Not safe for use from several threads.
/// </summary>
/// <remarks>This part has the state, the layout and undo; the other parts have the commands.</remarks>
public sealed partial class PadEditor
{
    private const int MaxUndoSteps = 500;

    private readonly ICodeColorizer? _colorizer;
    private readonly IIncludeSource? _includes;
    private readonly List<Step> _undo = [];
    private readonly Stack<Jumped> _jumps = new();

    /// <summary>The cell of each grid that the cursor was on last.</summary>
    private readonly Dictionary<int, (int Row, int Column)> _lastCells = [];

    private List<Step> _redo = [];
    private FormattedText _formatted;
    private string _header;

    /// <summary>The formatted layouts of blocks; a block that an edit did not change is the same object.</summary>
    private ConditionalWeakTable<PadBlock, BlockBody> _bodies = [];

    private BlockBody? _insideBody;
    private PadLayout? _layout;
    private (int Block, int X, int Y) _scroll;

    /// <summary>The run of the last command, and whether the command at work joins its undo step.</summary>
    private Run _run;

    private bool _merge;

    /// <summary>The block that the cursor went into, which is removed when it is left empty.</summary>
    private int? _entered;

    private Fresh? _fresh;
    private Mdedit.Core.Editing.AsciidocStyle? _typingStyle;

    /// <summary>The reason the latest text edit could not be applied, if any.</summary>
    public string? LastEditError { get; private set; }

    /// <summary>Whether the current text is shown as source.</summary>
    public bool IsSource => Cursor is TextCursor { Source: true };

    /// <summary>The current typing style.</summary>
    public string TypingIndicator
    {
        get
        {
            if (Cursor is not TextCursor { Source: false } cursor || Find(cursor.Block) is not { } block) return string.Empty;
            var style = _typingStyle ?? Mdedit.Core.Editing.AsciidocEditing.StyleAt(
                _formatted.FormatSource(KindOf(cursor.Place), TextOf(block, cursor.Place)), cursor.Editing?.ActiveSpan?.Start ?? cursor.Offset);
            return string.Join(" ", new[] { style.Bold ? "Bold" : null, style.Italic ? "Italic" : null, style.Color }.Where(part => part is not null));
        }
    }

    /// <summary>Switches the current text between formatted and source views.</summary>
    public bool ToggleSource() => Cursor is TextCursor text && Command(Run.None, () => Select(text with { Source = !text.Source, Editing = null }));

    /// <summary>Opens a pad with the cursor on the canvas cell (0, 0), or on the block there.</summary>
    /// <param name="pad">The scratchpad.</param>
    /// <param name="colorizer">The colorizer of code blocks in text blocks, or null.</param>
    /// <param name="includes">The reader of included files, or null.</param>
    public PadEditor(Pad pad, ICodeColorizer? colorizer = null, IIncludeSource? includes = null)
    {
        ArgumentNullException.ThrowIfNull(pad);

        Pad = pad;
        _colorizer = colorizer;
        _includes = includes;
        _header = pad.Header;
        _formatted = new FormattedText(_header, colorizer, includes);
        Cursor = PlaceOn(default, null);
    }

    private enum Run
    {
        None,
        Typing,
        Deleting,
        Moving,
        Resizing,
    }

    /// <summary>Raised after every command that did something, with whether the pad changed.</summary>
    public event Action<bool>? Changed;

    /// <summary>The scratchpad as it is now.</summary>
    public Pad Pad { get; private set; }

    /// <summary>Where the cursor is.</summary>
    public PadCursor Cursor { get; private set; }

    /// <summary>Whether there is a step to take back.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Whether there is a step to make again.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The drawing of the current state.</summary>
    public PadLayout Layout => _layout ??= BuildLayout();

    /// <summary>The number of texts that were parsed, for tests of the cache.</summary>
    internal int ParseCount => _formatted.ParseCount;

    /// <summary>The blocks that have a caption, from top to bottom and then left to right.</summary>
    public IReadOnlyList<PadOutlineEntry> Outline() =>
        [.. InOrder().Where(block => block.Caption is not null).Select(block => new PadOutlineEntry(block.Id, block.Caption!))];

    /// <summary>Takes back the last step.</summary>
    public bool Undo() => Restore(_undo, _redo, step => (step.Before, step.CursorBefore));

    /// <summary>Makes the last step that was taken back again.</summary>
    public bool Redo() => Restore(_redo, _undo, step => (step.After, step.CursorAfter));

    /// <summary>
    /// Takes the pad of a file that was changed from outside, as a step that can be undone. The cursor stays with the block
    /// at the same place in the file when that is of the same kind, else it goes to the canvas cell where it was.
    /// </summary>
    public bool Replace(Pad pad)
    {
        ArgumentNullException.ThrowIfNull(pad);

        _run = Run.None;
        if (pad.Text == Pad.Text)
        {
            return false;
        }

        PadPoint cell = CursorCell();
        PadCursor cursor = Cursor;
        PadCursor? moved = null;
        if (cursor is BlockBoundCursor bound)
        {
            int index = IndexOf(bound.Block);
            if (index >= 0 && index < pad.Blocks.Length && pad.Blocks[index].GetType() == Pad.Blocks[index].GetType())
            {
                PadBlock old = Pad.Blocks[index];
                PadBlock next = pad.Blocks[index];
                var delta = new PadPoint(next.X - old.X, next.Y - old.Y);
                moved = bound switch
                {
                    EdgeCursor edge => edge with { Block = next.Id, Cell = new PadPoint(edge.Cell.X + delta.X, edge.Cell.Y + delta.Y) },
                    OnBlockCursor on => on with { Block = next.Id, Cell = new PadPoint(on.Cell.X + delta.X, on.Cell.Y + delta.Y) },
                    TextCursor text => text with { Block = next.Id, Editing = null },
                    _ => bound with { Block = next.Id },
                };
            }
        }

        var step = new Step(Pad, cursor, pad, cursor);
        Pad = pad;
        Cursor = Valid(moved ?? new CanvasCursor(cell), cell);
        Push(step with { CursorAfter = Cursor });
        _redo.Clear();
        _lastCells.Clear();
        Forget();
        Show(true);
        return true;
    }

    private bool Restore(List<Step> from, List<Step> to, Func<Step, (Pad, PadCursor)> state)
    {
        _run = Run.None;
        if (from.Count == 0)
        {
            return false;
        }

        Step step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(step);
        Pad before = Pad;
        (Pad, PadCursor cursor) = state(step);
        Cursor = Valid(cursor, default);
        Forget();
        Show(!ReferenceEquals(before, Pad));
        return true;
    }

    /// <summary>After a change that did not come from the cursor: which block it is in, and nothing to go back to.</summary>
    private void Forget()
    {
        _jumps.Clear();
        _fresh = null;
        _entered = Cursor is BlockBoundCursor bound && (Cursor is ContentCursor || IsEmpty(Find(bound.Block))) ? bound.Block : null;
    }

    /// <summary>Runs a command and does what follows every command.</summary>
    /// <param name="run">The kind of run that the command belongs to.</param>
    /// <param name="action">The command; it changes nothing when it returns false.</param>
    /// <param name="jump">Whether the command is a jump, which keeps the way back.</param>
    private bool Command(Run run, Func<bool> action, bool jump = false)
    {
        LastEditError = null;
        _reversible = null;
        Pad padBefore = Pad;
        PadCursor cursorBefore = Cursor;
        _merge = run != Run.None && run == _run;
        _run = Run.None;
        if (!action())
        {
            return false;
        }

        // A command that left the pad as it was starts no run: the next one would join an older step.
        _run = ReferenceEquals(padBefore, Pad) ? Run.None : run;
        if (!jump)
        {
            _jumps.Clear();
        }

        if (_entered is { } id && (Cursor as BlockBoundCursor)?.Block != id)
        {
            _entered = null;
            if (IsEmpty(Find(id)))
            {
                RemoveLeft(id, cursorBefore);
            }
        }

        if (Cursor is ContentCursor content)
        {
            _entered = content.Block;
        }

        Show(!ReferenceEquals(padBefore, Pad));
        return true;
    }

    /// <summary>Accept the current source projection at an explicit save. Autosave only reads Pad.</summary>
    public void NormalizeText()
    {
        if (Cursor is not TextCursor cursor) return;
        Cursor = cursor with { Editing = null };
        _typingStyle = null;
        _run = Run.None;
        Show(false);
    }

    private void Show(bool padChanged)
    {
        _layout = null;
        if (Cursor is TextCursor current && Find(current.Block) is { } holder)
        {
            string value = TextOf(holder, current.Place);
            Cursor = current with { ActiveSpan = current.Source ? null : current.Editing?.ActiveSpan ?? _formatted.ActiveSpan(KindOf(current.Place), value, current.Offset) };
        }

        if (Cursor is GridCursor grid)
        {
            _lastCells[grid.Block] = (grid.Row, grid.Column);
        }
        else if (Cursor is TextCursor { Place.Kind: TextPlaceKind.Cell } text)
        {
            _lastCells[text.Block] = (text.Place.Row, text.Place.Column);
        }

        Scroll();
        Changed?.Invoke(padChanged);
    }

    // A caption is content too: a block that has one stays.
    private static bool IsEmpty(PadBlock? block) => block switch
    {
        null or { Caption: not null } => false,
        TextBlock text => text.Content.Length == 0,
        ListBlock list => list.Items is [{ Level: 0, Text.Length: 0 }],
        _ => false,
    };

    private void RemoveLeft(int id, PadCursor inside)
    {
        _run = Run.None;
        if (_fresh is { } fresh && fresh.Block == id && fresh.Depth < _undo.Count)
        {
            // It was made and never filled: as if it had not been made.
            Pad = _undo[fresh.Depth].Before;
            _undo.RemoveRange(fresh.Depth, _undo.Count - fresh.Depth);
            _redo = fresh.Redo;
        }
        else
        {
            var step = new Step(Pad, inside, Pad.Remove(id), Cursor);
            Pad = step.After;
            Push(step);
            _redo.Clear();
        }

        _fresh = null;
    }

    /// <summary>Changes the pad and the cursor, as one undo step or a part of the running one.</summary>
    /// <returns>False, with nothing changed, when the pad would be too large.</returns>
    private bool Apply(Pad pad, PadCursor cursor)
    {
        if (ReferenceEquals(pad, Pad))
        {
            Cursor = cursor;
            return true;
        }

        if (!KeepsTableShape(pad, cursor))
        {
            return false;
        }

        if (Size(pad) is var size && size > PadLimits.MaxBytes && size > Size(Pad))
        {
            return false;
        }

        cursor = OffStructure(pad, cursor);
        if (_merge && _undo.Count > 0)
        {
            _undo[^1] = _undo[^1] with { After = pad, CursorAfter = cursor };
        }
        else
        {
            Push(new Step(Pad, Cursor, pad, cursor));
            _merge = true;
        }

        _redo = [];
        Pad = pad;
        Cursor = cursor;
        if (_fresh is { } fresh && Find(fresh.Block) is { } block && (block.Caption is not null || (block is not GridBlock && !IsEmpty(block))))
        {
            _fresh = null;
        }

        return true;
    }

    // A removal can leave the caret on the delimiter line of a block, which is no place for it. Typing one leaves it there.
    private PadCursor OffStructure(Pad pad, PadCursor cursor)
    {
        if (cursor is not TextCursor { Source: false, Place.Kind: TextPlaceKind.Whole } text || Cursor is not TextCursor old ||
            old.Block != text.Block || Find(text.Block) is not { } before || pad.Blocks.FirstOrDefault(b => b.Id == text.Block) is not { } after)
        {
            return cursor;
        }

        string value = TextOf(after, text.Place);
        if (value.Length >= TextOf(before, old.Place).Length)
        {
            return cursor;
        }

        int header = _formatted.Header.Length;
        int offset = AsciidocStructure.OffDelimiter(_formatted.Whole(value), header + text.Offset, header, header + value.Length) - header;
        return offset == text.Offset ? cursor : text with { Offset = offset, Anchor = offset, Editing = null };
    }

    // Keys in the formatted text of a table change the text of one cell and nothing else.
    private bool KeepsTableShape(Pad pad, PadCursor after)
    {
        if (Cursor is not TextCursor { Source: false, Place.Kind: TextPlaceKind.Whole } cursor || after is not TextCursor next
            || next.Block != cursor.Block || pad.Blocks.FirstOrDefault(block => block.Id == next.Block) is not TextBlock changed
            || Find(cursor.Block) is not TextBlock old)
        {
            return true;
        }

        RenderDocument before = _formatted.Whole(old.Content);
        return !before.Blocks.Any(block => block.Kind == BlockKind.Table)
            || AsciidocTables.KeepsShape(before, _formatted.Whole(changed.Content), _formatted.Header.Length + cursor.Offset);
    }

    private void Push(Step step)
    {
        _undo.Add(step);
        if (_undo.Count > MaxUndoSteps)
        {
            _undo.RemoveAt(0);
            _fresh = _fresh is { Depth: > 0 } fresh ? fresh with { Depth = fresh.Depth - 1 } : null;
        }
    }

    private static int Size(Pad pad)
    {
        int size = Encoding.UTF8.GetByteCount(pad.Header);
        foreach (PadBlock block in pad.Blocks)
        {
            size += Encoding.UTF8.GetByteCount(block.Source);
        }

        return size;
    }

    private int IndexOf(int id)
    {
        for (int index = 0; index < Pad.Blocks.Length; index++)
        {
            if (Pad.Blocks[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }

    private PadBlock? Find(int id) => IndexOf(id) is >= 0 and var index ? Pad.Blocks[index] : null;

    private IEnumerable<PadBlock> InOrder() => Pad.Blocks.OrderBy(block => block.Y).ThenBy(block => block.X);

    /// <summary>The layout of a block, with the source of the text at <paramref name="inside"/>.</summary>
    private BlockBody Body(PadBlock block, TextPlace? inside = null, TextPlace? focus = null)
    {
        SyncHeader();
        if (inside is null && focus is null)
        {
            if (!_bodies.TryGetValue(block, out BlockBody? body))
            {
                body = BlockBody.Lay(block, _formatted, null);
                _bodies.Add(block, body);
            }

            return body;
        }

        if (_insideBody is null || !ReferenceEquals(_insideBody.Block, block) || _insideBody.Inside != inside || _insideBody.Focus != focus)
        {
            _insideBody = BlockBody.Lay(block, _formatted, inside, focus);
        }

        return _insideBody;
    }

    // The formatted texts are parsed behind the header of the pad, so they are made again when the header changed.
    private void SyncHeader()
    {
        if (Pad.Header != _header)
        {
            _header = Pad.Header;
            _formatted = new FormattedText(_header, _colorizer, _includes);
            _bodies = [];
            _insideBody = null;
            _searched = [];
            _searchedWith = null;
        }
    }

    /// <summary>The layout of the cursor's block as the cursor shows it.</summary>
    private BlockBody Body(PadBlock block, PadCursor cursor) =>
        Body(block, cursor is TextCursor { Source: true } text && text.Block == block.Id ? text.Place : null,
            cursor is TextCursor { Source: false } formatted && formatted.Block == block.Id ? formatted.Place : null);

    private PadRect Rect(PadBlock block) => Body(block).Rect;

    /// <summary>The block in front at a canvas cell; <paramref name="current"/> keeps the cursor on all its cells.</summary>
    private PadBlock? BlockAt(PadPoint cell, int? current)
    {
        if (current is { } id && Find(id) is { } held && Rect(held).Contains(cell))
        {
            return held;
        }

        for (int index = Pad.Blocks.Length - 1; index >= 0; index--)
        {
            if (Rect(Pad.Blocks[index]).Contains(cell))
            {
                return Pad.Blocks[index];
            }
        }

        return null;
    }

    /// <summary>The cursor at a canvas cell: on the canvas, on an edge or on a block.</summary>
    private PadCursor PlaceOn(PadPoint cell, int? current)
    {
        if (BlockAt(cell, current) is not { } block)
        {
            return new CanvasCursor(cell);
        }

        return Rect(block).EdgesAt(cell) != PadEdges.None ? new EdgeCursor(block.Id, cell) : new OnBlockCursor(block.Id, cell);
    }

    private static bool WithinLimits(PadPoint cell) =>
        Math.Abs((long)cell.X) <= PadLimits.MaxCoordinate && Math.Abs((long)cell.Y) <= PadLimits.MaxCoordinate;

    /// <summary>The nearest cursor to one that exists in the pad.</summary>
    /// <param name="cursor">The cursor.</param>
    /// <param name="fallback">Where it goes when its block is gone.</param>
    private PadCursor Valid(PadCursor cursor, PadPoint fallback)
    {
        if (cursor is CanvasCursor canvas)
        {
            return PlaceOn(Limited(canvas.Cell), null);
        }

        var bound = (BlockBoundCursor)cursor;
        if (cursor is TextCursor { Place.Kind: not TextPlaceKind.Whole } stale && Find(stale.Block) is { } holder)
        {
            bound = stale with { Place = Clamped(holder, stale.Place) };
        }

        if (Find(bound.Block) is not { } block)
        {
            return PlaceOn(Limited(fallback), null);
        }

        PadRect rect = Rect(block);
        switch (bound, block)
        {
            case (EdgeCursor edge, _):
                return edge with { Cell = rect.NearestOn(PadEdges.None, edge.Cell) };
            case (ItemCursor item, ListBlock list):
                return item with
                {
                    Item = Math.Clamp(item.Item, 0, list.Items.Length - 1),
                    Anchor = Math.Clamp(item.Anchor, 0, list.Items.Length - 1),
                };
            case (GridCursor cell, GridBlock { Rows.Length: > 0 } grid):
                return cell with
                {
                    Row = Math.Clamp(cell.Row, 0, grid.Rows.Length - 1),
                    EndRow = Math.Clamp(cell.EndRow, 0, grid.Rows.Length - 1),
                    Column = Math.Clamp(cell.Column, 0, grid.ColumnWidths.Length - 1),
                    EndColumn = Math.Clamp(cell.EndColumn, 0, grid.ColumnWidths.Length - 1),
                };
            case (TextCursor inside, _) when Has(block, inside.Place):
                string text = TextOf(block, inside.Place);
                return inside with { Offset = Graphemes.Snap(text, inside.Offset), Anchor = Graphemes.Snap(text, inside.Anchor) };
            case (OnBlockCursor on, _):
                return on with { Cell = rect.NearestInner(on.Cell) };
            default:
                return new OnBlockCursor(block.Id, rect.NearestInner(new PadPoint(rect.X, rect.Y)));
        }
    }

    private static PadPoint Limited(PadPoint cell) => new(
        Math.Clamp(cell.X, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate),
        Math.Clamp(cell.Y, -PadLimits.MaxCoordinate, PadLimits.MaxCoordinate));

    private static TextPlace Clamped(PadBlock block, TextPlace place) => (block, place.Kind) switch
    {
        (ListBlock list, TextPlaceKind.Item) => TextPlace.Item(Math.Clamp(place.Row, 0, list.Items.Length - 1)),
        (GridBlock { Rows.Length: > 0 } grid, TextPlaceKind.Cell) => TextPlace.Cell(
            Math.Clamp(place.Row, 0, grid.Rows.Length - 1), Math.Clamp(place.Column, 0, grid.ColumnWidths.Length - 1)),
        _ => place,
    };

    private static bool Has(PadBlock block, TextPlace place) => (block, place.Kind) switch
    {
        (TextBlock, TextPlaceKind.Whole) => true,
        (ListBlock list, TextPlaceKind.Item) => place.Row >= 0 && place.Row < list.Items.Length,
        (GridBlock grid, TextPlaceKind.Cell) => place.Row >= 0 && place.Row < grid.Rows.Length
            && place.Column >= 0 && place.Column < grid.ColumnWidths.Length,
        _ => false,
    };

    /// <summary>Scrolls the cursor's block just enough to show the cursor; every other block is at its top.</summary>
    private void Scroll()
    {
        if (Cursor is not ContentCursor content || Find(content.Block) is not { } block)
        {
            _scroll = default;
            return;
        }

        BlockBody body = Body(block, Cursor);
        (int x, int y, int width, int height) = Target(body, content);
        int innerWidth = body.Rect.Width - 2;
        int innerHeight = body.Rect.Height - 2;
        (int sx, int sy) = _scroll.Block == block.Id ? (_scroll.X, _scroll.Y) : (0, 0);
        sx = Math.Max(0, Math.Min(Math.Min(x, Math.Max(sx, x + width - innerWidth)), body.Width - innerWidth));
        sy = Math.Max(0, Math.Min(Math.Min(y, Math.Max(sy, y + height - innerHeight)), body.Height - innerHeight));
        _scroll = (block.Id, sx, sy);
    }

    /// <summary>The part of a block's content that the cursor is on.</summary>
    private static (int X, int Y, int Width, int Height) Target(BlockBody body, ContentCursor cursor)
    {
        switch (cursor)
        {
            case ItemCursor item:
                BodyUnit unit = body.Items[item.Item];
                return (unit.Left - 2, unit.Top, 2 + unit.Rows.Width, Math.Max(1, unit.Rows.Count));
            case GridCursor cell:
                // The corner that moves, if one does.
                (int atRow, int atColumn) = cell.ShowsCurrent ? (cell.Row, cell.Column) : (cell.EndRow, cell.EndColumn);
                return (body.ColumnLefts[atColumn], body.RowTops[atRow], body.ColumnWidths[atColumn], body.RowHeights[atRow]);
            default:
                var text = (TextCursor)cursor;
                BodyUnit inside = body.Unit(text.Place);
                (int row, int column) = inside.Rows.PositionOf(text.Offset);
                return (inside.Left + column, inside.Top + row, 1, 1);
        }
    }

    private PadPoint CursorCell()
    {
        switch (Cursor)
        {
            case CanvasCursor canvas:
                return canvas.Cell;
            case EdgeCursor edge:
                return edge.Cell;
            case OnBlockCursor on:
                return on.Cell;
            default:
                var content = (ContentCursor)Cursor;
                BlockBody body = Body(Find(content.Block)!, Cursor);
                (int x, int y, _, _) = Target(body, content);
                return body.Rect.NearestInner(new PadPoint(body.Rect.X + 1 + x - _scroll.X, body.Rect.Y + 1 + y - _scroll.Y));
        }
    }

    private PadLayout BuildLayout()
    {
        int? current = (Cursor as BlockBoundCursor)?.Block;
        var views = ImmutableArray.CreateBuilder<PadBlockView>(Pad.Blocks.Length);
        PadBlockView? last = null;
        foreach (PadBlock block in Pad.Blocks)
        {
            if (block.Id == current)
            {
                last = new PadBlockView(Body(block, Cursor), Cursor, _scroll.X, _scroll.Y, _marks);
            }
            else
            {
                views.Add(new PadBlockView(Body(block), null, 0, 0, _marks));
            }
        }

        if (last is not null)
        {
            views.Add(last);
        }

        return new PadLayout(views.ToImmutable(), CursorCell(), Cursor is TextCursor);
    }

    private sealed record Step(Pad Before, PadCursor CursorBefore, Pad After, PadCursor CursorAfter);

    /// <summary>A block that was just made, with the undo steps and the redo steps there were before.</summary>
    private sealed record Fresh(int Block, int Depth, List<Step> Redo);

    private sealed record Jumped(PadDirection Direction, PadCursor Cursor, PadPoint Cell);
}
