using Shared.Tui.Grid;
using Terminal.Gui.Drawing;

namespace Dbx.Tui;

/// <summary>The cells of the Transaction logs rows as the grid shows them, over <see cref="TransactionLogRows"/>. Pure.</summary>
internal sealed class TransactionLogGridData(IReadOnlyList<TransactionLogRow> rows) : IGridData
{
    /// <inheritdoc/>
    public int ColumnCount => TransactionLogRows.Headers.Count;

    /// <inheritdoc/>
    public int RowCount => rows.Count;

    /// <inheritdoc/>
    public bool HasGutterMarks => false;

    /// <inheritdoc/>
    public string Header(int column) => TransactionLogRows.Headers[column];

    /// <inheritdoc/>
    public string CellText(int row, int column) => TransactionLogRows.Cells(rows[row])[column].Text;

    /// <inheritdoc/>
    public string FullText(int row, int column) => TransactionLogRows.FullText(rows[row], column);

    /// <inheritdoc/>
    public GridCellStyle Style(int row, int column) => TransactionLogRows.Cells(rows[row])[column].Style;

    /// <summary>
    /// The colour of a cell's text, picked on the background the grid draws the cell on: the cursor's cell is drawn on the cursor's background, so
    /// its text still reads. A cell without a tone keeps the grid's own colours.
    /// </summary>
    public Color? CellForeground(int row, int column, Color background) =>
        TransactionLogRows.Cells(rows[row])[column].Tone is { } tone ? tone.On(background) : null;

    /// <inheritdoc/>
    public string? GutterMark(int row) => null;

    /// <inheritdoc/>
    public bool IsRightAligned(int column) => column is TransactionLogRows.SizeColumn or TransactionLogRows.UsedColumn;
}

/// <summary>The model of the Transaction logs grid: the layout of the current rows, and the cursor and scroll, which are kept.</summary>
internal sealed class TransactionLogGridModel : IGridModel
{
    /// <inheritdoc/>
    public GridLayout Layout { get; private set; } = new(new TransactionLogGridData([]));

    /// <inheritdoc/>
    public GridPosition Position { get; } = new();

    /// <inheritdoc/>
    public GridColumnSelection Selection { get; } = new(TransactionLogRows.Headers.Count);

    /// <summary>Lays out the grid over the rows.</summary>
    public void Show(IReadOnlyList<TransactionLogRow> rows) => Layout = new GridLayout(new TransactionLogGridData(rows));
}
