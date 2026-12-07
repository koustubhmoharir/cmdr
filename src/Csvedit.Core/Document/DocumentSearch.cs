using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>The match found by <see cref="DocumentSearch.FindAsync"/>: its document row and column, and whether the search wrapped to find it.</summary>
/// <param name="Row">The document row, zero-based.</param>
/// <param name="Column">The column, zero-based.</param>
/// <param name="Wrapped">True when the match lies beyond the end (or the start), so the search went round to find it.</param>
public sealed record SearchHit(int Row, int Column, bool Wrapped);

/// <summary>
/// The search of a document's cells over a <see cref="DocumentSnapshot"/>, on a background task. The rules are those of
/// <c>Shared.Tui.Grid.GridSearch</c>: the cells are visited row by row, and in each row the searched columns in the order given; the next
/// match is the first one after the cursor cell, the previous one the last one before it; past the end (or the start) the search wraps to
/// the first (or last) match of the whole document and reports it. A missing cell (a column past the row's field count) never matches;
/// an existing cell matches when the pattern matches its value (<see cref="SearchPattern.Count"/>).
/// </summary>
public static class DocumentSearch
{
    /// <summary>
    /// The next (or previous) matching cell from the cursor, in the searched columns, on a background task. The result is null when no cell
    /// matches.
    /// </summary>
    /// <param name="snapshot">The document's rows, as of the version the search runs on.</param>
    /// <param name="pattern">The matcher of the search box.</param>
    /// <param name="columns">The columns searched, in the order they are visited (column order).</param>
    /// <param name="cursorRow">The row of the cursor cell.</param>
    /// <param name="cursorColumn">The column of the cursor cell.</param>
    /// <param name="next">True for the next match, false for the previous one.</param>
    /// <param name="cancellation">Cancels the walk, which is checked once per row.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A column is negative.</exception>
    /// <remarks>
    /// The task throws <see cref="CsvSearchTimeoutException"/> when the pattern times out, and is cancelled when the token is cancelled.
    /// </remarks>
    public static Task<SearchHit?> FindAsync(
        DocumentSnapshot snapshot,
        SearchPattern pattern,
        IReadOnlyList<int> columns,
        int cursorRow,
        int cursorColumn,
        bool next,
        CancellationToken cancellation)
    {
        CheckArguments(snapshot, pattern, columns);
        return Task.Run(() => Find(snapshot, pattern, columns, cursorRow, cursorColumn, next, cancellation), cancellation);
    }

    /// <summary>
    /// The number of rows with at least one matching cell in the searched columns, counted to the end, on a background task. A row
    /// with several matching cells counts once.
    /// </summary>
    /// <param name="snapshot">The document's rows, as of the version the count runs on.</param>
    /// <param name="pattern">The matcher of the search box.</param>
    /// <param name="columns">The columns searched.</param>
    /// <param name="cancellation">Cancels the count, which is checked once per row.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A column is negative.</exception>
    /// <remarks>
    /// The task throws <see cref="CsvSearchTimeoutException"/> when the pattern times out, and is cancelled when the token is cancelled.
    /// </remarks>
    public static Task<long> CountRowsAsync(DocumentSnapshot snapshot, SearchPattern pattern, IReadOnlyList<int> columns, CancellationToken cancellation)
    {
        CheckArguments(snapshot, pattern, columns);
        return Task.Run(() => CountRows(snapshot, pattern, columns, cancellation), cancellation);
    }

    /// <summary>The search of <see cref="FindAsync"/> on the calling thread.</summary>
    internal static SearchHit? Find(
        DocumentSnapshot snapshot,
        SearchPattern pattern,
        IReadOnlyList<int> columns,
        int cursorRow,
        int cursorColumn,
        bool next,
        CancellationToken cancellation)
    {
        using SnapshotReader reader = snapshot.OpenReader();
        SearchHit? found = next
            ? Following(snapshot, reader, pattern, columns, cursorRow, cursorColumn, cancellation)
            : Preceding(snapshot, reader, pattern, columns, cursorRow, cursorColumn, cancellation);
        if (found is not null)
        {
            return found;
        }

        // Nothing lies on this side of the cursor: the whole document is searched from the other end, which the sentinel cursors stand for.
        found = next
            ? Following(snapshot, reader, pattern, columns, -1, 0, cancellation)
            : Preceding(snapshot, reader, pattern, columns, snapshot.RowCount, int.MaxValue, cancellation);
        return found is null ? null : found with { Wrapped = true };
    }

    /// <summary>The number of rows with a matching cell, on the calling thread.</summary>
    internal static long CountRows(DocumentSnapshot snapshot, SearchPattern pattern, IReadOnlyList<int> columns, CancellationToken cancellation)
    {
        using SnapshotReader reader = snapshot.OpenReader();
        long rows = 0;
        for (int row = 0; row < snapshot.RowCount; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            IReadOnlyList<string> fields = snapshot.Fields(row, reader);
            foreach (int column in columns)
            {
                if (CellMatches(fields, column, pattern))
                {
                    rows++;
                    break;
                }
            }
        }

        return rows;
    }

    // The first match after the cursor, in row-major order over the columns.
    private static SearchHit? Following(
        DocumentSnapshot snapshot,
        SnapshotReader reader,
        SearchPattern pattern,
        IReadOnlyList<int> columns,
        int cursorRow,
        int cursorColumn,
        CancellationToken cancellation)
    {
        for (int row = Math.Max(0, cursorRow); row < snapshot.RowCount; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            IReadOnlyList<string> fields = snapshot.Fields(row, reader);
            foreach (int column in columns)
            {
                if (row == cursorRow && column <= cursorColumn)
                {
                    continue;
                }

                if (CellMatches(fields, column, pattern))
                {
                    return new SearchHit(row, column, Wrapped: false);
                }
            }
        }

        return null;
    }

    // The last match before the cursor, in row-major order over the columns.
    private static SearchHit? Preceding(
        DocumentSnapshot snapshot,
        SnapshotReader reader,
        SearchPattern pattern,
        IReadOnlyList<int> columns,
        int cursorRow,
        int cursorColumn,
        CancellationToken cancellation)
    {
        for (int row = Math.Min(cursorRow, snapshot.RowCount - 1); row >= 0; row--)
        {
            cancellation.ThrowIfCancellationRequested();
            IReadOnlyList<string> fields = snapshot.Fields(row, reader);
            for (int i = columns.Count - 1; i >= 0; i--)
            {
                int column = columns[i];
                if (row == cursorRow && column >= cursorColumn)
                {
                    continue;
                }

                if (CellMatches(fields, column, pattern))
                {
                    return new SearchHit(row, column, Wrapped: false);
                }
            }
        }

        return null;
    }

    // A missing cell (the column is past the row's field count) never matches. A timed-out pattern throws: it finds nothing from then on,
    // so a partial walk must not pass for a result.
    private static bool CellMatches(IReadOnlyList<string> fields, int column, SearchPattern pattern)
    {
        ThrowIfTimedOut(pattern);
        if (column >= fields.Count)
        {
            return false;
        }

        bool matches = pattern.Count(fields[column]) > 0;
        ThrowIfTimedOut(pattern);
        return matches;
    }

    private static void ThrowIfTimedOut(SearchPattern pattern)
    {
        if (pattern.TimedOut)
        {
            throw new CsvSearchTimeoutException();
        }
    }

    private static void CheckArguments(DocumentSnapshot snapshot, SearchPattern pattern, IReadOnlyList<int> columns)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(columns);
        foreach (int column in columns)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(column);
        }
    }
}
