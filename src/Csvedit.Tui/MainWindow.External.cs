using Csvedit.Core.Document;
using Shared.Core;
using Shared.Tui;

namespace Csvedit.Tui;

/// <summary>
/// The file on disk while the window runs: the one-second check of its stat (a clean document reloads, a dirty one asks Keep mine or Reload, a
/// deleted one asks Keep or Close), the new file that is not written until its first save, and the read-only state of a file that cannot be
/// written.
/// </summary>
/// <remarks>
/// <para>
/// <b>Deferred.</b> The check is skipped, not queued, while anything else has the user: a dialog or the picker is the top runnable, an inline or
/// multi-line editor is open, the document is busy, or a save or a replace waits for the index. The next tick checks again.
/// </para>
/// <para>
/// <b>Deleted.</b> A clean document reads its rows from the file, which is gone, so it cannot go on: only Close is offered, and it returns to
/// the picker. A dirty document has its own copy of the base, so Keep is offered too; Keep makes the next save write the file again.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>How often the file is checked for a change on disk.</summary>
    internal static readonly TimeSpan ExternalCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>The message of a refused edit or save of a file that cannot be written.</summary>
    internal const string ReadOnlyMessage = "The file is read-only.";

    /// <summary>The message of a reload of a clean document whose file changed on disk.</summary>
    internal const string ReloadedFromDisk = "Reloaded: the file changed on disk";

    /// <summary>The message of Keep mine: the edits stay, and the next save overwrites the file without asking.</summary>
    internal const string KeptMine = "Kept your changes; Ctrl+S overwrites the file";

    /// <summary>The message of Keep for a deleted file: the next save writes it again.</summary>
    internal const string KeptDeleted = "The file was deleted on disk";

    // The mark after the file name in the title bar, for a file that cannot be written.
    private const string ReadOnlyMark = " [read-only]";

    // Whether the file is a new file (not on disk yet): it is created by its first save, and the recent list records it then.
    private bool _isNew;

    // Whether the file cannot be written, so that the editing commands are refused.
    private bool _readOnly;

    // Whether the window checks the file on a timer (see the constructor), and the timer while it runs.
    private bool _watchDisk;
    private object? _externalTimer;

    /// <summary>True when the window closed because its file was deleted and the user chose Close: the host shows the picker.</summary>
    internal bool ReturnToPicker { get; private set; }

    /// <summary>Whether the window is at rest: it runs, is the top runnable (no dialog or picker is over it), and no editor, job or save waits.</summary>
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

    private bool IsIdle =>
        !_disposed
        && !Stopped
        && _field is null
        && _job is null
        && !_savePending
        && _replaceWaiting is null
        && !_document.IsBusy
        && (Host is null ? App?.TopRunnableView == this : _sessionActive && IsTopAncestor());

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
                if (!Reopen(_document.Layout, ReloadedFromDisk)) _declinedReload = DiskStamp();
                break;
            case DiskChange.Changed:
                AskChangedOnDisk();
                break;
            case DiskChange.Deleted:
                AskDeleted();
                break;
        }
    }

    // The question for a file changed on disk while the document is dirty: Keep mine is the default (and Esc), Reload discards the edits.
    private void AskChangedOnDisk()
    {
        int? choice = Confirm.Choose(Ui, "Changed on disk", $"{FileName} changed on disk.", "Keep mine", "Reload");
        if (choice == 1)
        {
            if (!Reopen(_document.Layout, ReloadedFromDisk)) _declinedReload = DiskStamp();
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

    // The question for a deleted file. A clean document's rows are read from the file, so only Close is offered: it returns to the picker. A dirty
    // one keeps its own copy: Keep (the default) lets the next save write the file again, and Close discards the edits.
    private void AskDeleted()
    {
        if (!_document.IsDirty)
        {
            Confirm.Choose(Ui, "Deleted", $"{FileName} was deleted.", "Close");
            CloseToPicker();
            return;
        }

        int? choice = Confirm.Choose(Ui, "Deleted", $"{FileName} was deleted. Close discards your unsaved changes.", "Keep", "Close");
        if (choice == 1)
        {
            CloseToPicker();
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

    // Closes the window, and asks the host to show the picker as at startup.
    private void CloseToPicker()
    {
        ReturnToPicker = true;
        Stop();
    }

    /// <summary>The timer runs while the window runs (and only when the window watches the disk): it starts with the window and stops with it.</summary>
    /// <inheritdoc/>
    protected override void OnIsRunningChanged(bool newIsRunning)
    {
        base.OnIsRunningChanged(newIsRunning);
        if (!_watchDisk || Host is not null)
        {
            return;
        }

        if (newIsRunning)
        {
            _externalTimer = App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
            return;
        }

        StopExternalTimer();
    }

    private bool OnExternalTick()
    {
        if (Stopped || _disposed)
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
