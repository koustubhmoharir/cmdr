using System.Runtime.CompilerServices;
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

    // Column transforms create a new index. Share the surviving columns' settings across undo and redo.
    private sealed class ColumnSetting
    {
        internal CsvColumnType Type;
        internal string? Format;
    }

    private readonly ConditionalWeakTable<RecordIndex, List<ColumnSetting>> _settingsByIndex = new();
    private List<ColumnSetting> _fileSettings = [];
    private readonly ConditionalWeakTable<FormulaSet, Dictionary<int, ColumnSetting>> _settingsByFormulaSet = new();
    private Dictionary<int, ColumnSetting> _formulaSettings = [];
    private long _version;
    private string[] _headers = [];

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
        UpdateColumnSettings(null);
        _data = CreateData(Map);
        Map = _data.CalculationMap();
        _complete = document.Index.Complete;
        _layout = CreateLayout(_data, Map);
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
    public int FrozenFileColumns => Math.Min(Position.FrozenColumns, Map.FileColumnCount);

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
        bool headerChanged = _version != _document.Version && !_headers.SequenceEqual(_document.Rows.HeaderFields);
        _version = _document.Version;
        if (headerChanged || BaseOf(_document) != _base || fileColumnsChanged || sampled != _data.SampledRows ||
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

    private int _lastFile;
    private int? _lastFormulaId;

    public void RememberColumn()
    {
        ColumnId id = Map[Position.Column];
        if (id.IsFormula) _lastFormulaId = id.Index;
        else _lastFile = id.Index;
    }

    public int OtherAreaColumn()
    {
        if (Map[Position.Column].IsFormula) return Math.Min(_lastFile, Map.FileColumnCount - 1);
        int last = _lastFormulaId is { } id ? Map.ViewOf(ColumnId.Formula(id)) : -1;
        return last < 0 ? Map.FileColumnCount : last;
    }

    private void UpdateColumnSettings(Func<int, int>? mapFileColumn)
    {
        _version = _document.Version;
        _headers = _document.Rows.HeaderFields.ToArray();
        if (!_settingsByIndex.TryGetValue(_document.Index, out var settings))
        {
            settings = new List<ColumnSetting>(Map.FileColumnCount);
            for (int i = 0; i < Map.FileColumnCount; i++) settings.Add(new());
            for (int old = 0; old < _fileSettings.Count; old++)
            {
                int next = mapFileColumn?.Invoke(old) ?? old;
                if (next >= 0 && next < settings.Count) settings[next] = _fileSettings[old];
            }
            _settingsByIndex.Add(_document.Index, settings);
        }
        _fileSettings = settings;
        while (_fileSettings.Count < Map.FileColumnCount) _fileSettings.Add(new());

        // Undo can return to a set whose next formula ID will be reused by a new insertion.
        FormulaSet formulas = _document.Formulas;
        if (!_settingsByFormulaSet.TryGetValue(formulas, out var formulaSettings))
        {
            formulaSettings = formulas.Columns.ToDictionary(column => column.Id,
                column => _formulaSettings.GetValueOrDefault(column.Id) ?? new ColumnSetting());
            _settingsByFormulaSet.Add(formulas, formulaSettings);
        }
        _formulaSettings = formulaSettings;
    }

    private ColumnSetting Setting(ColumnId id) => id.IsFormula ? _formulaSettings[id.Index] : _fileSettings[id.Index];

    public CsvColumnType ColumnTypeOverride(int viewColumn) => Setting(Map[viewColumn]).Type;

    /// <summary>Changes the view only. Auto restores inference from the data sample.</summary>
    public void SetColumnType(IEnumerable<int> viewColumns, CsvColumnType type, string? format = null)
    {
        foreach (int column in viewColumns)
        {
            ColumnSetting setting = Setting(Map[column]);
            setting.Type = type;
            setting.Format = format;
        }
        _data = CreateData(Map);
        Map = _data.CalculationMap();
        _layout = CreateLayout(_data, Map);
        _engine.Update(Map);
    }

    private CsvGridData CreateData(ColumnMap map)
    {
        var types = new Dictionary<ColumnId, CsvColumnType>();
        var formats = new Dictionary<ColumnId, string>();
        foreach (ColumnId id in Map.View)
        {
            ColumnSetting setting = Setting(id);
            if (setting.Type != CsvColumnType.Auto) types[id] = setting.Type;
            if (setting.Format is { } format) formats[id] = format;
        }
        return new CsvGridData(_document.Rows, map, _document.Formulas, _engine, _beforeFormulaDraw, types, formats);
    }

    /// <summary>Refreshes inferred formula types after publication without changing column widths.</summary>
    public void RefreshFormulaAlignment()
    {
        if (_data.RefreshFormulaTypes()) _layout = _layout.Realigned();
    }

    // Allow the longest type label and the stale mark without shifting the grid when results arrive.
    private GridLayout CreateLayout(CsvGridData data, ColumnMap map) => new(data, SampleRowsOf(_document),
        fixedWidth: column => map[column].IsFormula
            ? Math.Max(TextWidth.Columns(data.ColumnRawName(column) ?? string.Empty),
                CsvGridData.ColumnName(column).Length + (_document.FormulaMode == FormulaMode.Basic ? " DateTime ƒ!" : " DateTime ƒ").Length)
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
        UpdateColumnSettings(mapFileColumn);
        _data = CreateData(Map);
        Map = _data.CalculationMap();
        _layout = CreateLayout(_data, Map);
        if (ReferenceEquals(previous, Map) && mapFileColumn is null)
        {
            return;
        }

        int oldCursor = Position.Column;
        if (Position.AnchorColumn is { } anchor)
        {
            // With everything selected, the range is the area of the cursor.
            bool all = Position.AllSelected;
            int files = previous.FileColumnCount;
            int first = !all ? Math.Min(anchor, oldCursor) : oldCursor < files ? 0 : files;
            int last = !all ? Math.Max(anchor, oldCursor) : oldCursor < files ? files - 1 : previous.Count - 1;
            int start = Exact(first);
            if (start < 0 || Enumerable.Range(first, last - first + 1).Any(column => Exact(column) != start + column - first))
            {
                Position.ClearRange();
            }
            else
            {
                Position.AnchorColumn = Exact(anchor);
                Position.AllSelected = all;
            }
        }

        _lastFile = Math.Clamp(AtOrLeft(_lastFile), 0, fileColumns - 1);
        Position.FirstRightColumn = Map.HasFormulas
            ? Math.Max(fileColumns, AtOrLeft(Position.FirstRightColumn)) : 0;
        if (!Map.HasFormulas) Position.PinnedSeparatorX = null;
        Position.Column = Math.Max(0, AtOrLeft(oldCursor));
        Position.FirstColumn = Math.Max(0, AtOrLeft(Position.FirstColumn));
        Position.FrozenColumns = AtOrLeft(Position.FrozenColumns - 1) + 1;
        // A selected column that is gone is not selected any more: no other column takes its place.
        var selection = new GridColumnSelection(_data.ColumnCount);
        foreach (int view in _selection.SelectedColumns.Select(Exact).Where(view => view >= 0))
        {
            selection.ToggleColumn(view, _layout.AreaBoundary);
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
