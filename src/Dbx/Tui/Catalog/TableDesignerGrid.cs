using Dbx.Core.Catalog;
using Shared.Tui.Grid;
using Shared.Tui;

namespace Dbx.Tui;

internal sealed class TableDesignerGrid : IGridModel, IGridData
{
    private IReadOnlyList<DraftColumn> _columns = [];
    private IReadOnlyList<DraftProblem> _problems = [];
    private static readonly int[] MinimumWidths = [18, 20, 8, 5, 12];
    public GridLayout Layout { get; private set; }
    public GridPosition Position { get; } = new();
    public GridColumnSelection Selection { get; } = new(5);
    public TableDesignerGrid()
    {
        Layout = new GridLayout(this);
    }
    public void Show(IReadOnlyList<DraftColumn> columns, IReadOnlyList<DraftProblem> problems)
    {
        _columns = columns;
        _problems = problems;
        Layout = new GridLayout(this, fixedWidth: column => Math.Max(MinimumWidths[column],
            Enumerable.Range(0, RowCount).Select(row => TextWidth.Columns(FullText(row, column))).DefaultIfEmpty().Max()));
    }
    public int ColumnCount => 5;
    public int RowCount => _columns.Count + 1;
    public bool HasGutterMarks => true;
    public string Header(int column) => new[] { "Name", "Type", "Nulls", "Key", "Default" }[column];
    public string CellText(int row, int column) => FullText(row, column);
    public string FullText(int row, int column)
    {
        if (row >= _columns.Count)
            return "";
        var c = _columns[row];
        return column switch
        {
            0 => c.Name,
            1 => c.Type,
            2 => c.Nullable ? "null" : "not null",
            3 => c.Key > 0 ? $"PK {c.Key}" : "",
            4 => c.Default,
            _ => ""
        };
    }
    public GridCellStyle Style(int row, int column) => GridCellStyle.Normal;
    public string? GutterMark(int row) => row == _columns.Count ? "+" : _problems.Any(p => p.Row == row) ? "!" : null;
    public bool IsRightAligned(int column) => false;
}
