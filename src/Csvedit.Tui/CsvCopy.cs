using System.Text;
using Csvedit.Core.Csv;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

/// <summary>
/// The text of a copy of a range of cells: tab-separated (Ctrl+C, Excel's clipboard format) or CSV in the file's delimiter, quoting and newline
/// (Alt+C). Pure: the window supplies the cell text and sets the clipboard.
/// </summary>
/// <remarks>
/// A tab-separated value that holds a tab, a line break or a quote is quoted with <c>"</c>, and its quotes are doubled; rows are joined with a
/// line feed. A cell the row does not have is empty. A copy is built row by row and stops early when its text would be over the limit, so a
/// huge selection costs at most the limit to read.
/// </remarks>
internal static class CsvCopy
{
    /// <summary>
    /// The largest copy, in bytes: the text's characters counted twice (UTF-16). A copy over it is not made.
    /// </summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    // The characters that make a tab-separated value quoted.
    private static readonly char[] Special = ['\t', '\n', '\r', '"'];

    /// <summary>
    /// The range as tab-separated text, or null when it is over <paramref name="maxBytes"/>.
    /// </summary>
    /// <param name="range">The cells to copy, with columns in view order.</param>
    /// <param name="textOf">The text of a cell, taking a zero-based row and view column.</param>
    /// <param name="maxBytes">The limit, in bytes of UTF-16 text.</param>
    public static string? Tab(GridRange range, Func<int, int, string> textOf, long maxBytes = MaxBytes) =>
        Build(range, textOf, TabRecord, "\n", maxBytes);

    /// <summary>
    /// The range as CSV text in the file's delimiter and quoting, rows joined by the file's newline, or null when it is over
    /// <paramref name="maxBytes"/>.
    /// </summary>
    /// <param name="range">The cells to copy, with columns in view order.</param>
    /// <param name="textOf">The text of a cell, taking a zero-based row and view column.</param>
    /// <param name="delimiter">The file's delimiter.</param>
    /// <param name="quoteAll">Whether the file quotes every field.</param>
    /// <param name="newline">The file's newline.</param>
    /// <param name="maxBytes">The limit, in bytes of UTF-16 text.</param>
    public static string? Csv(
        GridRange range,
        Func<int, int, string> textOf,
        char delimiter,
        bool quoteAll,
        string newline,
        long maxBytes = MaxBytes) =>
        Build(range, textOf, fields => CsvFile.FormatRecord(fields, delimiter, quoteAll), newline, maxBytes);

    /// <summary>One row as tab-separated text: the fields joined with tabs, each quoted when it needs it.</summary>
    /// <param name="fields">The fields of the row.</param>
    public static string TabRecord(IReadOnlyList<string> fields)
    {
        var line = new StringBuilder();
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                line.Append('\t');
            }

            string field = fields[i];
            if (field.AsSpan().IndexOfAny(Special) >= 0)
            {
                line.Append('"').Append(field.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
            }
            else
            {
                line.Append(field);
            }
        }

        return line.ToString();
    }

    // The rows of the range, each formatted by the format function, joined by the newline. The text is checked after each row, and the
    // copy is abandoned (null) as soon as it is over the limit.
    private static string? Build(
        GridRange range,
        Func<int, int, string> textOf,
        Func<IReadOnlyList<string>, string> format,
        string newline,
        long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(textOf);
        var text = new StringBuilder();
        var cells = new string[range.ColumnCount];
        for (int row = range.FirstRow; row <= range.LastRow; row++)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = textOf(row, range.FirstColumn + i);
            }

            if (row > range.FirstRow)
            {
                text.Append(newline);
            }

            text.Append(format(cells));
            if (text.Length * 2L > maxBytes)
            {
                return null;
            }
        }

        return text.ToString();
    }
}
