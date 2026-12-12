namespace Shared.Tui.Grid;

public sealed partial class GridLayout
{
    /// <summary>Visible when the two areas scroll independently.</summary>
    public const string PinnedAreaSeparator = " █ ";

    // Start of each column in an unscrolled line, excluding the gutter.
    private readonly int[] _starts;
    private int Start => GutterWidth + 1;
    private int FileEnd => AreaBoundary ?? ColumnCount;

    // Frozen prefix, scrollable middle, and optional right pane. Divider is the first of three cells.
    private readonly record struct Horizontal(int Frozen, int First, int? Divider, int Right);

    private int MinimumDivider(int frozen) => Start + _starts[frozen] +
        (frozen < FileEnd ? MinColumnWidth : -SeparatorWidth);

    private static int MaximumDivider(int width) => width - SeparatorWidth - MinColumnWidth;

    private bool PrefixFits(int frozen, int width) =>
        frozen == 0 || Start + _starts[frozen] + (frozen < ColumnCount ? MinColumnWidth : -SeparatorWidth) <= width;

    private Horizontal Arrange(GridPosition position, int width)
    {
        int frozen = Math.Clamp(position.FrozenColumns, 0, FileEnd);
        // The prefix has priority on resize. Suspend the split first, then the prefix,
        // while keeping both requested settings intact for a larger viewport.
        int? divider = null;
        if (position.PinnedSeparatorX is int requested && AreaBoundary is > 0 && FileEnd < ColumnCount &&
            MinimumDivider(frozen) <= MaximumDivider(width))
        {
            divider = Math.Clamp(requested, MinimumDivider(frozen), MaximumDivider(width));
        }

        if (!PrefixFits(frozen, width)) frozen = 0;
        bool suspended = frozen != position.FrozenColumns || (divider is null && position.PinnedSeparatorX.HasValue);
        int first = suspended ? position.TemporaryFirstColumn ?? position.FirstColumn : position.FirstColumn;
        int end = divider.HasValue ? FileEnd : ColumnCount;
        first = Math.Clamp(first, frozen, Math.Max(frozen, end - 1));
        int right = Math.Clamp(position.FirstRightColumn, FileEnd, Math.Max(FileEnd, ColumnCount - 1));
        // A divider pushed aside by a narrow window must not overwrite either pane's saved offset.
        if (divider is int split && split != position.PinnedSeparatorX && position.ScrollColumn < ColumnCount)
        {
            if (position.ScrollColumn >= FileEnd)
                right = Reveal(right, position.ScrollColumn, width - split - SeparatorWidth);
            else if (position.ScrollColumn >= frozen)
                first = Reveal(first, position.ScrollColumn, split - Start - _starts[frozen]);
        }
        return new(frozen, first, divider, right);
    }

    /// <summary>Rendering, hit testing and cell editors use the same effective regions.</summary>
    public IReadOnlyList<GridSegment> Segments(int? row, GridPosition position, int width) =>
        Render(row, width, Arrange(position, width));

    private List<GridSegment> Render(int? row, int width, Horizontal plan)
    {
        var result = new List<GridSegment>();
        if (width <= 0) return result;
        result.Add(Gutter(row, width));
        int x = Start;
        int previous = -1;
        int end = plan.Divider ?? width;
        Columns(0, plan.Frozen, end);
        Columns(plan.First, plan.Divider.HasValue ? FileEnd : ColumnCount, end);
        if (plan.Divider is int divider)
        {
            if (x < divider) result.Add(new(x, -1, new string(' ', divider - x)));
            result.Add(new(divider, -1, PinnedAreaSeparator, FileEnd));
            x = divider + SeparatorWidth;
            previous = -1;
            Columns(plan.Right, ColumnCount, width);
        }
        return result;

        void Columns(int first, int last, int limit)
        {
            for (int c = first; c < last && x < limit; c++)
            {
                if (previous >= 0)
                {
                    bool area = previous < FileEnd && c >= FileEnd;
                    bool prefix = previous + 1 == plan.Frozen;
                    string mark = area ? AreaSeparator : prefix ? FrozenSeparator : Separator;
                    result.Add(new(x, -1, TextWidth.Truncate(mark, limit - x), area ? FileEnd : prefix ? plan.Frozen : c));
                    x += SeparatorWidth;
                    if (x >= limit) break;
                }

                string text = row is int r ? Cell(r, c) : Header(c);
                result.Add(new(x, c, TextWidth.Truncate(text, limit - x)));
                x += Widths[c];
                previous = c;
            }
        }
    }

    private void ScrollHorizontal(GridPosition position, int width)
    {
        if (ColumnCount == 0) return;
        var plan = Arrange(position, width);
        int cursor = Math.Clamp(position.ScrollColumn, 0, ColumnCount - 1);
        bool temporary = plan.Frozen != position.FrozenColumns || (position.PinnedSeparatorX.HasValue && !plan.Divider.HasValue);
        if (!temporary) position.TemporaryFirstColumn = null;
        if (plan.Divider.HasValue && plan.Divider != position.PinnedSeparatorX) return;
        if (plan.Divider is int divider && cursor >= FileEnd)
        {
            position.FirstColumn = plan.First;
            position.FirstRightColumn = Reveal(plan.Right, cursor, width - divider - SeparatorWidth);
            return;
        }
        int first = cursor < plan.Frozen ? plan.First :
            Reveal(plan.First, cursor, (plan.Divider ?? width) - Start - _starts[plan.Frozen]);
        if (temporary) position.TemporaryFirstColumn = first;
        else position.FirstColumn = first;
        if (plan.Divider.HasValue) position.FirstRightColumn = plan.Right;
    }

    private int Reveal(int first, int cursor, int available)
    {
        if (cursor <= first) return cursor;
        int minimum = _starts[cursor] + Widths[cursor] - available;
        if (_starts[first] >= minimum) return first;
        int match = Array.BinarySearch(_starts, first, cursor - first, minimum);
        return match >= 0 ? match : ~match;
    }

    private int? CursorX(GridPosition position, int width)
    {
        foreach (var segment in Segments(null, position, width))
            if (segment.Column == position.Column) return segment.X;
        return null;
    }

    // A continuous pane may need to bring hidden columns back. Choose the closest whole-column
    // offset to the old cursor, without moving a cursor that is already in the right place.
    private void Anchor(GridPosition position, int width, int? oldX)
    {
        var plan = Arrange(position, width);
        int c = position.Column;
        if (oldX is int x && c >= plan.Frozen && c < ColumnCount && !(plan.Divider.HasValue && c >= FileEnd))
        {
            int desired = _starts[c] - (x - Start - _starts[plan.Frozen]);
            int first = Array.BinarySearch(_starts, plan.Frozen, c - plan.Frozen + 1, desired);
            if (first < 0)
            {
                first = Math.Min(c, ~first);
                if (first > plan.Frozen && desired - _starts[first - 1] <= _starts[first] - desired) first--;
            }
            position.FirstColumn = first;
        }
        ScrollHorizontal(position, width);
    }

    /// <summary>Updates only the file prefix. Refuse new freezes that crowd out the scrolling cells.</summary>
    public bool TryToggleFreeze(GridPosition position, int count, int width)
    {
        if (count < 0 || count > FileEnd) return false;
        int frozen = count == position.FrozenColumns ? 0 : count;
        var plan = Arrange(position, width);
        if (frozen > 0 && (!PrefixFits(frozen, width) ||
            (plan.Divider is int divider && MinimumDivider(frozen) > divider))) return false;

        int? anchor = CursorX(position, width);
        position.FrozenColumns = frozen;
        position.TemporaryFirstColumn = null;
        if (plan.First == plan.Frozen) position.FirstColumn = frozen;
        Anchor(position, width, anchor);
        return true;
    }

    /// <summary>Pins the visible boundary or joins the panes around the active cell.</summary>
    public void ToggleSeparator(GridPosition position, int width)
    {
        if (AreaBoundary is null || FileEnd <= 0 || FileEnd >= ColumnCount) return;
        if (position.PinnedSeparatorX.HasValue)
        {
            int? anchor = CursorX(position, width);
            position.PinnedSeparatorX = null;
            position.TemporaryFirstColumn = null;
            Anchor(position, width, anchor);
            return;
        }
        var plan = Arrange(position, width);
        int? x = null;
        foreach (var segment in Render(null, width, plan))
            if (segment.Boundary == FileEnd) x = segment.X;
        position.PinnedSeparatorX = x ?? width / 2;
        position.FirstRightColumn = Math.Max(FileEnd, plan.First);
        position.FirstColumn = Math.Min(plan.First, FileEnd - 1);
        ScrollHorizontal(position, width);
    }

    /// <summary>Dragging stores a new preference. Resizing only clamps the effective position.</summary>
    public void MoveSeparator(GridPosition position, int width, int delta)
    {
        if (AreaBoundary is null || delta == 0) return;
        if (!position.PinnedSeparatorX.HasValue) ToggleSeparator(position, width);
        var plan = Arrange(position, width);
        if (plan.Divider is not int divider) return;
        position.PinnedSeparatorX = Math.Clamp(divider + delta, MinimumDivider(plan.Frozen), MaximumDivider(width));
        ScrollHorizontal(position, width);
    }

    /// <summary>Steps by the width of the neighboring file column, including its separator.</summary>
    public void StepSeparator(GridPosition position, int width, int direction)
    {
        if (AreaBoundary is null || direction == 0) return;
        if (!position.PinnedSeparatorX.HasValue) ToggleSeparator(position, width);
        var plan = Arrange(position, width);
        if (plan.Divider is not int divider) return;
        int column = Math.Min(FileEnd - 1, plan.First);
        foreach (var cell in Render(null, width, plan))
            if (cell.Column >= plan.Frozen && cell.X < divider) column = cell.Column;
        if (direction > 0 && column + 1 < FileEnd) column++;
        MoveSeparator(position, width, Math.Sign(direction) * (Widths[column] + SeparatorWidth));
    }
}
