namespace Shared.Tui.Grid;

/// <summary>
/// A rectangle of cells of a grid, from its first to its last row and column, both ends included, zero-based. The range selection of a
/// <see cref="DataGrid"/> is the rectangle between its anchor and its cursor.
/// </summary>
/// <param name="FirstRow">The first row, zero-based.</param>
/// <param name="FirstColumn">The first column, zero-based.</param>
/// <param name="LastRow">The last row, zero-based, at or after <paramref name="FirstRow"/>.</param>
/// <param name="LastColumn">The last column, zero-based, at or after <paramref name="FirstColumn"/>.</param>
public readonly record struct GridRange(int FirstRow, int FirstColumn, int LastRow, int LastColumn)
{
    /// <summary>The number of rows in the range.</summary>
    public int RowCount => LastRow - FirstRow + 1;

    /// <summary>The number of columns in the range.</summary>
    public int ColumnCount => LastColumn - FirstColumn + 1;

    /// <summary>Whether a cell lies in the range.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public bool Contains(int row, int column) => row >= FirstRow && row <= LastRow && column >= FirstColumn && column <= LastColumn;

    /// <summary>The smallest range that holds both cells: the rectangle between them, corner to corner.</summary>
    /// <param name="a">One corner.</param>
    /// <param name="b">The other corner.</param>
    public static GridRange Between(GridCell a, GridCell b) => new(
        Math.Min(a.Row, b.Row),
        Math.Min(a.Column, b.Column),
        Math.Max(a.Row, b.Row),
        Math.Max(a.Column, b.Column));
}
