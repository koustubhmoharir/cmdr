namespace Shared.Tui.Grid;

/// <summary>
/// The selected columns of a grid: a set of column indexes, toggled one at a time or all together. Pure.
/// </summary>
public sealed class GridColumnSelection
{
    private readonly HashSet<int> _selected = [];

    /// <summary>Creates an empty selection over the columns.</summary>
    /// <param name="columnCount">The number of columns.</param>
    public GridColumnSelection(int columnCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columnCount);
        ColumnCount = columnCount;
    }

    /// <summary>The number of columns.</summary>
    public int ColumnCount { get; }

    /// <summary>The indexes of the selected columns, in no order. Empty until a column is selected.</summary>
    public IReadOnlySet<int> SelectedColumns => _selected;

    /// <summary>Whether every column is selected. False for a grid with no columns.</summary>
    public bool AllColumnsSelected => ColumnCount > 0 && _selected.Count == ColumnCount;

    /// <summary>
    /// The columns a search covers, in column order: the selected columns, or every column when none is selected. Read at each use, since the
    /// selection can change while a search is open.
    /// </summary>
    public IReadOnlyList<int> SearchColumns => _selected.Count == 0
        ? Enumerable.Range(0, ColumnCount).ToList()
        : _selected.Order().ToList();

    /// <summary>Whether a column is in the scope of a search: every column when none is selected, otherwise the selected ones.</summary>
    /// <param name="column">The column, zero-based.</param>
    public bool InSearchScope(int column) => _selected.Count == 0 || _selected.Contains(column);

    /// <summary>Selects a column that is not selected, or clears the selection of one that is.</summary>
    /// <param name="column">The column, zero-based.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> is not a column of the grid.</exception>
    public void ToggleColumn(int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, ColumnCount);
        if (!_selected.Remove(column))
        {
            _selected.Add(column);
        }
    }

    /// <summary>Selects every column, unless all of them are selected already: then the selection is cleared.</summary>
    public void ToggleAllColumns()
    {
        if (AllColumnsSelected)
        {
            _selected.Clear();
            return;
        }

        _selected.UnionWith(Enumerable.Range(0, ColumnCount));
    }

    /// <summary>Clears selected columns outside the area containing the given column.</summary>
    public void ClearOtherArea(int column, int? boundary)
    {
        if (boundary is > 0 && boundary < ColumnCount)
            _selected.RemoveWhere(selected => (selected < boundary) != (column < boundary));
    }

    /// <summary>Toggles a column, keeping selections within its area.</summary>
    public void ToggleColumn(int column, int? boundary)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, ColumnCount);
        ClearOtherArea(column, boundary);
        ToggleColumn(column);
    }

    /// <summary>Toggles all columns in the area containing the given column.</summary>
    public void ToggleAllColumns(int column, int? boundary)
    {
        if (boundary is not > 0 || boundary >= ColumnCount)
        {
            ToggleAllColumns();
            return;
        }

        int first = column < boundary ? 0 : boundary.Value;
        int end = column < boundary ? boundary.Value : ColumnCount;
        bool all = Enumerable.Range(first, end - first).All(_selected.Contains);
        _selected.Clear();
        if (!all) _selected.UnionWith(Enumerable.Range(first, end - first));
    }
}
