namespace Shared.Tui.Grid;

/// <summary>The cells a DataGrid shows. Row and column indexes are zero-based.</summary>
public interface IGridData
{
    /// <summary>The number of columns.</summary>
    int ColumnCount { get; }

    /// <summary>The number of rows.</summary>
    int RowCount { get; }

    /// <summary>The name of a column, unfitted.</summary>
    /// <param name="column">The column, zero-based.</param>
    string Header(int column);

    /// <summary>The text of a cell in the grid, before it is fitted to its column (one line).</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    string CellText(int row, int column);

    /// <summary>The full text of a cell, for the value viewer and copy.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    string FullText(int row, int column);

    /// <summary>Whether a cell is drawn dim (dbx: NULL).</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    bool IsDim(int row, int column);

    /// <summary>Whether a column is right-aligned (dbx: numeric).</summary>
    /// <param name="column">The column, zero-based.</param>
    bool IsRightAligned(int column);
}
