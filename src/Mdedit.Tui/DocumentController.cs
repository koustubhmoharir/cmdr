using System.Runtime.ExceptionServices;
using Shared.Core;

namespace Mdedit.Tui;

/// <summary>
/// The file decisions of the viewer and the editor, with no UI types: the save over a file that changed on disk, the unsaved-changes flow of a
/// quit or a switch, and the check for a change on disk. The window shows the questions and does the buffer's work; the answers come in as
/// delegates, so the flows are tested without dialogs. The default answer of each question is the action the user started, and the window sets it.
/// </summary>
/// <remarks>
/// <b>Dirty.</b> The document is dirty when its text differs from the text the file was last read or written with, and also while the file is not on
/// disk: a new file is dirty until its first save, as a document kept after its file was deleted is. The window passes the buffer's text in.
/// </remarks>
internal sealed class DocumentController
{
    /// <summary>Creates the controller of a file.</summary>
    /// <param name="file">The file, opened or new.</param>
    /// <exception cref="ArgumentNullException">The file is <c>null</c>.</exception>
    public DocumentController(TextFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = file;
    }

    /// <summary>The file this controller decides for.</summary>
    public TextFile File { get; }

    /// <summary>
    /// True when the file is not on disk, or when <paramref name="text"/> differs from the text the file was last read or written with.
    /// </summary>
    /// <param name="text">The document's current text.</param>
    public bool IsDirty(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return !File.Exists || text != File.Text.Text;
    }

    /// <summary>
    /// Saves the text, after checking for a change on disk. When the file changed since it was read or last written, the user chooses:
    /// Overwrite writes the text over it; Reload reads the file again (the window then replaces the text with the file's, as an undo step);
    /// Cancel does nothing.
    /// </summary>
    /// <param name="text">The document's current text, which is written with the file's encoding and line breaks.</param>
    /// <param name="askExternalChange">
    /// Asks Overwrite, Reload or Cancel, and calls the answer it is given with the choice. Only called when the file changed on disk. The
    /// question may be answered later, in a dialog of the tab.
    /// </param>
    /// <param name="done">
    /// Receives how the save ended, exactly once: at once, or after the answer. A failure has its error, and the file is unchanged. When a file
    /// operation throws an exception that is not a <see cref="TextFileException"/>, <paramref name="done"/> receives a failure with its message,
    /// and then the exception propagates.
    /// </param>
    public void SaveFlow(string text, Action<Action<ExternalChangeChoice>> askExternalChange, Action<SaveResult> done)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(askExternalChange);
        ArgumentNullException.ThrowIfNull(done);

        bool changed;
        try
        {
            changed = File.ChangedOnDisk();
        }
        catch (Exception ex)
        {
            Fail(done, SaveFailure, ex);
            return;
        }

        if (!changed)
        {
            Write(text, done);
            return;
        }

        askExternalChange(choice => AnswerSave(text, choice, done));
    }

    // The save after the answer about a change on disk: Cancel does nothing, Reload reads the file again, and Overwrite writes the text.
    private void AnswerSave(string text, ExternalChangeChoice choice, Action<SaveResult> done)
    {
        switch (choice)
        {
            case ExternalChangeChoice.Cancel:
                done(new SaveResult(SaveOutcome.Cancelled, null));
                return;

            case ExternalChangeChoice.Reload:
                try
                {
                    File.Reload();
                }
                catch (Exception ex)
                {
                    Fail(done, SaveFailure, ex);
                    return;
                }

                done(new SaveResult(SaveOutcome.Reloaded, null));
                return;

            default:
                Write(text, done);
                return;
        }
    }

    private void Write(string text, Action<SaveResult> done)
    {
        try
        {
            File.Save(File.Text.WithText(text));
        }
        catch (Exception ex)
        {
            Fail(done, SaveFailure, ex);
            return;
        }

        done(new SaveResult(SaveOutcome.Saved, null));
    }

    /// <summary>
    /// Checks the file for a change on disk, as the window's timer does. A change to a document with no unsaved edits reloads without asking.
    /// A change to a dirty document asks <paramref name="askReloadOverMine"/>: Reload reads the file again, and Keep mine leaves the document as it
    /// is and accepts the disk's content, so that the next save does not ask again. A deleted file asks <paramref name="askKeepDeleted"/>: Keep
    /// makes the document an unsaved new file, and Close changes nothing here (the window closes the document). A failed read is reported by
    /// <see cref="TextFile.PollDisk"/> once for each state of the file.
    /// </summary>
    /// <param name="isDirty">Whether the document has unsaved edits. Only called when the file changed.</param>
    /// <param name="askReloadOverMine">
    /// Asks Reload (true) or Keep mine (false), by calling the answer it is given. Its default button is Keep mine. May be answered later.
    /// </param>
    /// <param name="askKeepDeleted">
    /// Asks Keep (true) or Close (false), by calling the answer it is given. Its default button is Keep. May be answered later.
    /// </param>
    /// <param name="done">
    /// Receives the result, exactly once: at once, or after the answer. An exception that is not a <see cref="TextFileException"/> is given to
    /// <paramref name="done"/> as a failure, and then propagates.
    /// </param>
    public void CheckExternal(Func<bool> isDirty, Action<Action<bool>> askReloadOverMine, Action<Action<bool>> askKeepDeleted, Action<ExternalResult> done)
    {
        ArgumentNullException.ThrowIfNull(isDirty);
        ArgumentNullException.ThrowIfNull(askReloadOverMine);
        ArgumentNullException.ThrowIfNull(askKeepDeleted);
        ArgumentNullException.ThrowIfNull(done);

        DiskChange change;
        try
        {
            change = File.PollDisk();
        }
        catch (Exception ex)
        {
            Fail(done, ExternalFailure, ex);
            return;
        }

        switch (change)
        {
            case DiskChange.Deleted:
                askKeepDeleted(keep => AnswerDeleted(keep, done));
                return;

            case DiskChange.Changed:
                if (!isDirty())
                {
                    Reload(done);
                    return;
                }

                askReloadOverMine(reload => AnswerChanged(reload, done));
                return;

            default:
                done(new ExternalResult(ExternalOutcome.None, null));
                return;
        }
    }

    // The answer about a deleted file: Keep makes the document an unsaved new file, and Close changes nothing here.
    private void AnswerDeleted(bool keep, Action<ExternalResult> done)
    {
        if (!keep)
        {
            done(new ExternalResult(ExternalOutcome.Close, null));
            return;
        }

        try
        {
            File.MarkMissing();
        }
        catch (Exception ex)
        {
            Fail(done, ExternalFailure, ex);
            return;
        }

        done(new ExternalResult(ExternalOutcome.KeptDeleted, null));
    }

    // The answer about a changed file that the document has edits to: Reload reads the file again, and Keep mine accepts the disk's content.
    private void AnswerChanged(bool reload, Action<ExternalResult> done)
    {
        if (reload)
        {
            Reload(done);
            return;
        }

        KeepMine(done);
    }

    private void KeepMine(Action<ExternalResult> done)
    {
        try
        {
            File.AcceptDiskState();
        }
        catch (Exception ex)
        {
            Fail(done, ExternalFailure, ex);
            return;
        }

        done(new ExternalResult(ExternalOutcome.KeptMine, null));
    }

    private void Reload(Action<ExternalResult> done)
    {
        try
        {
            File.Reload();
        }
        catch (Exception ex)
        {
            Fail(done, ExternalFailure, ex);
            return;
        }

        done(new ExternalResult(ExternalOutcome.Reloaded, null));
    }

    private static SaveResult SaveFailure(string message) => new(SaveOutcome.Failed, message);

    private static ExternalResult ExternalFailure(string message) => new(ExternalOutcome.Failed, message);

    // Gives done the failure of a file operation, once. A TextFileException is the failure, and the operation's caller goes on. Any other exception
    // is given to done as a failure as well, and then propagates, as it did when the operation ran synchronously.
    private static void Fail<TResult>(Action<TResult> done, Func<string, TResult> failure, Exception ex)
    {
        done(failure(ex.Message));
        if (ex is not TextFileException)
        {
            ExceptionDispatchInfo.Throw(ex);
        }
    }
}
