using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

/// <summary>The cells of a test grid: the header names, the rows, the dim cells and the right-aligned columns.</summary>
internal sealed class FakeGridData(string[] headers, string[][] rows, (int Row, int Column)[] dim, int[] right) : IGridData
{
    public int ColumnCount => headers.Length;

    public int RowCount => rows.Length;

    public string Header(int column) => headers[column];

    public string CellText(int row, int column) => rows[row][column];

    public string FullText(int row, int column) => rows[row][column];

    public bool IsDim(int row, int column) => dim.Contains((row, column));

    public bool IsRightAligned(int column) => right.Contains(column);
}
