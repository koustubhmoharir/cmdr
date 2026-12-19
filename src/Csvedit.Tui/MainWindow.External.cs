using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui;

namespace Csvedit.Tui;

/// <summary>
/// The file on disk while the window runs: the one-second check of its stat (a clean document reloads, a dirty one asks Keep mine or Reload, a
/// deleted one asks Keep or Close), the new file that is not written until its first save, and the read-only state of a file that cannot be
/// written, which the check lifts when the file can be written again (a program that held it, Excel say, has closed it).
/// </summary>
/// <remarks>
/// <para>
/// <b>Deferred.</b> The check is skipped, not queued, while anything else has the user: a dialog is over the window or its tab is not the one shown,
/// an inline or multi-line editor is open, the document is busy, or a save or a replace waits for the index. The next tick checks again.
/// </para>
/// <para>
/// <b>Deleted.</b> A clean document reads its rows from the file, which is gone, so it cannot go on: only Close is offered, and it closes the tab.
/// A dirty document has its own copy of the base, so Keep is offered too; Keep makes the next save write the file again.
/// </para>
/// <para>
/// <b>Read-only.</b> A file that cannot be written is checked again on each tick, after the disk check, and it becomes writable when it can be
/// opened for writing (the message says so, and the mark goes). A writable file is not checked: each check opens the file for writing for an
/// instant, and another program that opens the file at that moment (Excel, say) would then fall back to read-only itself. A reload checks the
/// write access anyway (see <c>OpenDocument</c>), so the read-only check runs only when nothing else happened.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>How often the file is checked for a change on disk.</summary>
    internal static readonly TimeSpan ExternalCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>The message of a refused edit or save of a file that cannot be written.</summary>
    internal const string ReadOnlyMessage = "The file is read-only.";

    /// <summary>The message of a read-only file that can be written again: the editing commands work, and the read-only mark goes.</summary>
    internal const string WritableAgainMessage = "The file can be written again";

    /// <summary>The message of a reload of a clean document whose file changed on disk.</summary>
    internal const string ReloadedFromDisk = "Reloaded: the file changed on disk";

    /// <summary>The message of Keep mine: the edits stay, and the next save overwrites the file without asking.</summary>
    internal const string KeptMine = "Kept your changes; Ctrl+S overwrites the file";

    /// <summary>The message of Keep for a deleted file: the next save writes it again.</summary>
    internal const string KeptDeleted = "The file was deleted on disk";

    // The mark that the message line shows before the position, for a file that cannot be written.
    private const string ReadOnlyMark = " [read-only]";

    // Whether the file is a new file (not on disk yet): it is created by its first save.
    private bool _isNew;

    // Whether the file cannot be written, so that the editing commands are refused.
    private bool _readOnly;

    // Whether the window checks the file on a timer (see the constructor), and the timer while it runs.
    private bool _watchDisk;
    private object? _externalTimer;

    // Whether the window's tab is the one shown (see ActivateSession and DeactivateSession).
    private bool _sessionActive;
    private (long Length, DateTime Modified)? _declinedReload;
    private (long Length, DateTime Modified)? DiskStamp()
    {
        try { var info = new FileInfo(_opened.Path); return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null; }
        catch (IOException) { return null; }
    }
    private bool IsTopAncestor()
    {
        Terminal.Gui.ViewBase.View top = this;
        while (top.SuperView is { } parent) top = parent;
        return App?.TopRunnableView == top;
    }
    internal void ActivateSession() { _sessionActive = true; if (_watchDisk && _externalTimer is null) _externalTimer = App?.AddTimeout(ExternalCheckInterval, OnExternalTick); CheckExternalChange(); }
    internal void DeactivateSession() { _sessionActive = false; StopExternalTimer(); }

    // A question of the window's tab that is open (see DialogScope) is over the content: the check waits for its answer.
    private bool IsIdle =>
        !_disposed
        && _field is null
        && _job is null
        && !_savePending
        && _replaceWaiting is null
        && !_document.IsBusy
        && _sessionActive
        && IsTopAncestor()
        && DialogScope.Of(this)?.HasOpenDialog != true;

    /// <summary>
    /// Checks the file for a change on disk, as the timer does, and acts on it: a clean document is reloaded, a dirty one is asked about, and a
    /// deleted file is asked about. A failed read of the file (see <see cref="CsvDocument.ReadFailed"/>) counts as a change even when the stat
    /// is the same. Skipped (not queued) while the window is not idle (see the class remarks).
    /// </summary>
    internal void CheckExternalChange()
    {
        if (!IsIdle)
        {
            return;
        }

        if (_declinedReload is { } declined && DiskStamp() == declined) return;
        _declinedReload = null;
        DiskChange change;
        try
        {
            change = _document.CheckDisk();
        }
        catch (IOException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        // A read of the file failed (its rows are malformed placeholders): the file changed, even when its stat does not show it now.
        if (change == DiskChange.Unchanged && _document.ReadFailed)
        {
            change = DiskChange.Changed;
        }

        switch (change)
        {
            case DiskChange.Changed when !_document.IsDirty:
                Reopen(_document.Layout, ReloadedFromDisk, reopened =>
                {
                    if (!reopened) _declinedReload = DiskStamp();
                });
                break;
            case DiskChange.Changed:
                AskChangedOnDisk();
                break;
            case DiskChange.Deleted:
                AskDeleted();
                break;
            case DiskChange.Unchanged when _readOnly && !_isNew:
                CheckWritableAgain();
                break;
        }
    }

    // Whether a read-only file can be written now: when it can, the read-only state goes and the message line says so. The check is made only
    // while the file is read-only (see the class remarks), so a writable file is not opened for writing on each tick.
    private void CheckWritableAgain()
    {
        if (!CanWrite(_opened.Path))
        {
            return;
        }

        _readOnly = false;
        RefreshBars();
        ShowMessage(WritableAgainMessage, error: false);
    }

    // The question for a file changed on disk while the document is dirty, in the window's tab: Keep mine is the default (and Esc), Reload discards
    // the edits. The answer is taken when the question closes.
    private void AskChangedOnDisk()
    {
        Confirm.Choose(Ui, this, "Changed on disk", Confirm.FileQuestion(_opened.Path, "The file changed on disk. Reload it or keep your changes?", "Reloading discards your unsaved changes."), ["Keep mine", "Reload"], AnswerChangedOnDisk);
    }

    private void AnswerChangedOnDisk(int? choice)
    {
        if (_disposed)
        {
            return;
        }

        if (choice == 1)
        {
            Reopen(_document.Layout, ReloadedFromDisk, reopened =>
            {
                if (!reopened) _declinedReload = DiskStamp();
            });
            return;
        }

        try
        {
            _document.AcceptDiskState();
        }
        catch (IOException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        ShowMessage(KeptMine, error: false);
    }

    // The question for a deleted file, in the window's tab. A clean document's rows are read from the file, so only Close is offered: it closes the
    // tab. A dirty one keeps its own copy: Keep (the default) lets the next save write the file again, and Close discards the edits.
    private void AskDeleted()
    {
        if (!_document.IsDirty)
        {
            Confirm.Choose(Ui, this, "Deleted", Confirm.FileQuestion(_opened.Path, "The file was deleted. Close it?"), ["Close"], _ => CloseTab());
            return;
        }

        Confirm.Choose(Ui, this, "Deleted", Confirm.FileQuestion(_opened.Path, "The file was deleted. Keep it or close it?", "Close discards your unsaved changes."), ["Keep", "Close"], AnswerDeleted);
    }

    private void AnswerDeleted(int? choice)
    {
        if (_disposed)
        {
            return;
        }

        if (choice == 1)
        {
            CloseTab();
            return;
        }

        try
        {
            _document.AcceptDiskState();
        }
        catch (IOException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        ShowMessage(KeptDeleted, error: false);
    }

    private bool OnExternalTick()
    {
        if (_disposed)
        {
            return false;
        }

        CheckExternalChange();
        return true;
    }

    private void StopExternalTimer()
    {
        if (_externalTimer is not null)
        {
            App?.RemoveTimeout(_externalTimer);
            _externalTimer = null;
        }
    }

    // Whether the file can be opened for writing. Nothing is written: the file is opened and closed again, with no truncation. A file that cannot
    // be opened so is read-only.
    private static bool CanWrite(string path)
    {
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
