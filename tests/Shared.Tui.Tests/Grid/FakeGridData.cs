using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

/// <summary>
/// The cells of a test grid: the header names, the rows, the dim cells and the right-aligned columns, and optionally the styles of other cells
/// (edited, marked) and the gutter marks of rows. Without marks the gutter has no mark column.
/// </summary>
internal sealed class FakeGridData(
    string[] headers,
    string[][] rows,
    (int Row, int Column)[] dim,
    int[] right,
    (int Row, int Column, GridCellStyle Style)[]? styles = null,
    (int Row, string Mark)[]? marks = null) : IGridData
{
    public int ColumnCount => headers.Length;

    public int RowCount => rows.Length;

    public bool HasGutterMarks => marks is not null;

    public string Header(int column) => headers[column];

    public string CellText(int row, int column) => rows[row][column];

    public string FullText(int row, int column) => rows[row][column];

    public GridCellStyle Style(int row, int column)
    {
        if (dim.Contains((row, column)))
        {
            return GridCellStyle.Dim;
        }

        foreach ((int Row, int Column, GridCellStyle Style) styled in styles ?? [])
        {
            if (styled.Row == row && styled.Column == column)
            {
                return styled.Style;
            }
        }

        return GridCellStyle.Normal;
    }

    public string? GutterMark(int row) => marks?.FirstOrDefault(mark => mark.Row == row).Mark;

    public bool IsRightAligned(int column) => right.Contains(column);
}
