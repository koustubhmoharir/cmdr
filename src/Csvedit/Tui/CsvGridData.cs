using System.Globalization;
using System.Text;
using Csvedit.Core.Document;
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
    // The mark of a cell the row does not have.
    private const string Missing = "·";

    // The shown forms of a line break, a tab and DEL; the other C0 controls are the Control Pictures, at U+2400 plus the code.
    private const char LineBreak = '↵';
    private const char TabMark = '→';
    private const char DeleteMark = '␡';
    private const char ControlPictures = '␀';

    // The letters of the spreadsheet columns that stand in for the names of a file without a header.
    private const int Alphabet = 26;

    private readonly IDocumentRows _rows;
    private readonly bool[] _rightAligned;

    /// <summary>
    /// Creates the data over the rows, with a fixed number of columns, and decides the numeric columns from the rows that exist now.
    /// </summary>
    /// <param name="rows">The rows of the document, for reading.</param>
    /// <param name="columnCount">The number of columns: the most fields any row has, and the header's count, and at least 1.</param>
    /// <exception cref="ArgumentNullException"><paramref name="rows"/> is <c>null</c>.</exception>
    public CsvGridData(IDocumentRows rows, int columnCount)
    {
        ArgumentNullException.ThrowIfNull(rows);
        _rows = rows;
        ColumnCount = Math.Max(1, columnCount);
        SampledRows = Math.Min(GridLayout.WidthSampleRows, rows.RowCount);
        _rightAligned = Numeric(rows, ColumnCount, SampledRows);
    }

    /// <summary>The number of columns, fixed at creation.</summary>
    public int ColumnCount { get; }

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
    /// <param name="column">The column, zero-based.</param>
    public string Header(int column)
    {
        IReadOnlyList<string> header = _rows.HeaderFields;
        return column < header.Count ? Display(header[column]) : ColumnName(column);
    }

    /// <summary>The value of a cell as one line, or the dim <c>·</c> for a cell the row does not have.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public string CellText(int row, int column)
    {
        IReadOnlyList<string> fields = _rows.Fields(row);
        return column < fields.Count ? Display(fields[column]) : Missing;
    }

    /// <summary>The raw value of a cell, as the file holds it (with its edits): empty for a cell the row does not have.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public string FullText(int row, int column)
    {
        IReadOnlyList<string> fields = _rows.Fields(row);
        return column < fields.Count ? fields[column] : string.Empty;
    }

    /// <summary>Whether a cell is dim: the row does not have it.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public bool IsDim(int row, int column) => column >= _rows.Fields(row).Count;

    /// <summary>
    /// Whether a column is right-aligned: among the sampled rows, at least one value is not empty and every non-empty value is a number
    /// (<see cref="decimal.TryParse(string, NumberStyles, IFormatProvider, out decimal)"/>, with floating-point syntax, invariant culture).
    /// </summary>
    /// <param name="column">The column, zero-based.</param>
    public bool IsRightAligned(int column) => column >= 0 && column < _rightAligned.Length && _rightAligned[column];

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
