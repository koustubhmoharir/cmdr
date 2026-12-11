using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

/// <summary>
/// What the grid shows of a CSV document: the layout over its cells, the cursor and scroll position, and the column selection. The layout
/// and its data are made again by <see cref="Refresh"/> when the document changes in a way they do not follow: the column count grows, the base
/// of the document changes (an edit's snapshot, a save, a generation), or the number of sampled rows changes while the scan reads the first ones.
/// Formula revisions also recreate the layout. Positions and selections follow column identities. UI thread only.
/// </summary>
internal sealed class CsvGridModel : IGridModel
{
    // The number of bits the document's version keeps for the overlay: the base's version is above them (see CsvDocument.Version).
    private const int BaseShift = 32;

    /// <summary>The minimum display width of a formula column.</summary>
    private const int MinFormulaWidth = 10;

    private readonly CsvDocument _document;
    private readonly FormulaEngine _engine;
    private readonly Action? _beforeFormulaDraw;
    private CsvGridData _data;
    private GridLayout _layout;
    private GridColumnSelection _selection;
    private long _base;
    private long _formulaRevision;

    // Whether the index was complete when the layout was made: the widths sample the last rows once it is, so the layout is made again then.
    private bool _complete;

    /// <summary>Lays out the document's cells as they are now, with the cursor on the first cell.</summary>
    /// <param name="document">The document, which stays open while the model shows it.</param>
    /// <param name="engine">The engine owned by the document's window.</param>
    /// <param name="beforeFormulaDraw">Updates page demand to match the viewport.</param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <c>null</c>.</exception>
    public CsvGridModel(CsvDocument document, FormulaEngine engine, Action? beforeFormulaDraw = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document;
        _engine = engine;
        _beforeFormulaDraw = beforeFormulaDraw;
        Position = new GridPosition();
        Map = new ColumnMap(ColumnCountOf(document), document.Formulas.Placements);
        _formulaRevision = document.Formulas.Revision;
        _data = new CsvGridData(document.Rows, Map, document.Formulas, _engine, _beforeFormulaDraw);
        _complete = document.Index.Complete;
        _layout = CreateLayout();
        _selection = new GridColumnSelection(_data.ColumnCount);
        _base = BaseOf(document);
    }

    /// <summary>The layout over the cells. Replaced by <see cref="Refresh"/>.</summary>
    public GridLayout Layout => _layout;

    /// <summary>The CSV data shown by the current layout.</summary>
    public CsvGridData Data => _data;

    /// <summary>The column identities of the current layout.</summary>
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
    /// <param name="mapFileColumn">Maps a pre-transform file index to its new index, or to -1 if it was removed.</param>
    public void Refresh(Func<int, int>? mapFileColumn = null)
    {
        int sampled = Math.Min(GridLayout.WidthSampleRows, _document.Rows.RowCount);
        bool complete = _document.Index.Complete;
        int fileColumns = ColumnCountOf(_document);
        bool fileColumnsChanged = fileColumns > Map.FileColumnCount || (Map.HasFormulas && fileColumns < Map.FileColumnCount);
        if (BaseOf(_document) != _base || fileColumnsChanged || sampled != _data.SampledRows ||
            complete != _complete || _document.Formulas.Revision != _formulaRevision)
        {
            Recreate(fileColumns, mapFileColumn);
        }

        if (Position.AnchorRow is { } anchor && Math.Max(anchor, Position.Row) >= _layout.RowCount)
        {
            Position.ClearRange();
        }

        Clamp();
    }

    /// <summary>Updates the layout once when newly published values change a formula column's alignment.</summary>
    public void RefreshFormulaAlignment()
    {
        if (Enumerable.Range(0, Map.Count).Any(column =>
            Map[column].IsFormula && _layout.RightAligned[column] != _data.IsRightAligned(column)))
        {
            _layout = _layout.Realigned();
        }
    }

    /// <summary>Measures file columns and reserves space for the stale mark in basic-mode formula headers.</summary>
    private GridLayout CreateLayout() => new(_data, SampleRowsOf(_document),
        fixedWidth: column => Map[column].IsFormula
            ? Math.Max(TextWidth.Columns(_data.FormulaHeader(column, stale: _document.FormulaMode == FormulaMode.Basic)), MinFormulaWidth)
            : null);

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

    /// <summary>Rebuilds the layout and carries positions across a new map using the previous column identities.</summary>
    private void Recreate(int fileColumns, Func<int, int>? mapFileColumn)
    {
        _base = BaseOf(_document);
        _complete = _document.Index.Complete;
        ColumnMap previous = Map;
        FormulaSet formulas = _document.Formulas;
        if (fileColumns != previous.FileColumnCount || formulas.Revision != _formulaRevision)
        {
            Map = new ColumnMap(fileColumns, formulas.Placements);
        }

        _formulaRevision = formulas.Revision;
        _data = new CsvGridData(_document.Rows, Map, formulas, _engine, _beforeFormulaDraw);
        _layout = CreateLayout();
        if (ReferenceEquals(previous, Map) && mapFileColumn is null)
        {
            return;
        }

        int oldCursor = Position.Column;
        if (Position.AnchorColumn is { } anchor)
        {
            int first = Math.Min(anchor, oldCursor);
            int last = Math.Max(anchor, oldCursor);
            int start = Exact(first);
            if (start < 0 || Enumerable.Range(first, last - first + 1).Any(column => Exact(column) != start + column - first))
            {
                Position.ClearRange();
            }
            else
            {
                Position.AnchorColumn = Exact(anchor);
            }
        }

        Position.Column = Math.Max(0, AtOrLeft(oldCursor));
        Position.FirstColumn = Math.Max(0, AtOrLeft(Position.FirstColumn));
        Position.FrozenColumns = AtOrLeft(Position.FrozenColumns - 1) + 1;
        var selection = new GridColumnSelection(_data.ColumnCount);
        foreach (int view in _selection.SelectedColumns.Select(column => Math.Max(0, AtOrLeft(column))).Distinct())
        {
            selection.ToggleColumn(view);
        }

        _selection = selection;

        int Exact(int old)
        {
            ColumnId id = previous[old];
            if (!id.IsFormula && mapFileColumn is not null)
            {
                int mapped = mapFileColumn(id.Index);
                return mapped < 0 ? -1 : Map.ViewOfFile(mapped);
            }

            return Map.ViewOf(id);
        }

        int AtOrLeft(int old)
        {
            for (int column = Math.Min(old, previous.Count - 1); column >= 0; column--)
            {
                int view = Exact(column);
                if (view >= 0)
                {
                    return view;
                }
            }

            return -1;
        }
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
