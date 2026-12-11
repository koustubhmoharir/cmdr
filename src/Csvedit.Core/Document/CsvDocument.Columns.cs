using System.Globalization;
using Csvedit.Core.Csv;
using Csvedit.Core.Formulas;

namespace Csvedit.Core.Document;

public sealed partial class CsvDocument
{
    /// <summary>
    /// Inserts count empty fields at column index at in every record of the file, the header included (the lines skipped before the data are
    /// copied raw), as one undo step: one <see cref="Undo"/> returns to the state before. The records are rewritten by
    /// <see cref="CsvFile.InsertColumns(Stream, Stream, CsvFormat, long, int, int, CancellationToken, Action{long}?)"/> as a Transformed generation.
    /// </summary>
    /// <remarks>
    /// <see cref="IsBusy"/> is true until the returned task completes. A cancelled or refused insert (see <see cref="CsvEditException"/>) leaves
    /// the document unchanged. Like any generation, the operation makes an undo step even when no record changes.
    /// </remarks>
    /// <param name="at">The 0-based column index where the fields are inserted.</param>
    /// <param name="count">The number of empty fields inserted, at least 1.</param>
    /// <param name="progress">Called on the UI thread with the number of records read so far, every 1,000 records; null for none.</param>
    /// <param name="cancellation">Cancels the operation before its result is written; the document is unchanged.</param>
    /// <returns>The number of records written with changed fields.</returns>
    /// <exception cref="ArgumentOutOfRangeException">at is negative, or count is less than 1.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="TransformAsync{T}"/>.</exception>
    /// <exception cref="FileChangedException">As for <see cref="TransformAsync{T}"/>.</exception>
    /// <exception cref="CsvEditException">The task fails with it when a record has hidden fields (more fields than the limit): its columns cannot change.</exception>
    public Task<long> InsertColumnsAsync(int at, int count, Action<long>? progress = null, CancellationToken cancellation = default)
    {
        CsvFile.ValidateInsert(at, count);
        return TransformColumns(
            (input, target, format, start, token, posted) => CsvFile.InsertColumns(input, target, format, start, at, count, token, posted),
            formulas => formulas.AfterInsertFileColumns(at, count),
            progress,
            cancellation);
    }

    /// <summary>
    /// Deletes the fields at the given 0-based column indices from every record of the file, the header included (the lines skipped before the
    /// data are copied raw), as one undo step. The records are rewritten by <see cref="CsvFile.DeleteColumns(Stream, Stream, CsvFormat, long, IReadOnlyList{int}, CancellationToken, Action{long}?)"/>
    /// as a Transformed generation.
    /// </summary>
    /// <remarks>As for <see cref="InsertColumnsAsync"/>.</remarks>
    /// <param name="columns">The column indices to delete: sorted ascending, distinct and not negative, at least one.</param>
    /// <param name="progress">As for <see cref="InsertColumnsAsync"/>.</param>
    /// <param name="cancellation">As for <see cref="InsertColumnsAsync"/>.</param>
    /// <param name="removedFormulaIds">The formula columns to remove in the same undo step, if any.</param>
    /// <returns>The number of records written with changed fields.</returns>
    /// <exception cref="ArgumentNullException">columns is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, unsorted or has a duplicate.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A column index is negative.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="TransformAsync{T}"/>.</exception>
    /// <exception cref="FileChangedException">As for <see cref="TransformAsync{T}"/>.</exception>
    /// <exception cref="CsvEditException">The task fails with it as for <see cref="InsertColumnsAsync"/>.</exception>
    public Task<long> DeleteColumnsAsync(IReadOnlyList<int> columns, Action<long>? progress = null, CancellationToken cancellation = default,
        IReadOnlyCollection<int>? removedFormulaIds = null)
    {
        int[] deleted = CsvFile.ValidateDelete(columns);
        int[]? removed = removedFormulaIds?.ToArray();
        return TransformColumns(
            (input, target, format, start, token, posted) => CsvFile.DeleteColumns(input, target, format, start, deleted, token, posted),
            formulas => formulas.AfterDeleteFileColumns(deleted, removed),
            progress,
            cancellation);
    }

    /// <summary>
    /// Runs a column rewrite as a transform of the whole file from the end of the skipped lines on. The stream work gets a token linked to the
    /// document's lifetime and to the caller's cancellation (TransformAsync itself passes no token to its transform), and progress is posted to the UI thread.
    /// </summary>
    private Task<long> TransformColumns(
        Func<Stream, Stream, CsvFormat, long, CancellationToken, Action<long>?, long> rewrite,
        Func<FormulaSet, FormulaSet> rewriteFormulas,
        Action<long>? progress,
        CancellationToken cancellation)
    {
        Action<long>? posted = progress is { } report ? rows => _post(() => report(rows)) : null;
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);
        Task<long> task;
        try
        {
            task = TransformAsync((input, target, layout, start) =>
            {
                try
                {
                    return rewrite(input, target, layout.Format, start.SkippedEnd, linked.Token, posted);
                }
                catch (CsvColumnsException exception)
                {
                    throw new CsvEditException(ColumnsMessage(exception, layout, start));
                }
            }, linked.Token, rewriteFormulas);
        }
        catch
        {
            linked.Dispose();
            throw;
        }

        // The transform has finished when the task completes, so the linked source is no longer used.
        _ = task.ContinueWith(_ => linked.Dispose(), TaskScheduler.Default);
        return task;
    }

    /// <summary>
    /// The message for a refused record, with the row as the grid numbers it: the data rows from 1, the header not a row. With a header, record 0
    /// is the header and record r is data row r; without one, record r is data row r + 1.
    /// </summary>
    private static string ColumnsMessage(CsvColumnsException exception, CsvLayout layout, DataStart start)
    {
        string who = start.Header is null
            ? "Row " + (exception.Record + 1).ToString("N0", CultureInfo.InvariantCulture)
            : exception.Record == 0 ? "The header" : "Row " + exception.Record.ToString("N0", CultureInfo.InvariantCulture);
        return exception.Problem switch
        {
            CsvColumnsProblem.HiddenFields =>
                $"{who} has more than {layout.Format.Limits.MaxFields.ToString("N0", CultureInfo.InvariantCulture)} fields; columns cannot be inserted or deleted.",
            CsvColumnsProblem.TruncatedMalformed =>
                $"{who} is malformed and has a value longer than {layout.Format.Limits.MaxFieldChars.ToString("N0", CultureInfo.InvariantCulture)} characters; its columns cannot be changed.",
            _ => throw new ArgumentOutOfRangeException(nameof(exception)),
        };
    }
}
