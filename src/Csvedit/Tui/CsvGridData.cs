using System.Globalization;
using System.Text;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

/// <summary>
/// The cells of a CSV document as the grid shows them: the fields of its rows (live, through <see cref="IDocumentRows"/>), with the header's
/// names or the spreadsheet letters of the columns, and each value on one line. A value's line breaks show as <c>↵</c>, a tab as <c>→</c>, the
/// other control characters as their Control Pictures, and a cell the row does not have as a dim <c>·</c>.
/// </summary>
/// <remarks>
/// The column count is fixed when the data is created (the grid model makes new data when it grows). The numeric columns are decided once, from
/// the first <see cref="GridLayout.WidthSampleRows"/> rows that exist at creation, as the widths are.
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
    private readonly bool[] _rightAligned;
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
        Action? beforeFormulaDraw = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        _rows = rows;
        _map = map;
        _formulaNames = formulas?.Columns.ToDictionary(column => column.Id, column => column.Name) ?? [];
        _engine = engine;
        _beforeFormulaDraw = beforeFormulaDraw;
        SampledRows = Math.Min(GridLayout.WidthSampleRows, rows.RowCount);
        _rightAligned = Numeric(rows, map.FileColumnCount, SampledRows);
    }

    /// <summary>The number of columns, fixed at creation.</summary>
    public int ColumnCount => _map.Count;

    /// <summary>The number of rows, live: the rows the document has now.</summary>
    public int RowCount => _rows.RowCount;

    /// <summary>The number of rows whose values decided the numeric columns: the first <see cref="GridLayout.WidthSampleRows"/> rows at creation.</summary>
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
    /// The name of a column: the header's field when the file has a header with that field, else the spreadsheet name of the column. The
    /// header's name is shown as a value is (see <see cref="Display"/>).
    /// </summary>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public string Header(int viewColumn)
    {
        ColumnId column = _map[viewColumn];
        if (column.IsFormula)
        {
            return FormulaHeader(viewColumn, HasStaleFormulaValues(column.Index));
        }

        IReadOnlyList<string> header = _rows.HeaderFields;
        string name = column.Index < header.Count ? Display(header[column.Index]) : ColumnName(column.Index);
        return _map.HasFormulas ? $"{ColumnName(viewColumn)} {name}" : name;
    }

    /// <summary>Formats a formula header with the requested mark, including when sizing the column.</summary>
    internal string FormulaHeader(int viewColumn, bool stale) =>
        $"{ColumnName(viewColumn)} {(stale ? "ƒ!" : "ƒ")} {Display(_formulaNames[_map[viewColumn].Index])}";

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
            return _formulaNames[id.Index];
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

    /// <summary>
    /// Whether a column is right-aligned: among the sampled rows, at least one value is not empty and every non-empty value is a number
    /// (<see cref="decimal.TryParse(string, NumberStyles, IFormatProvider, out decimal)"/>, with floating-point syntax, invariant culture).
    /// </summary>
    /// <param name="viewColumn">The view column, zero-based.</param>
    public bool IsRightAligned(int viewColumn)
    {
        if (viewColumn < 0 || viewColumn >= ColumnCount)
        {
            return false;
        }

        ColumnId column = _map[viewColumn];
        if (!column.IsFormula)
        {
            return _rightAligned[column.Index];
        }

        if (_engine is not { State: FormulaEngineState.Ready })
        {
            return false;
        }

        bool hasNumber = false;
        for (int row = 0; row < SampledRows; row++)
        {
            if (!_engine.TryGetPublishedValue(column.Index, row, out FormulaValue value) ||
                value.Kind is not (FormulaValueKind.Number or FormulaValueKind.Blank))
            {
                return false;
            }

            hasNumber |= value.Kind == FormulaValueKind.Number;
        }

        return hasNumber;
    }

    // The numeric columns of the first sampled rows: a column with a value, and no value that is not a number.
    private static bool[] Numeric(IDocumentRows rows, int columnCount, int sampled)
    {
        var hasValue = new bool[columnCount];
        var allNumbers = new bool[columnCount];
        Array.Fill(allNumbers, true);
        for (int row = 0; row < sampled; row++)
        {
            IReadOnlyList<string> fields = rows.Fields(row);
            for (int column = 0; column < Math.Min(fields.Count, columnCount); column++)
            {
                string value = fields[column];
                if (value.Length == 0)
                {
                    continue;
                }

                hasValue[column] = true;
                if (allNumbers[column] && !decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    allNumbers[column] = false;
                }
            }
        }

        var numeric = new bool[columnCount];
        for (int column = 0; column < columnCount; column++)
        {
            numeric[column] = hasValue[column] && allNumbers[column];
        }

        return numeric;
    }
}
