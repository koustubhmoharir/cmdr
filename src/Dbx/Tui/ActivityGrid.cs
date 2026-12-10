using Shared.Tui.Grid;

namespace Dbx.Tui;

/// <summary>The cells of the Activity rows as the grid shows them, over <see cref="ActivityRows"/>. Pure.</summary>
internal sealed class ActivityGridData : IGridData
{
    private readonly IReadOnlyList<ActivityRow> _rows;

    /// <summary>Creates the data of the rows, in their order.</summary>
    /// <param name="rows">The rows shown.</param>
    public ActivityGridData(IReadOnlyList<ActivityRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _rows = rows;
    }

    /// <inheritdoc/>
    public int ColumnCount => ActivityRows.Headers.Count;

    /// <inheritdoc/>
    public int RowCount => _rows.Count;

    /// <inheritdoc/>
    public bool HasGutterMarks => false;

    /// <inheritdoc/>
    public string Header(int column) => ActivityRows.Headers[column];

    /// <inheritdoc/>
    public string CellText(int row, int column) => ActivityRows.Cells(_rows[row])[column].Text;

    /// <inheritdoc/>
    public string FullText(int row, int column) => ActivityRows.FullText(_rows[row], column);

    /// <inheritdoc/>
    public GridCellStyle Style(int row, int column) => ActivityRows.Cells(_rows[row])[column].Dim ? GridCellStyle.Dim : GridCellStyle.Normal;

    /// <inheritdoc/>
    public string? GutterMark(int row) => null;

    /// <inheritdoc/>
    public bool IsRightAligned(int column) => column == ActivityRows.SessionColumn;
}

/// <summary>
/// The model of the Activity grid: the layout of the current rows, and the cursor and scroll, which are kept across the loads. A load replaces
/// the layout with one over its rows (<see cref="Show"/>), and the position is then set by the view.
/// </summary>
internal sealed class ActivityGridModel : IGridModel
{
    /// <summary>Creates the model, with no rows.</summary>
    public ActivityGridModel()
    {
        Layout = new GridLayout(new ActivityGridData([]));
        Selection = new GridColumnSelection(ActivityRows.Headers.Count);
    }

    /// <inheritdoc/>
    public GridLayout Layout { get; private set; }

    /// <inheritdoc/>
    public GridPosition Position { get; } = new();

    /// <inheritdoc/>
    public GridColumnSelection Selection { get; }

    /// <summary>Lays out the grid over the rows. The cursor and scroll are kept; the caller keeps them in range.</summary>
    /// <param name="rows">The rows shown.</param>
    public void Show(IReadOnlyList<ActivityRow> rows) => Layout = new GridLayout(new ActivityGridData(rows));
}
