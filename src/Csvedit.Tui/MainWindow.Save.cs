using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The saving of the window and the background work of its document: Ctrl+S, the save of a document whose index is still reading the file (it
/// waits, Esc cancels), the question about a change on disk, the consolidation that makes room for more edits, and the unsaved-changes flow
/// (<see cref="Guard"/>) that a reopen with another layout goes through.
/// </summary>
/// <remarks>
/// <para>
/// <b>Jobs.</b> A save or a consolidation runs on the document's background task. Its result is taken on the UI thread: the document posts the
/// completion through the window's invoke, and <see cref="DocumentChanged"/> finds the job completed (see <see cref="FinishJob"/>). While a job runs,
/// edits are refused with a message, and navigation and search keep working.
/// </para>
/// <para>
/// <b>Unsaved changes.</b> A reopen with another layout asks Save, Discard or Cancel when the document is dirty, Save by default. Quitting is the host's, which asks about the unsaved changes through the session.
/// Save saves, and the action runs once the save succeeds; a failed or cancelled save keeps the window.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>Ctrl+S: saves the document.</summary>
    internal static readonly Key SaveKey = Key.S.WithCtrl;

    /// <summary>The message of a save that wrote the file.</summary>
    internal const string Saved = "Saved";

    /// <summary>The progress message of a save.</summary>
    internal const string Saving = "Saving…";

    /// <summary>The message of a save cancelled with Esc (while the file is read) or answered with Cancel.</summary>
    internal const string SaveCancelled = "Save cancelled";

    /// <summary>The message of a reload from disk, which discards the edits.</summary>
    internal const string Reloaded = "Reloaded";

    /// <summary>The progress message of a consolidation.</summary>
    internal const string MakingRoom = "Making room for more edits…";

    /// <summary>The message of an edit or a save while a save is running.</summary>
    internal const string BusySaving = "Please wait: saving.";

    /// <summary>The message of an edit while a consolidation runs.</summary>
    internal const string BusyMakingRoom = "Please wait: making room for more edits.";

    /// <summary>The question of a save over a file that changed on disk.</summary>
    internal const string ChangedOnDisk = "The file changed on disk since it was read.";

    /// <summary>The title of the unsaved-changes question.</summary>
    internal const string UnsavedTitle = "Unsaved changes";

    /// <summary>The message of a save of a file whose index could not read it.</summary>
    internal const string Unreadable = "The file cannot be saved: it could not be read.";

    // The kind of the background job of the document (JobKind.None when none runs).
    private enum JobKind
    {
        None,
        Save,
        Consolidation,
        Replace,
        Columns,
    }

    /// <summary>
    /// The message of a refused edit or save while a job runs or a replace or a column command waits for the index, or null when none does.
    /// </summary>
    private string? BusyMessage() => _jobKind switch
    {
        JobKind.Save => BusySaving,
        JobKind.Consolidation => BusyMakingRoom,
        JobKind.Replace => BusyReplacing,
        JobKind.Columns => BusyColumnsMessage(_columnsJob),
        _ => _replaceWaiting is not null ? BusyReplacing
            : _columnsWaiting is { } waitingColumns ? BusyColumnsMessage(waitingColumns)
            : _document.IsBusy ? BusySaving
            : null,
    };

    /// <summary>
    /// Runs an action that replaces the document (a reopen with another layout) once it is safe to: at once when the document is clean; with
    /// unsaved changes it asks Save, Discard or Cancel (Save by default). Save saves and then runs the action, when the save succeeds; Discard runs
    /// it; Cancel leaves the window as it is.
    /// </summary>
    /// <param name="leave">The action.</param>
    private void Guard(Action leave)
    {
        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        if (!_document.IsDirty)
        {
            leave();
            return;
        }

        // The question is in this window's tab: the answer is taken when it closes.
        Confirm.Choose(Ui, this, UnsavedTitle, Confirm.FileQuestion(_opened.Path, "Save changes?", "Discard removes your unsaved edits."), ["Save", "Discard", "Cancel"], choice => GuardAnswered(choice, leave));
    }

    // The answer to the unsaved-changes question: Save saves and then leaves; Discard leaves at once, when no job runs; Cancel keeps the window.
    private void GuardAnswered(int? choice, Action leave)
    {
        if (_disposed)
        {
            return;
        }

        switch (choice)
        {
            case 0:
                RequestSave(then: leave);
                break;
            case 1:
                if (BusyMessage() is { } busy)
                {
                    ShowMessage(busy, error: true);
                    break;
                }

                leave();
                break;
        }
    }

    /// <summary>
    /// Saves the document. While the index is still reading the file the save waits for it, with the progress on the message line, and Esc cancels
    /// the wait. <paramref name="then"/> runs once the save succeeds, and is dropped when the save does not happen.
    /// </summary>
    /// <param name="then">The action after a successful save, or null.</param>
    private Action<bool>? _sessionSave;
    private bool? _sessionSaveResult;
    // Set while SaveSession makes its request: a completion inside it is delivered by SaveSession, after the session has changed.
    private bool _sessionSaveRequesting;
    internal void SaveSession(Action<bool> completed)
    {
        if (_sessionSave is not null || !PrepareSessionLeave()) { completed(false); return; }
        _sessionSave = completed;
        _sessionSaveRequesting = true;
        try
        {
            RequestSave(null);
        }
        finally
        {
            _sessionSaveRequesting = false;
        }

        SessionChanged?.Invoke();
        FlushSessionSave();
    }
    private void CompleteSessionSave(bool success)
    {
        if (_sessionSave is not null) _sessionSaveResult ??= success;
    }
    private void FlushSessionSave()
    {
        if (_sessionSaveRequesting) return;
        if (_sessionSaveResult is not { } result || _sessionSave is not { } callback) return;
        _sessionSave = null;
        _sessionSaveResult = null;
        callback(result);
    }

    private void RequestSave(Action? then)
    {
        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            CompleteSessionSave(false);
            return;
        }

        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            CompleteSessionSave(false);
            return;
        }

        if (_document.Index.Failure is not null)
        {
            ShowMessage(Unreadable, error: true);
            CompleteSessionSave(false);
            return;
        }

        if (then is not null)
        {
            _afterSave = then;
        }

        if (!_document.Index.Complete)
        {
            _savePending = true;
            ShowProgress(ReadingText());
            return;
        }

        StartSave();
    }

    /// <summary>
    /// Starts the save of a document whose index is complete. A file that changed on disk is asked about first (Overwrite is the default); Reload
    /// discards the edits and reopens the file. A deleted file is written again.
    /// </summary>
    private void StartSave()
    {
        _savePending = false;
        DiskChange change;
        try
        {
            change = _document.CheckDisk();
        }
        catch (IOException ex)
        {
            Refuse(ex.Message);
            return;
        }

        if (change == DiskChange.Changed)
        {
            // The question is in this window's tab: the save goes on with its answer (see AnswerSaveOverChange), and a session save waits for it.
            Confirm.Choose(Ui, this, "Save", Confirm.FileQuestion(_opened.Path, "Overwrite it, reload it, or cancel?", ChangedOnDisk), ["Overwrite", "Reload", "Cancel"], AnswerSaveOverChange);
            return;
        }

        WriteSave();
    }

    // The answer to the question about a change on disk before a save. Overwrite writes the document; Reload discards the edits and reads the file
    // again (the reopen drops the continuation of the save); Cancel refuses the save. A session save that waits for the answer is completed here.
    private void AnswerSaveOverChange(int? choice)
    {
        if (_disposed)
        {
            return;
        }

        switch (choice)
        {
            case 0:
                WriteSave();
                break;
            case 1:
                Reopen(_document.Layout, Reloaded, _ =>
                {
                    CompleteSessionSave(false);
                    FlushSessionSave();
                });
                return;
            default:
                Refuse(SaveCancelled);
                break;
        }

        FlushSessionSave();
    }

    // Starts the save job of the document. A failure to start it refuses the save.
    private void WriteSave()
    {
        try
        {
            _job = _document.SaveAsync();
        }
        catch (FileChangedException)
        {
            Refuse(FileChanged);
            return;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Refuse(ex.Message);
            return;
        }

        _jobKind = JobKind.Save;
        ShowProgress(Saving);
    }

    /// <summary>The result of a background job, taken on the UI thread once the job has completed. Does nothing while the job runs.</summary>
    private void FinishJob()
    {
        if (_job is not { IsCompleted: true } job)
        {
            return;
        }

        JobKind kind = _jobKind;
        bool progress = _progress;
        _job = null;
        _jobKind = JobKind.None;
        _progress = false;
        switch (kind)
        {
            case JobKind.Save:
                FinishSave(job);
                break;
            case JobKind.Replace:
                // A replace's job is the task ReplaceAsync returned (StartReplace sets it), so its result type is known here.
                FinishReplace((Task<ReplaceResult>)job);
                break;
            case JobKind.Columns:
                FinishColumns(job);
                break;
            default:
                FinishConsolidation(job, progress);
                break;
        }
    }

    /// <summary>
    /// A save that completed: the layout (with the skip count of the saved file) is remembered, the cursor is kept for the rows of the saved file, and
    /// the message says it was saved. A failed save keeps the document unchanged and says why; the action after it is dropped.
    /// </summary>
    private void FinishSave(Task job)
    {
        if (job.IsFaulted || job.IsCanceled)
        {
            _afterSave = null;
            CompleteSessionSave(false);
            ShowMessage(job.IsFaulted ? job.Exception?.InnerException?.Message ?? Unreadable : SaveCancelled, error: job.IsFaulted);
            return;
        }

        int frozen = _pendingFrozen ?? _model.FrozenFileColumns;
        _savedFrozen = frozen;
        string? error = _layouts.Remember(_opened.Path, _document.Layout, frozen);
        _pendingCursor = (_model.Position.Row, _model.Map[_model.Position.Column]);
        ShowMessage(error ?? Saved, error: error is not null);

        // The first save of a new file creates it: the file is on disk from now on.
        _isNew = false;

        CompleteSessionSave(true);
        if (_afterSave is { } then)
        {
            _afterSave = null;
            then();
        }
    }

    /// <summary>The consolidation that completed: its errors are shown, and a note it leaves (memory or disk limits) is shown too.</summary>
    private void FinishConsolidation(Task job, bool progress)
    {
        if (job.IsFaulted)
        {
            ShowMessage(job.Exception?.InnerException?.Message ?? MakingRoom, error: true);
            return;
        }

        if (job.IsCanceled)
        {
            return;
        }

        if (progress)
        {
            ClearMessage();
        }

        if (_document.LastNote is { } note)
        {
            ShowMessage(note, error: false);
        }
    }

    /// <summary>
    /// Called after each change of the document: while the index is still reading the file, a waiting save shows its progress; once it is complete,
    /// a waiting save starts, or a waiting consolidation (when the overlay is still over its budget). A waiting save over an index that failed is dropped.
    /// </summary>
    private void StartWaiting()
    {
        if (_job is not null || _disposed)
        {
            return;
        }

        // A waiting replace starts when the index is complete, and is dropped (with its message) when the index failed.
        if (_replaceWaiting is { } waiting)
        {
            if (_document.Index.Failure is { } failure)
            {
                _replaceWaiting = null;
                ShowMessage(failure.Message, error: true);
                return;
            }

            if (!_document.Index.Complete)
            {
                ShowProgress(ReadingText());
                return;
            }

            _replaceWaiting = null;
            StartReplace(waiting);
            return;
        }

        // A waiting column command starts when the index is complete (see ContinueWaitingColumns in MainWindow.Columns.cs).
        if (_columnsWaiting is { } waitingColumns)
        {
            ContinueWaitingColumns(waitingColumns);
            return;
        }

        if (_savePending && _document.Index.Failure is not null)
        {
            Refuse(Unreadable);
            return;
        }

        if (!_document.Index.Complete)
        {
            if (_savePending)
            {
                ShowProgress(ReadingText());
            }

            return;
        }

        if (_savePending)
        {
            StartSave();
            return;
        }

        if (_consolidatePending)
        {
            // A dialog of the tab is open (a question about a save or a change on disk): the consolidation waits until the next change after it.
            if (DialogScope.Of(this)?.HasOpenDialog == true)
            {
                return;
            }

            _consolidatePending = false;
            if (_document.NeedsConsolidation)
            {
                StartConsolidation();
            }
        }
    }

    /// <summary>After an edit: when the overlay is over its budget, the document is consolidated, now or when the index completes.</summary>
    private void AfterEdit()
    {
        if (!_document.NeedsConsolidation)
        {
            return;
        }

        if (_document.Index.Complete)
        {
            StartConsolidation();
        }
        else
        {
            _consolidatePending = true;
        }
    }

    private void StartConsolidation()
    {
        _consolidatePending = false;
        try
        {
            _job = _document.ConsolidateAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or FileChangedException)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        _jobKind = JobKind.Consolidation;
        ShowProgress(MakingRoom);
    }

    // Esc while a save waits for the index: the save and what follows it are dropped.
    private void CancelPendingSave()
    {
        _savePending = false;
        _afterSave = null;
        CompleteSessionSave(false);
        ShowMessage(SaveCancelled, error: false);
        SessionChanged?.Invoke();
        FlushSessionSave();
    }

    // Drops the waiting save, the waiting replace, the waiting consolidation and the action after a save (a reopen of the document makes them meaningless).
    private void DropPendingWork()
    {
        _savePending = false;
        _afterSave = null;
        _consolidatePending = false;
        _replaceWaiting = null;
        _columnsWaiting = null;
    }

    // A save that does not start: it is no longer waiting, its continuation is dropped, and the reason is shown.
    private void Refuse(string message)
    {
        _savePending = false;
        _afterSave = null;
        CompleteSessionSave(false);
        ShowMessage(message, error: message != SaveCancelled);
    }

    // The progress text of a save waiting for the index.
    private string ReadingText() => FormattableString.Invariant($"Reading the file… {_document.Index.RowCount:N0} rows");

    // A message that stays until the next key or until the job completes (no timer): the progress of a job.
    private void ShowProgress(string text)
    {
        _cancelExpiry?.Invoke();
        _cancelExpiry = null;
        _progress = true;
        _message.ShowMessage(text, error: false);
    }
}
