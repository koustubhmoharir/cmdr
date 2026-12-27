using System.Collections.Immutable;
using Mdedit.Core.Render;
using Cell = Mdedit.Core.Render.Cell;

namespace Mdedit.Tui;

/// <summary>
/// The links of the view: the link under the caret, Tab and Shift+Tab between the links, the Ctrl+click that follows one
/// (<see cref="LinkActivated"/>), and the placement of a caret and a top line that an anchor or a Back asks for (<see cref="GoTo"/>).
/// A link is found through its cells: a mapped cell whose <see cref="Cell.LinkId"/> names a link of its block. Only the lines of the layout
/// are looked at, so a link that a fold hides is not a stop.
/// </summary>
internal sealed partial class RenderedView
{
    // The place that a go-to was asked for before the view had a width, taken when the first layout is built (see WhenLaidOut).
    private Action? _pendingGoTo;

    // True when the cursor's row is to be shown in the middle at the next draw, after the layout (see GoToCentred).
    private bool _centreAtDraw;

    /// <summary>
    /// Raised by a Ctrl+click on a link cell, after the caret went to the clicked cell. The window follows the link. A plain click does not
    /// raise it.
    /// </summary>
    public event Action<LinkInfo>? LinkActivated;

    /// <summary>
    /// Raised by a plain click on a link cell: a left press on the link, and the release with no drag from it. The window follows the link in read
    /// mode only; in view mode a plain click places the cursor and nothing else, so the window ignores this event there. A drag from a link selects.
    /// </summary>
    public event Action<LinkInfo>? LinkClicked;

    /// <summary>The link under the caret, or null when the caret is not on a link cell.</summary>
    public LinkInfo? CaretLink => HasCursor ? LinkAt(_line, _cell) : null;

    /// <summary>
    /// Moves the caret to the first cell of the next link (or of the previous one, when <paramref name="forward"/> is false) in document
    /// order. From a link, the next link is the one after it, and the previous one the one before it. Links that folds hide are skipped.
    /// Past the document's end the search wraps to the other end, and the result says so. The selection is cleared.
    /// </summary>
    /// <param name="forward">True for the next link, false for the previous one.</param>
    public LinkMove MoveToLink(bool forward)
    {
        if (!SyncLayout() || !HasCursor)
        {
            return LinkMove.NoLinks;
        }

        List<LinkStop> stops = LinkStops();
        if (stops.Count == 0)
        {
            return LinkMove.NoLinks;
        }

        (int Line, int Cell) reference = CaretLinkStart(stops) ?? (_line, _cell);
        int index = forward
            ? stops.FindIndex(stop => Before(reference, stop.Position))
            : stops.FindLastIndex(stop => Before(stop.Position, reference));
        bool wrapped = index < 0;
        LinkStop target = wrapped ? (forward ? stops[0] : stops[^1]) : stops[index];

        int before = _offset;
        int topBefore = _top;
        _anchor = null;
        _range = null;
        PlaceCell(target.Line, target.Cell, keepGoal: false);
        Settle(before, topBefore);
        return wrapped ? LinkMove.Wrapped : LinkMove.Moved;
    }

    /// <summary>The position waiting for the first layout, if any.</summary>
    internal (int Caret, int Top)? PendingPosition { get; private set; }

    /// <summary>
    /// Places the caret at a source offset and the top line at the line of another offset, as an anchor link and a Back do. A unit that hides
    /// the caret is unfolded (see <see cref="UnfoldHiding"/>), the top line is the line of <paramref name="topOffset"/> as far as the end of the
    /// document allows, and the caret's column is kept on screen. The caret's line is not scrolled into view: the top line holds it, or the
    /// caret stays where a Back left it. Before the view has a width the place is kept and taken by the first layout.
    /// </summary>
    /// <param name="caretOffset">The caret's absolute source offset.</param>
    /// <param name="topOffset">The absolute source offset whose line is the top line.</param>
    public void GoTo(int caretOffset, int topOffset)
    {
        WhenLaidOut(() => ApplyGoTo(caretOffset, topOffset), (caretOffset, topOffset));
    }

    /// <summary>
    /// Places the caret at a source offset, as <see cref="GoTo"/> does, and shows the caret's row in the middle of the rows, as far as the document
    /// allows. The middle is taken at the next draw, after the layout, so that a search bar opened just before takes its row first. Used for a
    /// match that the browser's find or the search bar goes to.
    /// </summary>
    /// <param name="caretOffset">The caret's absolute source offset.</param>
    public void GoToCentred(int caretOffset) => WhenLaidOut(() =>
    {
        ApplyGoTo(caretOffset, caretOffset);
        _centreAtDraw = true;
    });

    /// <summary>
    /// Selects an exact source range, as <see cref="SelectRange"/> does, and shows the cursor's row in the middle of the rows, as
    /// <see cref="GoToCentred"/> does. Used for a search match that a move of the search goes to from outside the view.
    /// </summary>
    /// <param name="range">The range, in absolute source offsets.</param>
    public void SelectRangeCentred(SourceRange range) => WhenLaidOut(() =>
    {
        // A selection needs a cursor, and the view may have none yet, so the cursor goes to the range's start first. The middle is taken at the draw.
        ApplyGoTo(range.Start, range.Start);
        SelectRange(range);
        _centreAtDraw = true;
    });

    /// <summary>
    /// Selects an exact source range for a move of the search, as <see cref="SelectRange"/> does. The middle of the rows is taken when the range's
    /// line was not on the screen before the move, so that the match reads in context; a match that was on the screen is not scrolled to the middle.
    /// A match in folded content counts as not on the screen: unfolding what hides it moves the lines below it, so the match's line is only where
    /// it is after the unfold, and the middle is taken then.
    /// </summary>
    /// <param name="range">The range, in absolute source offsets.</param>
    /// <param name="barOpened">
    /// Whether the move opened the search bar, which takes the top row at the next layout. A match on the row that the bar pushes out of the view
    /// is brought to the middle too, so that it stays visible; a match that is still on the screen after the bar is not moved.
    /// </param>
    public void SelectRangeForSearch(SourceRange range, bool barOpened = false) => WhenLaidOut(() =>
    {
        bool onScreen = IsOffsetOnScreen(range.Start);
        SelectRange(range);
        bool hiddenByBar = barOpened && ViewportHeight > 1 && CursorRow >= ViewportHeight - 1;
        if (!onScreen || hiddenByBar)
        {
            _centreAtDraw = true;
        }
    });

    // Whether the source offset is on a row of the viewport now: not hidden by a fold, and its display line in the rows that are shown.
    private bool IsOffsetOnScreen(int offset)
    {
        if (IsHiddenByFold(BlockAtOffset(offset)))
        {
            return false;
        }

        (int Line, int Cell)? caret = ResolveCaret(offset);
        return caret is { } at && at.Line >= _top && at.Line < _top + ViewportHeight;
    }

    // Runs a go-to now when the view has a layout, and otherwise keeps it for the first layout (see TakePendingGoTo).
    private void WhenLaidOut(Action goTo, (int Caret, int Top)? position = null)
    {
        PendingPosition = null;
        _pendingGoTo = null;
        if (!SyncLayout())
        {
            _pendingGoTo = goTo;
            PendingPosition = position;
            return;
        }

        goTo();
    }

    // Moves the top line so that the cursor's line is in the middle of the rows, as far as the document allows. The top line is not moved past
    // either end of the document.
    private void CentreCursorRow()
    {
        if (!HasCursor)
        {
            return;
        }

        int topBefore = _top;
        _top = Math.Clamp(_line - (ViewportHeight / 2), 0, MaxTop());
        if (_top == topBefore)
        {
            return;
        }

        SyncTracking();
        UpdateCursor();
        SetNeedsDraw();
        PositionChanged?.Invoke();
    }

    // Places the caret and the top line of a GoTo in the built layout.
    private void ApplyGoTo(int caretOffset, int topOffset)
    {
        int before = _offset;
        int topBefore = _top;
        if (UnfoldHiding(caretOffset))
        {
            Reflow(Built.Width);
        }

        PlaceAt(caretOffset);
        _goal = _column;
        _anchor = null;
        _range = null;
        int line = ResolveCaret(topOffset) is { } stop ? stop.Line : Built.PositionOf(topOffset).Line;
        _top = Math.Clamp(line, 0, MaxTop());
        EnsureCaretColumnVisible();
        SyncTracking();
        UpdateCursor();
        SetNeedsDraw();
        if (_offset != before || _top != topBefore)
        {
            PositionChanged?.Invoke();
        }
    }

    // Runs the go-to that WhenLaidOut kept, when the first layout is built; returns false when there is none.
    private bool TakePendingGoTo()
    {
        if (_pendingGoTo is not { } goTo)
        {
            return false;
        }

        _pendingGoTo = null;
        PendingPosition = null;
        goTo();
        return true;
    }

    /// <summary>The link of a line's cell, or null when the cell is not a link cell of the document.</summary>
    private LinkInfo? LinkAt(int line, int cell)
    {
        ImmutableArray<Cell> cells = Built.Line(line).Cells;
        int block = BlockOfLine(line);
        if (cell < 0 || cell >= cells.Length || block < 0 || !IsLinkCell(cells[cell]))
        {
            return null;
        }

        return _document.Blocks[block].Links.FirstOrDefault(link => link.Id == cells[cell].LinkId);
    }

    /// <summary>
    /// The first caret stop of every link that the layout shows, in document order. A link across lines has its stop on its first line.
    /// </summary>
    private List<LinkStop> LinkStops()
    {
        var stops = new List<LinkStop>();
        var seen = new HashSet<(int Block, int Id)>();
        for (int line = 0; line < LineCount; line++)
        {
            int block = BlockOfLine(line);
            ImmutableArray<Cell> cells = Built.Line(line).Cells;
            for (int cell = 0; cell < cells.Length; cell++)
            {
                if (IsLinkCell(cells[cell]) && seen.Add((block, cells[cell].LinkId)))
                {
                    stops.Add(new LinkStop(line, cell, block, cells[cell].LinkId));
                }
            }
        }

        return stops;
    }

    /// <summary>The first stop of the link under the caret, or null when the caret is on no link.</summary>
    private (int Line, int Cell)? CaretLinkStart(List<LinkStop> stops)
    {
        if (CaretLinkKey() is not { } key)
        {
            return null;
        }

        foreach (LinkStop stop in stops)
        {
            if (stop.Block == key.Block && stop.Id == key.Id)
            {
                return stop.Position;
            }
        }

        return null;
    }

    // The block and link id of the caret's cell, or null when the caret is not on a link cell.
    private (int Block, int Id)? CaretLinkKey()
    {
        if (!HasCursor)
        {
            return null;
        }

        ImmutableArray<Cell> cells = Built.Line(_line).Cells;
        if (_cell < 0 || _cell >= cells.Length || !IsLinkCell(cells[_cell]))
        {
            return null;
        }

        return (BlockOfLine(_line), cells[_cell].LinkId);
    }

    /// <summary>Whether a cell is a caret stop of a link: mapped, and in a link.</summary>
    private static bool IsLinkCell(Cell cell) => cell.IsMapped && cell.LinkId >= 0;

    /// <summary>Whether a caret position comes before another in document order (by line, then by cell).</summary>
    private static bool Before((int Line, int Cell) a, (int Line, int Cell) b) => a.Line < b.Line || (a.Line == b.Line && a.Cell < b.Cell);

    /// <summary>The first caret stop of a link in the layout: the link's cell, in its block.</summary>
    /// <param name="Line">The display line.</param>
    /// <param name="Cell">The index of the cell in the line.</param>
    /// <param name="Block">The index of the block the link belongs to.</param>
    /// <param name="Id">The link's id in its block.</param>
    private readonly record struct LinkStop(int Line, int Cell, int Block, int Id)
    {
        /// <summary>The stop's position: its line and cell.</summary>
        public (int Line, int Cell) Position => (Line, Cell);
    }
}
