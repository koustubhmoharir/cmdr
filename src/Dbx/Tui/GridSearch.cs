using Dbx.Core.Execution;

namespace Dbx.Tui;

/// <summary>A cell of a result set: its row and its column, both zero-based.</summary>
/// <param name="Row">The row, zero-based.</param>
/// <param name="Column">The column, zero-based.</param>
internal readonly record struct GridCell(int Row, int Column);

/// <summary>
/// The search of the cells of a result set: which values match, and the next (or previous) matching cell from a cursor. Pure: a text is
/// matched by a predicate, so the search needs neither a pattern type nor a view.
/// </summary>
/// <remarks>
/// The cells are visited row by row, and in each row the searched columns in column order. The next match is the first one after the cursor
/// cell, the previous one the last one before it. Past the end (or the start) the search wraps to the first (or last) match of the whole set,
/// and reports that it did. A NULL value never matches. A value is matched by its full text (<see cref="ValueText.Full"/>), not by the text
/// the grid shows, which may be cut.
/// </remarks>
internal static class GridSearch
{
    /// <summary>Whether a value matches: a NULL value never does, and any other value does when its full text matches.</summary>
    /// <param name="value">The value of a cell.</param>
    /// <param name="matches">Whether a text matches.</param>
    public static bool IsMatch(object? value, Func<string, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        if (value is null or DBNull)
        {
            return false;
        }

        string? text = ValueText.Full(value);
        return text is not null && matches(text);
    }

    /// <summary>
    /// The next (or previous) matching cell from the cursor, in the searched columns. Null when no cell matches. <paramref name="wrapped"/> is
    /// true when the match lies beyond the end (or the start), so the search went round to find it.
    /// </summary>
    /// <param name="rows">The rows of the result set; each has one value per column.</param>
    /// <param name="columns">The columns searched, in column order.</param>
    /// <param name="matches">Whether a text matches.</param>
    /// <param name="cursor">The cursor cell. The search starts after it, or before it going backward; the cursor cell itself is found only by a wrap.</param>
    /// <param name="next">True for the next match, false for the previous one.</param>
    /// <param name="wrapped">True when the match was found after wrapping.</param>
    public static GridCell? Find(
        IReadOnlyList<object?[]> rows,
        IReadOnlyList<int> columns,
        Func<string, bool> matches,
        GridCell cursor,
        bool next,
        out bool wrapped)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(matches);

        GridCell? found = next ? Following(rows, columns, matches, cursor) : Preceding(rows, columns, matches, cursor);
        if (found is not null)
        {
            wrapped = false;
            return found;
        }

        // Nothing lies on this side of the cursor: the whole set is searched from the other end, which the sentinel cursors below stand for.
        found = next
            ? Following(rows, columns, matches, new GridCell(-1, 0))
            : Preceding(rows, columns, matches, new GridCell(rows.Count, int.MaxValue));
        wrapped = found is not null;
        return found;
    }

    // The first match after the cursor, in row-major order over the columns.
    private static GridCell? Following(IReadOnlyList<object?[]> rows, IReadOnlyList<int> columns, Func<string, bool> matches, GridCell cursor)
    {
        for (int row = Math.Max(0, cursor.Row); row < rows.Count; row++)
        {
            foreach (int column in columns)
            {
                if (row == cursor.Row && column <= cursor.Column)
                {
                    continue;
                }

                if (IsMatch(rows[row][column], matches))
                {
                    return new GridCell(row, column);
                }
            }
        }

        return null;
    }

    // The last match before the cursor, in row-major order over the columns.
    private static GridCell? Preceding(IReadOnlyList<object?[]> rows, IReadOnlyList<int> columns, Func<string, bool> matches, GridCell cursor)
    {
        for (int row = Math.Min(cursor.Row, rows.Count - 1); row >= 0; row--)
        {
            for (int i = columns.Count - 1; i >= 0; i--)
            {
                int column = columns[i];
                if (row == cursor.Row && column >= cursor.Column)
                {
                    continue;
                }

                if (IsMatch(rows[row][column], matches))
                {
                    return new GridCell(row, column);
                }
            }
        }

        return null;
    }
}
