namespace Shared.Tui.Grid;

/// <summary>A cell of a grid: its row and its column, both zero-based.</summary>
/// <param name="Row">The row, zero-based.</param>
/// <param name="Column">The column, zero-based.</param>
public readonly record struct GridCell(int Row, int Column);

/// <summary>
/// The search of the cells of a grid: which values match, and the next (or previous) matching cell from a cursor. Pure: a text is matched by a
/// predicate, so the search needs neither a pattern type nor a view.
/// </summary>
/// <remarks>
/// The cells are visited row by row, and in each row the searched columns in column order. The next match is the first one after the cursor
/// cell, the previous one the last one before it. Past the end (or the start) the search wraps to the first (or last) match of the whole grid,
/// and reports that it did. A dim cell never matches (for dbx, a NULL value). A cell is matched by its full text (<see cref="IGridData.FullText"/>),
/// not by the text the grid shows, which may be cut.
/// </remarks>
public static class GridSearch
{
    /// <summary>Whether a cell matches: a dim cell never does, and any other cell does when its full text matches.</summary>
    /// <param name="data">The data of the grid.</param>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    /// <param name="matches">Whether a text matches.</param>
    public static bool IsMatch(IGridData data, int row, int column, Func<string, bool> matches)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(matches);
        if (data.Style(row, column) == GridCellStyle.Dim)
        {
            return false;
        }

        return matches(data.FullText(row, column));
    }

    /// <summary>
    /// The next (or previous) matching cell from the cursor, in the searched columns. Null when no cell matches. <paramref name="wrapped"/> is
    /// true when the match lies beyond the end (or the start), so the search went round to find it.
    /// </summary>
    /// <param name="data">The data of the grid; each row has one value per column.</param>
    /// <param name="columns">The columns searched, in column order.</param>
    /// <param name="matches">Whether a text matches.</param>
    /// <param name="cursor">The cursor cell. The search starts after it, or before it going backward; the cursor cell itself is found only by a wrap.</param>
    /// <param name="next">True for the next match, false for the previous one.</param>
    /// <param name="wrapped">True when the match was found after wrapping.</param>
    /// <param name="cancellation">Cancels the walk, which is checked once per row. A cancelled search throws <see cref="OperationCanceledException"/>, so a
    /// source that reads from disk can run the walk off the UI thread.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> is cancelled during the walk.</exception>
    public static GridCell? Find(
        IGridData data,
        IReadOnlyList<int> columns,
        Func<string, bool> matches,
        GridCell cursor,
        bool next,
        out bool wrapped,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(matches);

        GridCell? found = next
            ? Following(data, columns, matches, cursor, cancellation)
            : Preceding(data, columns, matches, cursor, cancellation);
        if (found is not null)
        {
            wrapped = false;
            return found;
        }

        // Nothing lies on this side of the cursor: the whole grid is searched from the other end, which the sentinel cursors below stand for.
        found = next
            ? Following(data, columns, matches, new GridCell(-1, 0), cancellation)
            : Preceding(data, columns, matches, new GridCell(data.RowCount, int.MaxValue), cancellation);
        wrapped = found is not null;
        return found;
    }

    // The first match after the cursor, in row-major order over the columns.
    private static GridCell? Following(
        IGridData data,
        IReadOnlyList<int> columns,
        Func<string, bool> matches,
        GridCell cursor,
        CancellationToken cancellation)
    {
        for (int row = Math.Max(0, cursor.Row); row < data.RowCount; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (int column in columns)
            {
                if (row == cursor.Row && column <= cursor.Column)
                {
                    continue;
                }

                if (IsMatch(data, row, column, matches))
                {
                    return new GridCell(row, column);
                }
            }
        }

        return null;
    }

    // The last match before the cursor, in row-major order over the columns.
    private static GridCell? Preceding(
        IGridData data,
        IReadOnlyList<int> columns,
        Func<string, bool> matches,
        GridCell cursor,
        CancellationToken cancellation)
    {
        for (int row = Math.Min(cursor.Row, data.RowCount - 1); row >= 0; row--)
        {
            cancellation.ThrowIfCancellationRequested();
            for (int i = columns.Count - 1; i >= 0; i--)
            {
                int column = columns[i];
                if (row == cursor.Row && column >= cursor.Column)
                {
                    continue;
                }

                if (IsMatch(data, row, column, matches))
                {
                    return new GridCell(row, column);
                }
            }
        }

        return null;
    }
}
