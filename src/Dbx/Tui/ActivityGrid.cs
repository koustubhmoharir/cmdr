using System.Globalization;
using Shared.Tui.Grid;

namespace Dbx.Tui;

/// <summary>
/// The cells of the Sessions rows as the grid shows them, over <see cref="ActivityRows"/>: the grid's columns are the logical columns of
/// <see cref="Columns"/> in order, so that column <c>c</c> of the grid is the logical column <c>Columns[c]</c>. Pure.
/// </summary>
internal sealed class ActivityGridData : IGridData
{
    private readonly IReadOnlyList<ActivityRow> _rows;
    private readonly IReadOnlyList<int> _columns;

    /// <summary>Creates the data of the rows, in their order.</summary>
    /// <param name="rows">The rows shown.</param>
    /// <param name="columns">
    /// The logical columns the grid shows, in order (see <see cref="ActivityRows.Columns"/>); null for every column.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A column is not one of the logical columns.</exception>
    public ActivityGridData(IReadOnlyList<ActivityRow> rows, IReadOnlyList<int>? columns = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _rows = rows;
        _columns = columns ?? ActivityRows.Columns(showDatabase: true);
        foreach (int column in _columns)
        {
            if (column < 0 || column >= ActivityRows.Headers.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(columns), column, "There is no column with this index.");
            }
        }
    }

    /// <inheritdoc/>
    public int ColumnCount => _columns.Count;

    /// <inheritdoc/>
    public int RowCount => _rows.Count;

    /// <inheritdoc/>
    public bool HasGutterMarks => false;

    /// <inheritdoc/>
    public string Header(int column) => ActivityRows.Headers[_columns[column]];

    /// <inheritdoc/>
    public string CellText(int row, int column) => ActivityRows.Cells(_rows[row])[_columns[column]].Text;

    /// <inheritdoc/>
    public string FullText(int row, int column) => ActivityRows.FullText(_rows[row], _columns[column]);

    /// <inheritdoc/>
    public GridCellStyle Style(int row, int column) => ActivityRows.Cells(_rows[row])[_columns[column]].Dim ? GridCellStyle.Dim : GridCellStyle.Normal;

    /// <inheritdoc/>
    public string? GutterMark(int row) => null;

    /// <summary>
    /// The Session cell's note, <c>[#N]</c> or <c>[connection #N]</c>, is drawn dim: from the space before it, which is the index after the session id.
    /// -1 for a row with no owner, and for every other column.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public int DimFrom(int row, int column)
    {
        ActivityRow item = _rows[row];
        return _columns[column] == ActivityRows.SessionColumn && item.Tab.Length > 0
            ? item.Session.SessionId.ToString(CultureInfo.InvariantCulture).Length
            : -1;
    }

    /// <summary>No column is right-aligned: the session id is left-aligned with the others.</summary>
    /// <param name="column">The column, zero-based.</param>
    public bool IsRightAligned(int column) => false;
}

/// <summary>
/// The model of the Sessions grid: the layout of the current rows and their columns, and the cursor and scroll, which are kept across the loads. A
/// load replaces the layout with one over its rows (<see cref="Show"/>), and the position is then set by the view.
/// </summary>
internal sealed class ActivityGridModel : IGridModel
{
    /// <summary>Creates the model, with no rows and every column.</summary>
    public ActivityGridModel()
    {
        Layout = new GridLayout(new ActivityGridData([]));
        Selection = new GridColumnSelection(ActivityRows.Columns(showDatabase: true).Count);
    }

    /// <inheritdoc/>
    public GridLayout Layout { get; private set; }

    /// <inheritdoc/>
    public GridPosition Position { get; } = new();

    /// <inheritdoc/>
    public GridColumnSelection Selection { get; private set; }

    /// <summary>
    /// Lays out the grid over the rows, with the given logical columns. The cursor and scroll are kept; the caller keeps them in range and maps the
    /// cursor's column onto the new columns. The column selection is started again only when the number of columns changes.
    /// </summary>
    /// <param name="rows">The rows shown.</param>
    /// <param name="columns">The logical columns shown, in order (see <see cref="ActivityRows.Columns"/>).</param>
    public void Show(IReadOnlyList<ActivityRow> rows, IReadOnlyList<int> columns)
    {
        Layout = new GridLayout(new ActivityGridData(rows, columns));
        if (Selection.ColumnCount != columns.Count)
        {
            Selection = new GridColumnSelection(columns.Count);
        }
    }
}
