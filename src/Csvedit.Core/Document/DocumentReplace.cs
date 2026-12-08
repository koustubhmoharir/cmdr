using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>
/// The rows and columns a replace covers. The rows are document rows (the header is never one of them): the rows
/// <see cref="FirstRow"/> to <see cref="FirstRow"/> + <see cref="RowCount"/> - 1, and in them the columns given.
/// </summary>
/// <param name="FirstRow">The first document row, zero-based.</param>
/// <param name="RowCount">The number of rows.</param>
/// <param name="Columns">The columns replaced, zero-based. Duplicates are ignored.</param>
public sealed record ReplaceScope(int FirstRow, int RowCount, IReadOnlyList<int> Columns);

/// <summary>
/// The result of <see cref="CsvDocument.ReplaceAsync"/>: the cells whose value changed and the rows they are in, the matching values that were
/// skipped (truncated values and malformed rows, which are never changed), and whether the replace ran as a generation (a large replace) rather
/// than as overlay edits. A replace that changes nothing makes no undo step.
/// </summary>
/// <param name="CellsReplaced">The number of cells whose value changed.</param>
/// <param name="RowsChanged">The number of rows with a changed cell.</param>
/// <param name="TruncatedSkipped">The matching truncated values, left unchanged.</param>
/// <param name="MalformedSkipped">The malformed rows with a matching value in scope, left unchanged.</param>
/// <param name="AsGeneration">True when the replace was done as a generation (its undo is the generation boundary).</param>
public sealed record ReplaceResult(long CellsReplaced, long RowsChanged, long TruncatedSkipped, long MalformedSkipped, bool AsGeneration);

/// <summary>
/// A document row as a replace reads it (<see cref="DocumentSnapshot.RowForReplace"/>): the fields with their edits applied, the columns whose
/// value is truncated and not edited, and whether the row is malformed and not edited.
/// </summary>
/// <param name="Fields">The fields, edits applied.</param>
/// <param name="Truncated">The ascending columns whose value is cut at the limit and not edited; they are never changed.</param>
/// <param name="Malformed">True when the row is a base record with a reading error and no edit; such a row is never changed.</param>
public sealed record ReplaceRow(IReadOnlyList<string> Fields, IReadOnlyList<int> Truncated, bool Malformed);

/// <summary>
/// The background walk of a replace over a <see cref="DocumentSnapshot"/>. It visits the rows of the scope in order and, for each cell
/// that exists in a scoped column, computes the replacement with <see cref="SearchPattern.Replace"/>. The rules are those of
/// <c>CsvFile.ReplaceAll</c> over the same rows, so the
/// small path (the overlay edits of the walk) and the large path (the stream form over the same rows) change the same cells: a truncated
/// value is skipped and counted when it matches, a malformed row is skipped and counted once when any scoped cell matches, and any other
/// existing cell whose replacement differs is changed. The walk stops with <see cref="Result.Large"/> as soon as the changes it has
/// collected would be more than the budget.
/// </summary>
internal static class DocumentReplace
{
    /// <summary>The fixed estimate per collected write, on top of two bytes per character of its value.</summary>
    private const long FixedWriteBytes = 48;

    /// <summary>The number of rows between two progress reports.</summary>
    private const int ProgressInterval = 1000;

    /// <summary>The outcome of the walk: the writes when it ran to the end, or Large when it stopped at the budget.</summary>
    /// <param name="Writes">The cells to change, in row order, or null when the walk stopped at the budget.</param>
    /// <param name="Large">True when the walk stopped because the writes would exceed the budget.</param>
    /// <param name="TruncatedSkipped">The matching truncated values seen (meaningful when the walk ran to the end).</param>
    /// <param name="MalformedSkipped">The malformed rows with a matching scoped value (meaningful when the walk ran to the end).</param>
    internal sealed record Result(IReadOnlyList<CellWrite>? Writes, bool Large, long TruncatedSkipped, long MalformedSkipped);

    /// <summary>
    /// Walks the scope on the calling thread and collects the writes. The walk checks <paramref name="cancellation"/> before every row and
    /// throws <see cref="CsvSearchTimeoutException"/> when the pattern times out, so a partial walk never passes for a result.
    /// </summary>
    /// <param name="snapshot">The rows as of the version the replace runs on.</param>
    /// <param name="pattern">The matcher; its replacement is <paramref name="replacement"/>.</param>
    /// <param name="replacement">The text each match is replaced with (a .NET substitution pattern for regex).</param>
    /// <param name="scope">The rows walked; the columns of the scope are <paramref name="columns"/>.</param>
    /// <param name="columns">The distinct columns replaced, ascending.</param>
    /// <param name="budgetBytes">The estimated size of the writes above which the walk stops with <see cref="Result.Large"/>.</param>
    /// <param name="progress">Called with the number of rows walked, every 1,000 rows; null for none.</param>
    /// <param name="cancellation">Cancels the walk.</param>
    internal static Result Walk(
        DocumentSnapshot snapshot,
        SearchPattern pattern,
        string replacement,
        ReplaceScope scope,
        IReadOnlyList<int> columns,
        long budgetBytes,
        Action<long>? progress,
        CancellationToken cancellation)
    {
        using SnapshotReader reader = snapshot.OpenReader();
        var writes = new List<CellWrite>();
        long estimate = 0;
        long truncatedSkipped = 0;
        long malformedSkipped = 0;
        int end = scope.FirstRow + scope.RowCount;
        for (int row = scope.FirstRow; row < end; row++)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((row - scope.FirstRow) % ProgressInterval == 0)
            {
                progress?.Invoke(row - scope.FirstRow);
            }

            ReplaceRow record = snapshot.RowForReplace(row, reader);
            IReadOnlyList<string> fields = record.Fields;
            if (record.Malformed)
            {
                // A malformed row is counted once, when a scoped value in it matches; nothing in it changes.
                if (columns.Any(column => column < fields.Count && MatchesCounted(pattern, fields[column]))) malformedSkipped++;
                continue;
            }

            foreach (int column in columns)
            {
                if (column >= fields.Count) continue;
                string value = fields[column];
                if (record.Truncated.Contains(column))
                {
                    if (MatchesCounted(pattern, value)) truncatedSkipped++;
                    continue;
                }

                string replaced = pattern.Replace(value, replacement);
                ThrowIfTimedOut(pattern);
                if (replaced == value) continue;

                writes.Add(new CellWrite(row, column, replaced));
                estimate += 2L * replaced.Length + FixedWriteBytes;
                if (estimate > budgetBytes)
                {
                    return new Result(null, Large: true, truncatedSkipped, malformedSkipped);
                }
            }
        }

        return new Result(writes, Large: false, truncatedSkipped, malformedSkipped);
    }

    /// <summary>The number of matches of a value, checked for a timeout: a timed-out pattern throws.</summary>
    private static bool MatchesCounted(SearchPattern pattern, string value)
    {
        int count = pattern.Count(value);
        ThrowIfTimedOut(pattern);
        return count > 0;
    }

    private static void ThrowIfTimedOut(SearchPattern pattern)
    {
        if (pattern.TimedOut)
        {
            throw new CsvSearchTimeoutException();
        }
    }
}
