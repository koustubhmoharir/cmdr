using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The column commands of the window: Insert column left and Insert column right add as many empty columns as there are target columns (left of
/// the lowest one, or right of the highest), and Delete columns removes the target columns. They run as a job of the document (see
/// <see cref="CsvDocument.InsertColumnsAsync"/> and <see cref="CsvDocument.DeleteColumnsAsync"/>), with the progress on the message line and Esc to
/// cancel, as the replace does. They are reached from the palette only: each command runs through a carrier key that is not advertised, and a
/// right-click on a column's header shows the column commands over the header's column.
/// </summary>
/// <remarks>
/// <para>
/// <b>Target columns.</b> The rectangle's columns when the selection has more than one cell, else the selected columns, else the cursor's column.
/// Insert left inserts at the lowest target column, and insert right after the highest, in both cases as many columns as there are targets: a
/// non-contiguous selection therefore inserts the same count at its lowest (or after its highest) column.
/// </para>
/// <para>
/// <b>After the job.</b> The cursor keeps its row. The cursor, selection and frozen prefix follow column identities. An insert moves the cursor
/// to the first inserted column and selects the inserted columns. Deleting the cursor's file column without a selection keeps its view index,
/// clamped to the remaining columns.
/// </para>
/// <para>
/// <b>Waiting.</b> A command over a file whose index is still reading waits for it, as a replace does (see <see cref="StartWaiting"/> in MainWindow.Save.cs).
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>
    /// The palette's carrier key for Insert column left. It is not advertised and not bound to anything else: the palette raises it, and the palette
    /// lists the command with no key text.
    /// </summary>
    internal static readonly Key InsertLeftKey = Key.F9.WithAlt;

    /// <summary>
    /// The palette's carrier key for Insert column right. It is not advertised and not bound to anything else: the palette raises it.
    /// </summary>
    internal static readonly Key InsertRightKey = Key.F10.WithAlt;

    /// <summary>
    /// The palette's carrier key for Delete columns. It is not advertised and not bound to anything else: the palette raises it.
    /// </summary>
    internal static readonly Key DeleteColumnsKey = Key.F11.WithAlt;

    /// <summary>The message of an insert or a delete while an insert is running or waiting for the index.</summary>
    internal const string BusyInsertingColumns = "Please wait: inserting columns.";

    /// <summary>The message of an insert or a delete while a delete is running or waiting for the index.</summary>
    internal const string BusyDeletingColumns = "Please wait: deleting columns.";

    // A column command waiting for the index to finish reading the file, or null.
    private ColumnsRequest? _columnsWaiting;

    // The column command running (its task is the window's job), or null; and its cancellation source.
    private ColumnsRequest? _columnsJob;
    private CancellationTokenSource? _columnsCancel;
    private int? _columnMenuTarget;

    // What a column command does: an insert of Count columns at At, or a delete of the Deleted columns (sorted, distinct; At is the lowest).
    private sealed record ColumnsRequest(bool Insert, int At, int Count, IReadOnlyList<int> Deleted, IReadOnlyList<int> RemovedFormulas);

    /// <summary>The column keys (the palette's carrier keys). Returns false for a key they do not bind.</summary>
    private bool HandleColumnKey(Key key)
    {
        if (key == InsertFormulaLeftKey || key == InsertFormulaRightKey)
        {
            InsertFormula(left: key == InsertFormulaLeftKey);
            return true;
        }

        if (key == InsertLeftKey || key == InsertRightKey)
        {
            InsertFileColumns(left: key == InsertLeftKey);
            return true;
        }

        if (key == DeleteColumnsKey)
        {
            DeleteTargetColumns();
            return true;
        }

        return false;
    }

    /// <summary>
    /// The view columns a column command acts on: the rectangle's columns when the selection has more than one cell, else the
    /// selected columns, else the cursor's column.
    /// </summary>
    private IReadOnlyList<int> TargetViewColumns()
    {
        GridRange? range = _grid.SelectedRange;
        if (range is { } rectangle && (rectangle.RowCount > 1 || rectangle.ColumnCount > 1))
        {
            return Enumerable.Range(rectangle.FirstColumn, rectangle.ColumnCount).ToArray();
        }

        if (_model.Selection.SelectedColumns.Count > 0)
        {
            return _model.Selection.SelectedColumns.Order().ToArray();
        }

        return [_model.Position.Column];
    }

    /// <summary>Inserts file columns beside the file targets or into the gap of the outer formula target.</summary>
    private void InsertFileColumns(bool left)
    {
        ColumnMap map = _model.Map;
        IReadOnlyList<int> targets = TargetViewColumns();
        IReadOnlyList<int> files = map.FileColumns(targets);
        int at = files.Count > 0
            ? (left ? files[0] : files[^1] + 1)
            : map.GapOf(left ? targets[0] : targets[^1]) + 1;
        RequestColumnCommand(new ColumnsRequest(true, at, files.Count > 0 ? files.Count : targets.Count, [], []));
    }

    /// <summary>Removes formula definitions directly, or submits one transform for file columns and any selected formulas.</summary>
    private void DeleteTargetColumns()
    {
        ColumnMap map = _model.Map;
        IReadOnlyList<int> targets = TargetViewColumns();
        IReadOnlyList<int> files = map.FileColumns(targets);
        int[] formulas = targets.Select(column => map[column]).Where(id => id.IsFormula).Select(id => id.Index).ToArray();
        if (files.Count > 0)
        {
            RequestColumnCommand(new ColumnsRequest(false, files[0], targets.Count, files, formulas));
            return;
        }

        if (TryEditFormulas(_document.Formulas.WithoutFormulas(formulas)) is { } error)
        {
            ShowMessage(error, error: true);
            return;
        }

        DocumentChanged();
        ShowDeletedColumns(formulas.Length);
    }

    // Runs a column command, or refuses it with its message: a read-only file, a job or a wait that is running, a save that waits, or an index that
    // failed. A file whose index is still reading makes the command wait for it.
    private void RequestColumnCommand(ColumnsRequest request)
    {
        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        if (_savePending)
        {
            ShowMessage(BusySaving, error: true);
            return;
        }

        if (_document.Index.Failure is { } failure)
        {
            ShowMessage(failure.Message, error: true);
            return;
        }

        if (!_document.Index.Complete)
        {
            _columnsWaiting = request;
            ShowProgress(ReadingText());
            return;
        }

        StartColumns(request);
    }

    // Starts a column command over a document whose index is complete. The progress and the completion are posted back to the UI thread by the
    // document.
    private void StartColumns(ColumnsRequest request)
    {
        var cancel = new CancellationTokenSource();
        Action<long> progress = rows => ShowProgress(ColumnsProgressText(request, rows));
        Task task;
        try
        {
            task = request.Insert
                ? _document.InsertColumnsAsync(request.At, request.Count, progress, cancel.Token)
                : _document.DeleteColumnsAsync(request.Deleted, progress, cancel.Token, removedFormulaIds: request.RemovedFormulas);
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

        _columnsCancel = cancel;
        _columnsJob = request;
        _job = task;
        _jobKind = JobKind.Columns;
        ShowProgress(ColumnsProgressText(request, 0));
    }

    // The progress message of a column command: the records read so far, and how to cancel it (as the replace's progress says).
    private static string ColumnsProgressText(ColumnsRequest request, long rows) =>
        FormattableString.Invariant($"{(request.Insert ? "Inserting columns" : "Deleting columns")}… {rows:N0} rows — Esc cancels");

    // The message of a command that was cancelled, while it runs or waits for the index.
    private static string CancelledText(ColumnsRequest request) => request.Insert ? "Insert columns cancelled" : "Delete columns cancelled";

    // The message of a refused or running command's kind, for the busy refusals.
    private static string BusyColumnsMessage(ColumnsRequest? request) => request is { Insert: false } ? BusyDeletingColumns : BusyInsertingColumns;

    /// <summary>
    /// Called by <see cref="StartWaiting"/> while a column command waits for the index: a failed index drops it with its message, a reading index
    /// shows the progress, and a complete one starts it.
    /// </summary>
    private void ContinueWaitingColumns(ColumnsRequest waiting)
    {
        if (_document.Index.Failure is { } failure)
        {
            _columnsWaiting = null;
            ShowMessage(failure.Message, error: true);
            return;
        }

        if (!_document.Index.Complete)
        {
            ShowProgress(ReadingText());
            return;
        }

        _columnsWaiting = null;
        StartColumns(waiting);
    }

    /// <summary>
    /// Esc during a column command: one waiting for the index is dropped at once, with its cancelled message. A running one is cancelled, and shows
    /// <see cref="Cancelling"/> until its finish shows the outcome; a job that has already completed is left to its finish (Esc does nothing for it).
    /// Returns false when neither runs, or the running one has completed, so that Esc is the window's other key.
    /// </summary>
    private bool CancelColumnsOnEsc()
    {
        if (_columnsWaiting is { } waiting)
        {
            _columnsWaiting = null;
            ShowMessage(CancelledText(waiting), error: false);
            return true;
        }

        if (_columnsCancel is null || _columnsJob is null || _job is { IsCompleted: true })
        {
            return false;
        }

        _columnsCancel.Cancel();
        ShowProgress(Cancelling);
        return true;
    }

    // Cancels a running column command when the window is disposed; its completion is then not applied.
    private void CancelRunningColumns() => _columnsCancel?.Cancel();

    /// <summary>
    /// The result of a column command that completed, on the UI thread. The grid refresh remaps the old columns to the new layout, then the frozen
    /// count is remembered as Alt+F does and the message says how many columns changed.
    /// </summary>
    private void FinishColumns(Task job)
    {
        ColumnsRequest? request = _columnsJob;
        _columnsJob = null;
        _columnsCancel?.Dispose();
        _columnsCancel = null;
        if (request is null)
        {
            return;
        }

        if (job.IsCanceled)
        {
            ShowMessage(CancelledText(request), error: false);
            return;
        }

        if (job.IsFaulted)
        {
            ShowMessage(ColumnsFailure(job.Exception?.InnerException), error: true);
            return;
        }

        GridPosition position = _model.Position;
        int oldCursor = position.Column;
        ColumnId cursorColumn = _model.Map[oldCursor];
        bool keepCursorIndex = !request.Insert && !cursorColumn.IsFormula && request.Deleted.Contains(cursorColumn.Index) &&
            _model.Selection.SelectedColumns.Count == 0 &&
            _grid.SelectedRange is not { RowCount: > 1 } and not { ColumnCount: > 1 };
        _model.Refresh(RemapFileColumn);
        if (request.Insert)
        {
            position.ClearRange();
            position.Column = _model.Map.ViewOfFile(request.At);
            SetColumnSelection(Enumerable.Range(request.At, request.Count).Select(_model.Map.ViewOfFile));
        }
        else if (keepCursorIndex)
        {
            position.Column = Math.Min(oldCursor, _model.Map.Count - 1);
        }

        SaveFrozen();
        if (!request.Insert)
        {
            ShowDeletedColumns(request.Count);
            return;
        }

        string noun = request.Count == 1 ? "column" : "columns";
        ShowMessage(FormattableString.Invariant($"Inserted {request.Count:N0} {noun}"), error: false);

        int RemapFileColumn(int column)
        {
            if (request.Insert)
            {
                return column < request.At ? column : column + request.Count;
            }

            return request.Deleted.Contains(column) ? -1 : column - request.Deleted.Count(deleted => deleted < column);
        }
    }

    /// <summary>Reports the number of file and formula columns removed by a completed command.</summary>
    private void ShowDeletedColumns(int count)
    {
        string noun = count == 1 ? "column" : "columns";
        ShowMessage(FormattableString.Invariant($"Deleted {count:N0} {noun}"), error: false);
    }

    /// <summary>
    /// The message of a column command that failed: a file changed on disk, or the error's own message (a row the command refuses names it, as the
    /// core writes it).
    /// </summary>
    private static string ColumnsFailure(Exception? error) => error switch
    {
        FileChangedException => FileChanged,
        _ => error?.Message ?? "The columns could not be changed.",
    };

    // Replaces the column selection with the given columns: the selected columns are cleared, then the given ones are selected.
    private void SetColumnSelection(IEnumerable<int> columns)
    {
        GridColumnSelection selection = _model.Selection;
        foreach (int selected in selection.SelectedColumns.ToArray())
        {
            selection.ToggleColumn(selected);
        }

        foreach (int column in columns)
        {
            selection.ToggleColumn(column);
        }

        _grid.Redraw();
    }

    /// <summary>
    /// A right-click on a column's header: when the column is not a target column, the selection is replaced by that column (as a left click on the
    /// header does, and the rectangle is dropped); then the palette shows the column commands, and the chosen one runs over the targets.
    /// </summary>
    /// <param name="column">The column, zero-based.</param>
    private void ShowColumnCommands(int column)
    {
        if (!TargetViewColumns().Contains(column))
        {
            _model.Position.ClearRange();
            SetColumnSelection([column]);
        }

        _columnMenuTarget = column;
        try
        {
            CommandPalette.Show(Ui, CsveditHints.ColumnCommands);
        }
        finally
        {
            _columnMenuTarget = null;
        }

        RefreshBars();
    }
}
