using System.Text;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;

namespace Csvedit.Tui;

/// <summary>
/// The cells of a CSV document as the grid shows them: the fields of its rows (live, through <see cref="IDocumentRows"/>), with the header's
/// names or the spreadsheet letters of the columns, and each value on one line. A value's line breaks show as <c>↵</c>, a tab as <c>→</c>, the
/// other control characters as their Control Pictures, and a cell the row does not have as a dim <c>·</c>.
/// </summary>
/// <remarks>
/// The column count is fixed when the data is created (the grid model makes new data when it grows). File column types use the first 100 data rows.
/// Formula types refresh as results become available.
/// </remarks>
internal sealed class CsvGridData : IGridData
{
    /// <summary>The message for a pending formula value.</summary>
    internal const string ComputingFormulas = "Computing formulas…";

    // The mark of a cell the row does not have.
    private const string Missing = "·";
    private const string Pending = "…";

    // The mark of a truncated value, at the end of its shown text; the shown text is cut to TruncatedWidth columns (the cell's widest is 40).
    private const string TruncatedMark = "✂";
    private const int TruncatedWidth = 38;

    // The characters of a truncated value read for its shown text: more than a cell shows.
    private const int TruncatedSample = 200;

    // The marks of the gutter: a malformed record, and an inserted row.
    private const string MalformedMark = "⚠";
    private const string InsertedMark = "+";

    // The shown forms of a line break, a tab and DEL; the other C0 controls are the Control Pictures, at U+2400 plus the code.
    private const char LineBreak = '↵';
    private const char TabMark = '→';
    private const char DeleteMark = '␡';
    private const char ControlPictures = '␀';

    // The letters of the spreadsheet columns that stand in for the names of a file without a header.
    private const int Alphabet = 26;

    private readonly IDocumentRows _rows;
    private readonly ColumnMap _map;
    private readonly CsvColumnType[] _types;
    private readonly string?[] _dateFormats;
    private readonly IReadOnlyDictionary<ColumnId, string> _requestedDateFormats;
    private readonly IReadOnlyDictionary<ColumnId, CsvColumnType> _overrides;
    private readonly Dictionary<int, string> _formulaNames;
    private readonly FormulaEngine? _engine;
    private readonly Action? _beforeFormulaDraw;

    /// <summary>
    /// Creates the data over the rows, with a fixed number of columns, and decides the numeric columns from the rows that exist now.
    /// </summary>
    /// <param name="rows">The rows of the document, for reading.</param>
    /// <param name="map">The columns in the view.</param>
    /// <param name="formulas">The current formula column definitions.</param>
    /// <param name="engine">The engine that publishes computed values on the UI thread.</param>
    /// <param name="beforeFormulaDraw">Synchronizes page demand with the viewport before drawing a formula.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public CsvGridData(IDocumentRows rows, ColumnMap map, FormulaSet? formulas = null, FormulaEngine? engine = null,
        Action? beforeFormulaDraw = null, IReadOnlyDictionary<ColumnId, CsvColumnType>? overrides = null,
        IReadOnlyDictionary<ColumnId, string>? dateFormats = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        _rows = rows;
        _map = map;
        _formulaNames = formulas?.Columns.ToDictionary(column => column.Id, column => column.Name) ?? [];
        _engine = engine;
        _beforeFormulaDraw = beforeFormulaDraw;
        SampledRows = Math.Min(GridLayout.WidthSampleRows, rows.RowCount);
        _overrides = overrides is null ? new Dictionary<ColumnId, CsvColumnType>() : new Dictionary<ColumnId, CsvColumnType>(overrides);
        _requestedDateFormats = dateFormats is null ? new Dictionary<ColumnId, string>() : new Dictionary<ColumnId, string>(dateFormats);
        _types = new CsvColumnType[map.Count];
        _dateFormats = new string?[map.Count];
        ShowHeaderNames = rows.HeaderFields.Any(name => !string.IsNullOrWhiteSpace(name));
        var sampledFields = new IReadOnlyList<string>[Math.Min(100, SampledRows)];
        for (int row = 0; row < sampledFields.Length; row++) sampledFields[row] = rows.Fields(row);
        for (int column = 0; column < map.Count; column++)
        {
            (_types[column], _dateFormats[column]) = InferColumn(column, sampledFields);
        }
    }

    /// <summary>The number of columns, fixed at creation.</summary>
    public int ColumnCount => _map.Count;
    public int? AreaBoundary => _map.HasFormulas ? _map.FileColumnCount : null;

    /// <summary>The number of rows, live: the rows the document has now.</summary>
    public int RowCount => _rows.RowCount;

    /// <summary>The size of the initial width sample: the first <see cref="GridLayout.WidthSampleRows"/> rows at creation.</summary>
    public int SampledRows { get; }

    /// <summary>
    /// The spreadsheet name of a column: <c>A</c> to <c>Z</c>, then <c>AA</c>, <c>AB</c>, … (bijective base 26). Column 0 is <c>A</c>.
    /// </summary>
    /// <param name="index">The column, zero-based.</param>
    public static string ColumnName(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        var name = new StringBuilder();
        for (int number = index + 1; number > 0; number = (number - 1) / Alphabet)
        {
            name.Insert(0, (char)('A' + (number - 1) % Alphabet));
        }

        return name.ToString();
    }

    /// <summary>The value of a cell as one line: its escapes applied (see the class remarks).</summary>
    /// <param name="value">A value of the document.</param>
    public static string Display(string value)
    {
        if (value.AsSpan().IndexOfAnyInRange('\0', '\u001F') < 0 && value.IndexOf('\u007F') < 0)
        {
            return value;
        }

        var shown = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            if (ch == '\r')
            {
                // CRLF is one line break.
                shown.Append(LineBreak);
                if (i + 1 < value.Length && value[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (ch == '\n')
            {
                shown.Append(LineBreak);
            }
            else if (ch == '\t')
            {
                shown.Append(TabMark);
            }
            else if (ch < ' ')
            {
                shown.Append((char)(ControlPictures + ch));
            }
            else if (ch == '\u007F')
            {
                shown.Append(DeleteMark);
            }
            else
            {
                shown.Append(ch);
            }
        }

        return shown.ToString();
    }

    /// <summary>
    /// The single-line header used in the value viewer. Formula views identify every column by its current letter.
    /// </summary>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public string Header(int viewColumn)
    {
        if (_map.HasFormulas)
        {
            ColumnId id = _map[viewColumn];
            string mark = !id.IsFormula ? string.Empty : HasStaleFormulaValues(id.Index) ? "ƒ!" : "ƒ";
            return JoinHeader(ColumnName(viewColumn), Display(ColumnRawName(viewColumn) ?? string.Empty), mark);
        }

        return ColumnRawName(viewColumn) is { } name ? Display(name) : ColumnName(viewColumn);
    }

    /// <summary>The letter and optional name share the left edge. The formula mark sits at the right edge.</summary>
    public (string Letter, string Name, string Type, string Mark)? HeaderParts(int column)
    {
        ColumnId id = _map[column];
        string mark = !id.IsFormula ? string.Empty : HasStaleFormulaValues(id.Index) ? " ƒ!" : " ƒ";
        return (ColumnName(column), Display(ColumnRawName(column) ?? string.Empty), _types[column].ToString(), mark);
    }

    private static string JoinHeader(string letter, string name, string mark) =>
        letter + (name.Length == 0 ? "" : " " + name) + (mark.Length == 0 ? "" : " " + mark);

    /// <summary>Whether the file supplies any nonblank header names.</summary>
    public bool ShowHeaderNames { get; }

    /// <summary>Reports whether the header should show stale or missing stored results.</summary>
    private bool HasStaleFormulaValues(int id) =>
        _engine is { } engine && (engine.ColumnKind(id).Kind == FormulaColumnKind.Stored
            ? engine.StoredState(id) is StoredFormulaState.Stale or StoredFormulaState.NoValues
            : engine.IsStaleDependent(id));

    /// <summary>
    /// The value of a cell as one line, or the dim <c>·</c> for a cell the row does not have. A truncated value (over the reading limit) shows
    /// its first characters cut to <see cref="TruncatedWidth"/> columns and ending with <c>✂</c>. A formula cell shows its result or <c>…</c>
    /// while the result is pending.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public string CellText(int row, int viewColumn)
    {
        ColumnId id = _map[viewColumn];
        if (id.IsFormula)
        {
            if (!_formulaNames.ContainsKey(id.Index)) return string.Empty;
            _beforeFormulaDraw?.Invoke();
            return _engine?.TryGetValue(id.Index, row, out FormulaValue value) == true ? Display(value.ToText()) : Pending;
        }

        int column = id.Index;
        IReadOnlyList<string> fields = _rows.Fields(row);
        if (column >= fields.Count)
        {
            return Missing;
        }

        if (_rows.Cell(row, column).HasFlag(CellState.Truncated))
        {
            // The first characters are enough for the width of a cell; the rest of a 32,767-character value is not built.
            string head = fields[column].Length > TruncatedSample ? fields[column][..TruncatedSample] : fields[column];
            return TextWidth.Truncate(Display(head), TruncatedWidth) + TruncatedMark;
        }

        return Display(fields[column]);
    }

    /// <summary>The raw name of a formula or file header, or null for an unnamed file column.</summary>
    public string? ColumnRawName(int viewColumn)
    {
        ColumnId id = _map[viewColumn];
        if (id.IsFormula)
        {
            return _formulaNames.GetValueOrDefault(id.Index);
        }

        IReadOnlyList<string> header = _rows.HeaderFields;
        return id.Index < header.Count ? header[id.Index] : null;
    }

    /// <summary>The raw text of a file cell or computed value, with empty text for a missing cell.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public string FullText(int row, int viewColumn)
    {
        ColumnId id = _map[viewColumn];
        if (id.IsFormula)
        {
            return FormulaText(id.Index, row) ?? ComputingFormulas;
        }

        IReadOnlyList<string> fields = _rows.Fields(row);
        return FieldText(fields, id.Index);
    }

    /// <summary>Creates a raw cell reader that resolves each copied file row only once.</summary>
    public Func<int, int, string> CopyReader()
    {
        int previousRow = -1;
        IReadOnlyList<string> fields = [];
        return (row, column) =>
        {
            ColumnId id = _map[column];
            if (id.IsFormula)
            {
                return FormulaText(id.Index, row) ?? string.Empty;
            }

            if (row != previousRow)
            {
                fields = _rows.Fields(row);
                previousRow = row;
            }

            return FieldText(fields, id.Index);
        };
    }

    /// <summary>Returns a formula's raw value, or null while it is unavailable.</summary>
    private string? FormulaText(int id, int row) =>
        _engine?.TryGetPublishedValue(id, row, out FormulaValue value) == true ? value.ToText() : null;

    /// <summary>Returns the raw text of a field, or empty text if it is missing.</summary>
    private static string FieldText(IReadOnlyList<string> fields, int column) =>
        column < fields.Count ? fields[column] : string.Empty;

    /// <summary>
    /// How a cell is drawn: dim when the row does not have it; edited when an edit set it or its row was inserted; marked when its value is
    /// truncated (read-only); otherwise normal.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public GridCellStyle Style(int row, int viewColumn)
    {
        ColumnId id = _map[viewColumn];
        if (id.IsFormula)
        {
            if (!_formulaNames.ContainsKey(id.Index)) return GridCellStyle.Normal;
            _beforeFormulaDraw?.Invoke();
            if (HasStaleFormulaValues(id.Index) ||
                _engine?.StoredState(id.Index) == StoredFormulaState.Computing)
            {
                return GridCellStyle.Dim;
            }

            if (_engine?.TryGetValue(id.Index, row, out FormulaValue value) != true)
            {
                return GridCellStyle.Dim;
            }

            return value.Kind == FormulaValueKind.Error ? GridCellStyle.Marked : GridCellStyle.Computed;
        }

        int column = id.Index;
        CellState state = _rows.Cell(row, column);
        if (state.HasFlag(CellState.Missing))
        {
            return GridCellStyle.Dim;
        }

        if (state.HasFlag(CellState.Edited))
        {
            return GridCellStyle.Edited;
        }

        return state.HasFlag(CellState.Truncated) ? GridCellStyle.Marked : GridCellStyle.Normal;
    }

    /// <summary>Whether the gutter has marks: always, for a malformed row (<c>⚠</c>) and an inserted row (<c>+</c>).</summary>
    public bool HasGutterMarks => true;

    /// <summary>The mark of a row in the gutter: <c>⚠</c> for a malformed row, <c>+</c> for an inserted one, null otherwise.</summary>
    /// <param name="row">The row, zero-based.</param>
    public string? GutterMark(int row)
    {
        if (_rows.IsMalformed(row))
        {
            return MalformedMark;
        }

        return _rows.IsInserted(row) ? InsertedMark : null;
    }

    /// <summary>Whether the inferred or overridden type is numeric.</summary>
    public bool IsRightAligned(int viewColumn) => viewColumn >= 0 && viewColumn < ColumnCount &&
        _types[viewColumn] is CsvColumnType.Integer or CsvColumnType.Decimal or CsvColumnType.Number;

    /// <summary>The effective type of a view column.</summary>
    internal CsvColumnType ColumnType(int viewColumn) => _types[viewColumn];

    /// <summary>The effective date format, if the column has a date type.</summary>
    internal string? DateFormat(int viewColumn) => _dateFormats[viewColumn];

    /// <summary>Whether a nonblank, available value fails its column's effective type.</summary>
    internal bool TypeMismatch(int row, int column) =>
        TryValidatedSample(row, column, out _, out bool mismatch) && mismatch;

    /// <summary>The type colour of an available value, chosen for the cell's background.</summary>
    public Color? CellForeground(int row, int column, Color background)
    {
        if (!TryValidatedSample(row, column, out string value, out bool mismatch)) return null;
        if (mismatch) return ColorContrast.Pick(new Color(0xFF, 0xA0, 0xA0), new Color(0x80, 0x00, 0x00), background);

        (Color bright, Color dark) = _types[column] switch
        {
            CsvColumnType.Integer => (new Color(0x88, 0xC0, 0xD0), new Color(0x00, 0x40, 0x4C)),
            CsvColumnType.Decimal => (new Color(0x68, 0xDE, 0xC0), new Color(0x00, 0x45, 0x38)),
            CsvColumnType.Number => (new Color(0x9D, 0xB9, 0xFF), new Color(0x00, 0x2E, 0x88)),
            CsvColumnType.Boolean when value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) =>
                (new Color(0xA4, 0xC2, 0x9C), new Color(0x1C, 0x3D, 0x25)),
            CsvColumnType.Boolean => (new Color(0xD8, 0xB1, 0x8B), new Color(0x55, 0x33, 0x1C)),
            CsvColumnType.Date => (new Color(0xCF, 0xC1, 0x96), new Color(0x45, 0x39, 0x1F)),
            CsvColumnType.DateTime => (new Color(0xBF, 0xB0, 0xCF), new Color(0x46, 0x30, 0x54)),
            _ => (new Color(0xE0, 0xE0, 0xE0), new Color(0x30, 0x30, 0x30)),
        };
        return ColorContrast.Pick(bright, dark, background);
    }

    private bool TryValidatedSample(int row, int column, out string value, out bool mismatch)
    {
        mismatch = false;
        value = string.Empty;
        ColumnId id = _map[column];
        var type = new FormulaColumnType(_types[column], _dateFormats[column]);
        if (id.IsFormula)
        {
            if (!TryResult(row, id.Index, out var result)) return false;
            value = result.ToText();
            mismatch = !type.Matches(result);
            return true;
        }

        var fields = _rows.Fields(row);
        if (id.Index >= fields.Count || string.IsNullOrWhiteSpace(fields[id.Index]) ||
            _rows.Cell(row, id.Index).HasFlag(CellState.Truncated)) return false;
        value = fields[id.Index];
        mismatch = type.Type != CsvColumnType.Text && type.Parse(value).Kind == FormulaValueKind.Text;
        return true;
    }

    private bool TryResult(int row, int id, out FormulaValue result)
    {
        result = default;
        return _formulaNames.ContainsKey(id) && !HasStaleFormulaValues(id) &&
            _engine?.StoredState(id) != StoredFormulaState.Computing &&
            _engine?.TryGetPublishedValue(id, row, out result) == true &&
            result.Kind != FormulaValueKind.Error && !result.IsEmpty;
    }

    // Capture the interpretation used by this view. Inferred formula types depend on the
    // results of the current job and must never be copied from a previous calculation.
    internal ColumnMap CalculationMap()
    {
        var types = new Dictionary<ColumnId, FormulaColumnType>();
        for (int i = 0; i < ColumnCount; i++)
        {
            var id = _map[i];
            if (!id.IsFormula || _overrides.GetValueOrDefault(id) != CsvColumnType.Auto)
                types[id] = new(_types[i], _dateFormats[i]);
        }
        return _map.WithTypes(types);
    }

    /// <summary>Re-infers formula columns after published results change.</summary>
    internal bool RefreshFormulaTypes()
    {
        bool changed = false;
        for (int column = 0; column < ColumnCount; column++)
        {
            if (!_map[column].IsFormula) continue;
            (CsvColumnType inferred, string? format) = InferColumn(column);
            if (_types[column] == inferred && _dateFormats[column] == format) continue;
            _types[column] = inferred;
            _dateFormats[column] = format;
            changed = true;
        }
        return changed;
    }

    private (CsvColumnType Type, string? Format) InferColumn(int column, IReadOnlyList<string>[]? sampledFields = null)
    {
        ColumnId id = _map[column];
        if (_overrides.TryGetValue(id, out CsvColumnType requested) && requested != CsvColumnType.Auto)
        {
            string? format = requested switch
            {
                CsvColumnType.Date => _requestedDateFormats.GetValueOrDefault(id) ?? "yyyy-MM-dd",
                CsvColumnType.DateTime => _requestedDateFormats.GetValueOrDefault(id) ?? "yyyy-MM-dd HH:mm:ss",
                _ => null,
            };
            return (requested, format);
        }

        int count = Math.Min(100, SampledRows);
        if (id.IsFormula)
        {
            if (_engine?.PublishedSampleType(id.Index) is { } typeFromPage) return (typeFromPage, null);
            var results = new List<FormulaValue>();
            for (int row = 0; row < count; row++)
                if (TryResult(row, id.Index, out var result)) results.Add(result);
            var inferred = FormulaColumnType.InferResults(results);
            return (inferred.Type, inferred.Format);
        }

        var values = new List<string>();
        for (int row = 0; row < count; row++)
        {
            var fields = sampledFields![row];
            if (id.Index < fields.Count && !string.IsNullOrWhiteSpace(fields[id.Index]) &&
                !_rows.Cell(row, id.Index).HasFlag(CellState.Truncated)) values.Add(fields[id.Index]);
        }
        var type = FormulaColumnType.Infer(values);
        return (type.Type, type.Format);
    }
}
