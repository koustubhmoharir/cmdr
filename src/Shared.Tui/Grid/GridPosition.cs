namespace Shared.Tui.Grid;

/// <summary>
/// A cursor and a scroll position: the row and the column of the cursor, and the first row and the first column shown. Used by a grid, which
/// keeps its place when shown again.
/// </summary>
public sealed class GridPosition
{
    /// <summary>The row of the cursor, zero-based.</summary>
    public int Row { get; set; }

    /// <summary>The column of the cursor, zero-based.</summary>
    public int Column { get; set; }

    /// <summary>The first row shown, zero-based.</summary>
    public int FirstRow { get; set; }

    /// <summary>The first column shown, zero-based. Columns scroll whole, so a cell is shown from its first character.</summary>
    public int FirstColumn { get; set; }

    /// <summary>The first column shown in the right area when its separator is pinned.</summary>
    public int FirstRightColumn { get; set; }

    /// <summary>The requested screen position of the pinned area separator, or null when unpinned.</summary>
    public int? PinnedSeparatorX { get; set; }

    /// <summary>
    /// The number of leading columns that are frozen (columns 0 to this number minus one), or 0 for none. They stay on the screen while the other
    /// columns scroll. This preference survives a temporary shortage of screen space.
    /// </summary>
    public int FrozenColumns { get; set; }

    // Narrow windows use their own horizontal offset while the requested layout is suspended.
    internal int? TemporaryFirstColumn { get; set; }

    /// <summary>
    /// The row of the corner opposite the current cell, or null when there is no range.
    /// Shift moves this corner while keeping Row and Column on the starting cell.
    /// </summary>
    public int? AnchorRow
    {
        get => _anchorRow;
        set
        {
            _anchorRow = value;
            AllSelected = false;
        }
    }

    /// <summary>The column of the opposite corner, or null when there is no range.</summary>
    public int? AnchorColumn
    {
        get => _anchorColumn;
        set
        {
            _anchorColumn = value;
            AllSelected = false;
        }
    }

    /// <summary>
    /// Whether every cell of the current cell's area is selected, whatever the corners say. The corners are then on the current cell, so
    /// that Shift starts a new range there. Setting a corner ends it.
    /// </summary>
    public bool AllSelected { get; set; }

    private int? _anchorRow;
    private int? _anchorColumn;

    // Follow the moving corner while a key or a drag extends the range.
    internal bool FollowRangeEnd { get; set; }
    internal int ScrollRow => FollowRangeEnd ? AnchorRow ?? Row : Row;
    internal int ScrollColumn => FollowRangeEnd ? AnchorColumn ?? Column : Column;

    /// <summary>Drops the range selection: the cursor cell alone is selected from then on.</summary>
    public void ClearRange()
    {
        FollowRangeEnd = false;
        AnchorRow = null;
        AnchorColumn = null;
    }
}
