using Csvedit.Core.Csv;
using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The Replace of the window: Ctrl+R (and Ctrl+H, for the Windows console, where it is a key of its own) opens the Replace dialog over the selection,
/// the selected columns or all columns, and the replace runs as a job of the document (see <see cref="CsvDocument.ReplaceAsync"/>). Esc cancels it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Scope.</b> A selection of more than one cell is its rectangle; otherwise the selected columns, or every column; over the rows of the scope. The
/// scope is fixed when the dialog is answered, so a later move of the cursor does not change it; the rows of the document are counted when the replace
/// starts, after the index has read the file.
/// </para>
/// <para>
/// <b>Waiting.</b> A replace over a file whose index is still reading waits for it, as a save does: the progress shows on the message line, and Esc
/// cancels the wait (see <see cref="StartWaiting"/> in MainWindow.Save.cs).
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>Ctrl+R: opens the Replace dialog.</summary>
    internal static readonly Key ReplaceKey = Key.R.WithCtrl;

    /// <summary>
    /// Ctrl+H: the same as Ctrl+R. Unix terminals send Ctrl+H as Backspace, so it is an alias only where the terminal tells it from Backspace (the
    /// Windows console).
    /// </summary>
    internal static readonly Key ReplaceAliasKey = Key.H.WithCtrl;

    /// <summary>The message of a replace that was cancelled with Esc, while it runs or waits for the index.</summary>
    internal const string ReplaceCancelled = "Replace cancelled";

    /// <summary>The message of a replace whose pattern timed out: nothing was changed.</summary>
    internal const string ReplaceTimedOut = "The pattern timed out; nothing was replaced.";

    /// <summary>The message of an edit or a save while a replace runs or waits.</summary>
    internal const string BusyReplacing = "Please wait: replacing.";

    /// <summary>
    /// The progress message after Esc on a running job: the cancellation is requested, and the job's finish shows the outcome (the cancelled message,
    /// or the result when the job had already been applied).
    /// </summary>
    internal const string Cancelling = "Cancelling…";

    // The cancellation source of the replace running, or null. Its task is the window's job (_job), taken on the UI thread (see FinishReplace).
    private CancellationTokenSource? _replaceCancel;

    // A replace waiting for the index to finish reading the file, or null.
    private ReplaceRequest? _replaceWaiting;

    // What the scope of a replace is: the rectangle of the selection when it has more than one cell (its columns are the rectangle's), else the
    // selected columns, or every column when null. The rows are the rectangle's, or all of the document's.
    private sealed record ReplaceTarget(GridRange? Rectangle, IReadOnlyList<int>? Columns);

    // A replace that was answered: the query and the replacement, and the scope it runs over.
    private sealed record ReplaceRequest(SearchQuery Query, string Replacement, GridRange? Rectangle, IReadOnlyList<int>? FileColumns);

    /// <summary>Ctrl+R and Ctrl+H: opens the Replace dialog. Returns false for a key it does not bind.</summary>
    private bool HandleReplaceKey(Key key)
    {
        if (key != ReplaceKey && key != ReplaceAliasKey)
        {
            return false;
        }

        ShowReplaceDialog();
        return true;
    }

    /// <summary>
    /// Esc during a replace: a replace waiting for the index is dropped at once, with its message. A running one is cancelled, and shows
    /// <see cref="Cancelling"/> until its finish shows the outcome; a job that has already completed is left to its finish (Esc does nothing for it).
    /// Returns false when neither runs, or the running one has completed, so that Esc is the window's other key.
    /// </summary>
    private bool CancelReplaceOnEsc()
    {
        if (_replaceWaiting is not null)
        {
            _replaceWaiting = null;
            ShowMessage(ReplaceCancelled, error: false);
            return true;
        }

        if (_replaceCancel is null || _job is { IsCompleted: true })
        {
            return false;
        }

        _replaceCancel.Cancel();
        ShowProgress(Cancelling);
        return true;
    }

    // Cancels a running replace when the window is disposed; its completion is then not applied.
    private void CancelRunningReplace() => _replaceCancel?.Cancel();

    // Shows the Replace dialog over the scope of the grid, and runs the replace it answers. Refused with its message while the file is read-only, or a
    // job or another replace runs; a file whose index failed cannot be replaced. The dialog is in this window's tab: the answer comes after it closes.
    private void ShowReplaceDialog()
    {
        ReplaceTarget target = CurrentTarget();
        IEnumerable<int>? viewColumns = target.Rectangle is { } range
            ? Enumerable.Range(range.FirstColumn, range.ColumnCount)
            : target.Columns;
        IReadOnlyList<int>? fileColumns = viewColumns is null ? null : _model.Map.FileColumns(viewColumns);
        if (fileColumns is { Count: 0 })
        {
            ShowMessage(FindFileColumnsOnly, error: true);
            return;
        }

        if (ReplaceRefusal() is { } refusal)
        {
            ShowMessage(refusal, error: true);
            return;
        }

        // The dialog starts with the query the search uses now (the last one, when the bar is closed), and steps through the bar's terms.
        ReplaceDialog.Ask(Ui, this, _search.CurrentQuery, ScopeText(target), _search.Bar.History, answer => ReplaceAnswered(target, fileColumns, answer));
    }

    // The message that refuses a replace now, or null when it may run: the file is read-only, a job runs or a save waits, or the index failed.
    private string? ReplaceRefusal()
    {
        if (_readOnly)
        {
            return ReadOnlyMessage;
        }

        if (BusyMessage() is { } busy)
        {
            return busy;
        }

        if (_savePending)
        {
            return BusySaving;
        }

        return _document.Index.Failure?.Message;
    }

    // The replace that the dialog answered. The index and the jobs ran while the dialog was open, so the refusals are checked again.
    private void ReplaceAnswered(ReplaceTarget target, IReadOnlyList<int>? fileColumns, (SearchQuery Query, string Replacement)? answer)
    {
        if (_disposed)
        {
            return;
        }

        RefreshBars();
        if (answer is not { } chosen)
        {
            return;
        }

        if (ReplaceRefusal() is { } refusal)
        {
            ShowMessage(refusal, error: true);
            return;
        }

        // The Find text and the options are the search's afterwards, so that F3 finds what was replaced.
        _search.SetQuery(chosen.Query);
        var request = new ReplaceRequest(chosen.Query, chosen.Replacement, target.Rectangle, fileColumns);
        if (!_document.Index.Complete)
        {
            _replaceWaiting = request;
            ShowProgress(ReadingText());
            return;
        }

        StartReplace(request);
    }

    /// <summary>
    /// The scope the grid shows now: the rectangle of the selection when it has more than one cell, else the selected columns (none is all of them).
    /// </summary>
    private ReplaceTarget CurrentTarget()
    {
        GridRange? range = _grid.SelectedRange;
        if (range is { } rectangle && rectangle.RowCount * rectangle.ColumnCount > 1)
        {
            return new ReplaceTarget(rectangle, null);
        }

        IReadOnlyList<int>? columns = _model.Selection.SelectedColumns.Count > 0 ? _model.Selection.SelectedColumns.Order().ToArray() : null;
        return new ReplaceTarget(null, columns);
    }

    /// <summary>
    /// The read-only line of the dialog: <c>In the selection: rows 3–10, columns 2–4</c> (1-based, as the gutter), <c>In the columns amount, status</c>,
    /// or <c>In all columns</c>.
    /// </summary>
    private string ScopeText(ReplaceTarget target)
    {
        if (target.Rectangle is { } rectangle)
        {
            return FormattableString.Invariant($"In the selection: {Span("row", rectangle.FirstRow + 1, rectangle.LastRow + 1)}, {Span("column", rectangle.FirstColumn + 1, rectangle.LastColumn + 1)}");
        }

        if (target.Columns is not { } columns)
        {
            return "In all columns";
        }

        string names = string.Join(", ", columns.Select(column => _model.Layout.Data.Header(column)));
        return (columns.Count == 1 ? "In the column " : "In the columns ") + names;
    }

    // A span of numbers for the scope line: "row 3", or "rows 3–10" (the numbers are 1-based and shown as the gutter shows them).
    private static string Span(string word, int first, int last) =>
        first == last ? FormattableString.Invariant($"{word} {first:N0}") : FormattableString.Invariant($"{word}s {first:N0}–{last:N0}");

    /// <summary>The scope of a replace as the document takes it: the rows and columns, with the document's rows counted now (its index is complete).</summary>
    private ReplaceScope ScopeOf(ReplaceRequest request)
    {
        IReadOnlyList<int> columns = request.FileColumns ?? Enumerable.Range(0, _model.Map.FileColumnCount).ToArray();
        return request.Rectangle is { } rectangle
            ? new ReplaceScope(rectangle.FirstRow, rectangle.RowCount, columns)
            : new ReplaceScope(0, _document.RowCount, columns);
    }

    // Starts the replace of a request over a document whose index is complete. The pattern is compiled here; the job's progress and its completion
    // are posted back to the UI thread by the document.
    private void StartReplace(ReplaceRequest request)
    {
        SearchPattern? pattern = SearchPattern.Create(request.Query, out string? error);
        if (pattern is null)
        {
            ShowMessage(error ?? GridSearchController.InvalidPattern, error: true);
            return;
        }

        var cancel = new CancellationTokenSource();
        Task<ReplaceResult> task;
        try
        {
            task = _document.ReplaceAsync(pattern, request.Replacement, ScopeOf(request), rows => ShowProgress(ReplacingText(rows)), cancel.Token);
        }
        catch (FileChangedException)
        {
            cancel.Dispose();
            ShowMessage(FileChanged, error: true);
            return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            cancel.Dispose();
            ShowMessage(ex.Message, error: true);
            return;
        }

        _replaceCancel = cancel;
        _job = task;
        _jobKind = JobKind.Replace;
        ShowProgress(ReplacingText(0));
    }

    /// <summary>The progress message of a replace: the rows walked so far, and how to cancel it.</summary>
    internal static string ReplacingText(long rows) => FormattableString.Invariant($"Replacing… {rows:N0} rows — Esc cancels");

    /// <summary>
    /// The result of a replace that completed, on the UI thread. A small replace is applied as overlay edits, and so the after-edit consolidation
    /// check follows it; a large one is a generation, which the document has already applied. The message is the count, with the skipped values.
    /// </summary>
    private void FinishReplace(Task<ReplaceResult> task)
    {
        _replaceCancel?.Dispose();
        _replaceCancel = null;
        if (task.IsCanceled)
        {
            ShowMessage(ReplaceCancelled, error: false);
            return;
        }

        if (task.IsFaulted)
        {
            ShowMessage(ReplaceFailure(task.Exception?.InnerException), error: true);
            return;
        }

        ReplaceResult result = task.Result;
        if (!result.AsGeneration && result.CellsReplaced > 0)
        {
            AfterEdit();
        }

        ShowMessage(ReplaceMessage(result), error: false);
    }

    /// <summary>The message of a replace that failed: a timed-out pattern, a file changed on disk, or the error's own message.</summary>
    private static string ReplaceFailure(Exception? error) => error switch
    {
        CsvSearchTimeoutException => ReplaceTimedOut,
        FileChangedException => FileChanged,
        InvalidOperationException or IOException => error.Message,
        _ => error?.Message ?? "The replace failed.",
    };

    /// <summary>
    /// The result's message: <c>312 replaced in 120 rows</c>, or <c>No matches</c> when nothing changed; then the skipped values and rows, as
    /// <c>· 2 truncated values skipped</c> and <c>· 1 malformed row skipped</c>.
    /// </summary>
    internal static string ReplaceMessage(ReplaceResult result)
    {
        string text = result.CellsReplaced == 0
            ? GridSearchController.NoMatches
            : FormattableString.Invariant($"{result.CellsReplaced:N0} replaced in {result.RowsChanged:N0} {(result.RowsChanged == 1 ? "row" : "rows")}");
        if (result.TruncatedSkipped > 0)
        {
            text += FormattableString.Invariant($" · {result.TruncatedSkipped:N0} truncated {(result.TruncatedSkipped == 1 ? "value" : "values")} skipped");
        }

        if (result.MalformedSkipped > 0)
        {
            text += FormattableString.Invariant($" · {result.MalformedSkipped:N0} malformed {(result.MalformedSkipped == 1 ? "row" : "rows")} skipped");
        }

        return text;
    }
}
