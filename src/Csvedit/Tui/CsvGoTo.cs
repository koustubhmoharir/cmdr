using System.Globalization;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

/// <summary>The cell the go-to dialog chose: a row and an optional view column, both zero-based.</summary>
/// <param name="Row">The row, zero-based.</param>
/// <param name="ViewColumn">The view column, or null to keep the cursor's column.</param>
internal readonly record struct GoToTarget(int Row, int? ViewColumn);

/// <summary>
/// The text of the go-to dialog (Ctrl+G) read as a cell: <c>1204</c> for a row, <c>1204:3</c> for a row and a view column by its 1-based number, or
/// <c>1204:name</c> for a column by its header's name (case-insensitive). A file without a header names its columns by their spreadsheet letters,
/// so <c>C</c> is its third column. Pure: the data and whether the index is complete are passed in.
/// </summary>
/// <remarks>
/// A row below 1 is the first row, as mdedit's go-to clamps. A row past the last row is the last row once the file is read; before that it is
/// <c>Row 1,204 is not read yet.</c>, since the rows are not there to go to. A column that does not exist is an error.
/// </remarks>
internal static class CsvGoTo
{
    /// <summary>The message for text that is not a row (and an optional column).</summary>
    public const string Hint = "Type a row, such as 1204 or 1204:3";

    /// <summary>
    /// The cell the text names, or the message that says why it names none.
    /// </summary>
    /// <param name="text">The text of the field.</param>
    /// <param name="data">The view's cells: the row count read so far and the column names in view order.</param>
    /// <param name="complete">Whether the index has read the whole file.</param>
    public static (GoToTarget? Target, string? Error) Parse(string text, IGridData data, bool complete)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(data);

        string trimmed = text.Trim();
        int colon = trimmed.IndexOf(':', StringComparison.Ordinal);
        string rowText = (colon < 0 ? trimmed : trimmed[..colon]).Trim();
        string? columnText = colon < 0 ? null : trimmed[(colon + 1)..].Trim();
        if (!IsDigits(rowText) || (columnText is not null && columnText.Length == 0))
        {
            return (null, Hint);
        }

        // A number too large for a long is past the end of any file, so it is the last row.
        long number = long.TryParse(rowText, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) ? parsed : long.MaxValue;
        long row = Math.Max(1, number);
        if (!complete && row > data.RowCount)
        {
            return (null, $"Row {row:N0} is not read yet.");
        }

        int lastRow = Math.Max(0, data.RowCount - 1);
        int target = (int)Math.Clamp(row - 1, 0, lastRow);

        if (columnText is null)
        {
            return (new GoToTarget(target, null), null);
        }

        if (IsDigits(columnText))
        {
            long columnNumber = long.TryParse(columnText, NumberStyles.None, CultureInfo.InvariantCulture, out long parsedColumn) ? parsedColumn : long.MaxValue;
            if (columnNumber < 1 || columnNumber > data.ColumnCount)
            {
                return (null, $"There is no column {columnText}.");
            }

            return (new GoToTarget(target, (int)columnNumber - 1), null);
        }

        // F4b-2: Match raw file header and formula names in view order.
        for (int column = 0; column < data.ColumnCount; column++)
        {
            if (string.Equals(data.Header(column), columnText, StringComparison.OrdinalIgnoreCase))
            {
                return (new GoToTarget(target, column), null);
            }
        }

        return (null, $"There is no column \"{columnText}\".");
    }

    // Digits only, and at least one.
    private static bool IsDigits(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);
}
