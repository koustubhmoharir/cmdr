using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

/// <summary>
/// What the grid shows of a CSV document: the layout over its cells, the cursor and scroll position, and the column selection. The layout
/// and its data are made again by <see cref="Refresh"/> when the document changes in a way they do not follow: the column count grows, the base
/// of the document changes (an edit's snapshot, a save, a generation), or the number of sampled rows changes while the scan reads the first ones.
/// The position is kept (clamped to the new layout) and the selected columns that still exist are kept. UI thread only.
/// </summary>
internal sealed class CsvGridModel : IGridModel
{
    // The number of bits the document's version keeps for the overlay: the base's version is above them (see CsvDocument.Version).
    private const int BaseShift = 32;

    private readonly CsvDocument _document;
    private CsvGridData _data;
    private GridLayout _layout;
    private GridColumnSelection _selection;
    private long _base;

    // Whether the index was complete when the layout was made: the widths sample the last rows once it is, so the layout is made again then.
    private bool _complete;

    /// <summary>Lays out the document's cells as they are now, with the cursor on the first cell.</summary>
    /// <param name="document">The document, which stays open while the model shows it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <c>null</c>.</exception>
    public CsvGridModel(CsvDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        Position = new GridPosition();
        Map = ColumnMap.Identity(ColumnCountOf(document));
        _data = new CsvGridData(document.Rows, Map);
        _complete = document.Index.Complete;
        _layout = new GridLayout(_data, SampleRowsOf(document));
        _selection = new GridColumnSelection(_data.ColumnCount);
        _base = BaseOf(document);
    }

    /// <summary>The layout over the cells. Replaced by <see cref="Refresh"/>.</summary>
    public GridLayout Layout => _layout;

    /// <summary>The column identities of the current layout. Replaced with the layout.</summary>
    public ColumnMap Map { get; private set; }

    /// <summary>The cursor and scroll position: the same object for the model's life.</summary>
    public GridPosition Position { get; }

    /// <summary>The selected columns. Replaced with the layout when the column count changes.</summary>
    public GridColumnSelection Selection => _selection;

    /// <summary>
    /// The number of columns the document has now: the most fields of any row or of the header with the edits applied (an edit that appends
    /// fields, a paste wider than the file, an inserted row under a wider header), and at least one.
    /// </summary>
    /// <param name="document">The document.</param>
    public static int ColumnCountOf(CsvDocument document) => Math.Max(1, document.Rows.MaxFieldCount);

    /// <summary>Counts the file columns in the frozen view prefix.</summary>
    public int FrozenFileColumns => Position.FrozenColumns == 0 ? 0 : Map.GapOf(Position.FrozenColumns - 1) + 1;

    /// <summary>Freezes the view through the last file column of the given file prefix, clamped to the file columns in the map.</summary>
    public void FreezeFileColumns(int fileColumnCount)
    {
        int count = Math.Min(fileColumnCount, Map.FileColumnCount);
        Position.FrozenColumns = count == 0 ? 0 : Map.ViewOfFile(count - 1) + 1;
    }

    /// <summary>
    /// Makes the layout again when the document has changed in a way the layout does not follow (see the class remarks), then keeps the
    /// cursor and scroll on rows and columns that exist.
    /// </summary>
    public void Refresh()
    {
        int sampled = Math.Min(GridLayout.WidthSampleRows, _document.Rows.RowCount);
        bool complete = _document.Index.Complete;
        if (BaseOf(_document) != _base || ColumnCountOf(_document) > Map.FileColumnCount || sampled != _data.SampledRows || complete != _complete)
        {
            Recreate();
        }

        Clamp();
    }

    /// <summary>
    /// The rows whose values decide the widths: the first <see cref="GridLayout.WidthSampleRows"/> rows, and once the index is complete, the last
    /// ones too, so that a wide value at the end of the file is not cut. Each row once, in order.
    /// </summary>
    private static IReadOnlyList<int> SampleRowsOf(CsvDocument document)
    {
        int rows = document.RowCount;
        int first = Math.Min(GridLayout.WidthSampleRows, rows);
        var sample = new List<int>(first);
        for (int row = 0; row < first; row++)
        {
            sample.Add(row);
        }

        if (document.Index.Complete)
        {
            for (int row = Math.Max(first, rows - GridLayout.WidthSampleRows); row < rows; row++)
            {
                sample.Add(row);
            }
        }

        return sample;
    }

    // The layout and the selection over the document's columns now; the selected columns that still exist stay selected.
    private void Recreate()
    {
        _base = BaseOf(_document);
        _complete = _document.Index.Complete;
        ColumnMap previous = Map;
        Map = ColumnMap.Identity(ColumnCountOf(_document));
        _data = new CsvGridData(_document.Rows, Map);
        _layout = new GridLayout(_data, SampleRowsOf(_document));

        var selection = new GridColumnSelection(_data.ColumnCount);
        foreach (int column in _selection.SelectedColumns)
        {
            int view = Map.ViewOf(previous[column]);
            if (view >= 0)
            {
                selection.ToggleColumn(view);
            }
        }

        _selection = selection;
    }

    // Keeps the cursor and the scroll within the rows and columns of the layout.
    private void Clamp()
    {
        int lastRow = Math.Max(0, _layout.RowCount - 1);
        int lastColumn = Math.Max(0, _layout.ColumnCount - 1);
        Position.Row = Math.Clamp(Position.Row, 0, lastRow);
        Position.FirstRow = Math.Clamp(Position.FirstRow, 0, lastRow);
        Position.Column = Math.Clamp(Position.Column, 0, lastColumn);
        Position.FirstColumn = Math.Clamp(Position.FirstColumn, 0, lastColumn);
        Position.FrozenColumns = Math.Clamp(Position.FrozenColumns, 0, _layout.ColumnCount);
    }

    // The base's part of the document's version: it changes with the base and the generation, not with the overlay's edits.
    private static long BaseOf(CsvDocument document) => document.Version >> BaseShift;
}
