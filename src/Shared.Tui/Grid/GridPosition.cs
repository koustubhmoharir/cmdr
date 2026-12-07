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

    /// <summary>
    /// The number of leading columns that are frozen (columns 0 to this number minus one), or 0 for none. They stay on the screen while the other
    /// columns scroll. When it is positive, <see cref="FirstColumn"/> is never inside the frozen columns.
    /// </summary>
    public int FrozenColumns { get; set; }

    /// <summary>
    /// The row of the anchor of a range selection (see <see cref="DataGrid.AllowsRangeSelection"/>), or null when there is no range. The selection is
    /// the rectangle between the anchor and the cursor.
    /// </summary>
    public int? AnchorRow { get; set; }

    /// <summary>The column of the anchor of a range selection, or null when there is no range.</summary>
    public int? AnchorColumn { get; set; }

    /// <summary>Drops the range selection: the cursor cell alone is selected from then on.</summary>
    public void ClearRange()
    {
        AnchorRow = null;
        AnchorColumn = null;
    }
}
