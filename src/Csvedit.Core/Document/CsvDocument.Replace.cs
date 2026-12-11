using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Document;

public sealed partial class CsvDocument
{
    /// <summary>
    /// Replaces every match of the pattern in the scope's cells, as one undo step. The cells are walked in the background over a snapshot
    /// (<c>DocumentReplace</c>). When the changes fit in a quarter of <see cref="DocumentOptions.OverlayBudgetBytes"/> they are applied
    /// as sparse overlay edits (<see cref="Overlay.SetCellValues"/>); otherwise the walk stops and the replace runs as a Transformed generation
    /// through <c>CsvFile.ReplaceAll</c> (its stream form, over the scope's rows and columns),
    /// so that one <see cref="Undo"/> returns to the state before the replace. The two paths change the same cells.
    /// </summary>
    /// <remarks>
    /// <see cref="IsBusy"/> is true from the call until the returned task completes: edits, undo, redo and saves are refused meanwhile. A
    /// replace that changes nothing makes no undo step and leaves the document clean. Cancelling, or a timed-out pattern
    /// (<see cref="CsvSearchTimeoutException"/>), leaves the document unchanged. The header row is never replaced.
    /// </remarks>
    /// <param name="pattern">The matcher of the search; its matches in each cell are replaced.</param>
    /// <param name="replacement">The replacement text; a .NET substitution pattern (<c>$1</c>) for a regex pattern.</param>
    /// <param name="scope">The rows and columns replaced.</param>
    /// <param name="progress">Called on the UI thread with the number of rows walked so far, every 1,000 rows; null for none.</param>
    /// <param name="cancellation">Cancels the replace before its result is applied.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The scope is outside the document, or a column is negative.</exception>
    /// <exception cref="InvalidOperationException">
    /// As for <see cref="ConsolidateAsync"/>: the index is not complete, it failed, a save or generation write is running, or the document is disposed.
    /// </exception>
    /// <exception cref="FileChangedException">The file changed on disk before the snapshot for the replace could be taken.</exception>
    public Task<ReplaceResult> ReplaceAsync(
        SearchPattern pattern,
        string replacement,
        ReplaceScope scope,
        Action<long>? progress = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(scope.Columns);
        ArgumentOutOfRangeException.ThrowIfNegative(scope.FirstRow);
        ArgumentOutOfRangeException.ThrowIfNegative(scope.RowCount);
        foreach (int column in scope.Columns)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(column);
        }

        PrepareGeneration();
        if ((long)scope.FirstRow + scope.RowCount > RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(scope), "The rows are outside the document.");
        }

        int[] columns = scope.Columns.Distinct().Order().ToArray();
        DocumentSnapshot snapshot = Snapshot();
        var completion = new TaskCompletionSource<ReplaceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation, _lifetime.Token);
        Action<long>? posted = null;
        if (progress is { } report)
        {
            posted = rows => _post(() => report(rows));
        }

        long applyLimit = _options.OverlayBudgetBytes / 4;
        _busy = true;
        _ = Task.Run(() =>
        {
            DocumentReplace.Result walked;
            try
            {
                walked = DocumentReplace.Walk(snapshot, pattern, replacement, scope, columns, applyLimit, posted, linked.Token);
            }
            catch (Exception exception)
            {
                _post(() => FailReplace(completion, linked, exception));
                return;
            }

            _post(() => CompleteReplaceWalk(walked, snapshot, pattern, replacement, scope, columns, posted, completion, linked));
        });
        return completion.Task;
    }

    /// <summary>
    /// The walk finished, on the UI thread: a small result is applied as overlay edits (one step, none when nothing changed); a large one
    /// starts the generation. Nothing changes when the replace was cancelled, or when the document was disposed meanwhile.
    /// </summary>
    private void CompleteReplaceWalk(
        DocumentReplace.Result walked,
        DocumentSnapshot snapshot,
        SearchPattern pattern,
        string replacement,
        ReplaceScope scope,
        int[] columns,
        Action<long>? posted,
        TaskCompletionSource<ReplaceResult> completion,
        CancellationTokenSource linked)
    {
        _busy = false;
        if (_disposed || linked.IsCancellationRequested)
        {
            linked.Dispose();
            completion.TrySetCanceled();
            return;
        }

        try
        {
            if (walked.Large)
            {
                // The generation's task completes the replace; the linked source lives until it does.
                StartLargeReplace(pattern, replacement, scope, columns, posted, completion, linked);
                return;
            }

            if (snapshot.Version != Version)
            {
                throw new InvalidOperationException("The document changed during the replace.");
            }

            IReadOnlyList<CellWrite> writes = walked.Writes!;
            linked.Dispose();
            if (writes.Count == 0)
            {
                completion.TrySetResult(new ReplaceResult(0, 0, walked.TruncatedSkipped, walked.MalformedSkipped, AsGeneration: false));
                return;
            }

            if (_current.Source is FileSource) TakeSnapshot();
            long before = Overlay.Version;
            Overlay.SetCellValues(writes, replacesContent: true);
            if (Overlay.Version != before) DropFuture();
            LastNote = null;
            long rows = writes.Select(write => write.Row).Distinct().LongCount();
            completion.TrySetResult(new ReplaceResult(writes.Count, rows, walked.TruncatedSkipped, walked.MalformedSkipped, AsGeneration: false));
        }
        catch (Exception exception)
        {
            linked.Dispose();
            completion.TrySetException(exception);
        }
    }

    /// <summary>
    /// The large replace: the rows are rewritten by <c>CsvFile.ReplaceAll</c>
    /// as a transformed generation. The transform reads the document as it is (the walk ran on the same version, and the document is busy throughout),
    /// and the header is before the data start, so it is never replaced. Called on the UI thread with the document not busy.
    /// </summary>
    private void StartLargeReplace(
        SearchPattern pattern,
        string replacement,
        ReplaceScope scope,
        int[] columns,
        Action<long>? posted,
        TaskCompletionSource<ReplaceResult> completion,
        CancellationTokenSource linked)
    {
        Task<CsvReplaceAllResult> transformed = TransformAsync(
            (input, target, layout, start) => CsvFile.ReplaceAll(
                input,
                target,
                layout.Format,
                start.Offset,
                new CsvSearch(pattern, columns),
                replacement,
                linked.Token,
                firstRecord: scope.FirstRow,
                count: scope.RowCount,
                progress: posted),
            linked.Token);
        // The transform completes on the UI thread, but its continuation runs on the pool: the result is posted back, so that the replace completes
        // on the UI thread as the small path does (the window takes a job's result after a posted action).
        _ = transformed.ContinueWith(task => _post(() =>
        {
            linked.Dispose();
            if (task.IsCanceled)
            {
                completion.TrySetCanceled();
            }
            else if (task.IsFaulted)
            {
                completion.TrySetException(task.Exception!.InnerExceptions);
            }
            else
            {
                CsvReplaceAllResult result = task.Result;
                completion.TrySetResult(new ReplaceResult(result.CellsChanged, result.RowsChanged, result.TruncatedSkipped, result.MalformedSkipped, AsGeneration: true));
            }
        }), TaskScheduler.Default);
    }

    /// <summary>The walk failed (a timeout, a cancellation or a read error): the document is unchanged.</summary>
    private void FailReplace(TaskCompletionSource<ReplaceResult> completion, CancellationTokenSource linked, Exception exception)
    {
        _busy = false;
        linked.Dispose();
        if (exception is OperationCanceledException)
        {
            completion.TrySetCanceled();
        }
        else
        {
            completion.TrySetException(exception);
        }
    }
}
