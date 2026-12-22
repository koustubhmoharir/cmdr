using Scratchpad.Core.Saving;
using Shared.Tui;

namespace Scratchpad.Tui;

/// <summary>
/// The questions about a file that was changed from outside, in the tab's dialog scope. Each is asked once by itself; after it
/// was dismissed, saving stays paused until Ctrl+S asks again.
/// </summary>
internal sealed partial class PadWindow
{
    internal const string ChangedTitle = "Changed on disk";
    internal const string DeletedTitle = "Deleted on disk";

    // True while a question is open.
    private bool _asking;

    // The pause that was asked about, so that it is not asked about again by itself.
    private PadPause _asked;

    // Whether a question is arranged for the next pass of the loop.
    private bool _due;

    private void NoteQuestion()
    {
        if (_saver.Pause == PadPause.None)
        {
            _asked = PadPause.None;
        }
        else if (_saver.Pause != _asked && !_asking && !_due && App is { } app)
        {
            // Not from inside the saver: the change can arrive while the tab is being left or closed.
            _due = true;
            app.AddTimeout(TimeSpan.Zero, () =>
            {
                _due = false;
                AskWhenDue();
                return false;
            });
        }
    }

    private void AskWhenDue()
    {
        if (_saver.Pause != PadPause.None && _saver.Pause != _asked && !_asking && IsIdle)
        {
            Ask(null);
        }
    }

    // Asks what to do about the pause. done receives whether the answer led to everything being written.
    private void Ask(Action<bool>? done)
    {
        if (_asking || _saver.Pause == PadPause.None)
        {
            done?.Invoke(false);
            return;
        }

        _asking = true;
        _asked = _saver.Pause;
        switch (_saver.Pause)
        {
            case PadPause.Changed:
                AskChanged(done);
                break;
            case PadPause.Deleted:
                AskDeleted(done);
                break;
            default:
                AskNotAScratchpad(done);
                break;
        }
    }

    private void AskChanged(Action<bool>? done)
    {
        // The reload is a step that can be undone, so what was typed comes back with it.
        string? warning = _saver.HasUnwritten ? "Reloading replaces your unsaved changes; Ctrl+Z brings them back." : null;
        Question(ChangedTitle, Confirm.FileQuestion(_saver.Path, "The file changed on disk. Keep your version or reload it?", warning),
            ["Keep mine", "Reload"], done, choice =>
            {
                if (choice == 0)
                {
                    KeepMine(done);
                }
                else
                {
                    _saver.Reload();
                    done?.Invoke(false);
                }
            });
    }

    private void AskDeleted(Action<bool>? done)
    {
        string? warning = _saver.HasUnwritten ? "Close discards your unsaved changes." : null;
        Question(DeletedTitle, Confirm.FileQuestion(_saver.Path, "The file was deleted or moved on disk. Keep it or close it?", warning),
            ["Keep", "Close"], done, choice =>
            {
                if (choice == 0)
                {
                    KeepMine(done);
                    return;
                }

                done?.Invoke(false);
                Leave(session => _host.Close(session));
            });
    }

    private void AskNotAScratchpad(Action<bool>? done)
    {
        bool unsaved = _saver.HasUnwritten;
        string reason = _saver.PauseError is { } error ? $"Line {error.Line}: {error.Message}" : "The file cannot be read as one.";
        string warning = unsaved
            ? "Opening it as AsciiDoc discards your unsaved changes. Keep mine overwrites the file."
            : "Keep mine overwrites the file.";

        // With unsaved changes the default keeps them; without, it shows what is in the file now.
        string[] choices = unsaved ? ["Keep mine", "Open as AsciiDoc"] : ["Open as AsciiDoc", "Keep mine"];
        var fields = new List<DialogField>(Confirm.FileQuestion(_saver.Path, "The file changed on disk and is no longer a scratchpad.", warning));
        fields.Insert(1, new("Reason", reason));
        Question(ChangedTitle, fields, choices, done, choice =>
        {
            if (choices[choice] == "Keep mine")
            {
                KeepMine(done);
                return;
            }

            done?.Invoke(false);
            Leave(session =>
            {
                if (_host is IEditorHostReopen reopen)
                {
                    reopen.Reopen(session, "adoc");
                }
                else
                {
                    _host.Close(session);
                    _host.Navigate(_saver.Path, null);
                }
            });
        });
    }

    private void Question(string title, IReadOnlyList<DialogField> fields, string[] choices, Action<bool>? done, Action<int> answered) =>
        Confirm.Choose(Ui, this, title, fields, choices, choice =>
        {
            _asking = false;
            if (choice is { } chosen)
            {
                answered(chosen);
                return;
            }

            // Dismissed: the message line says how to go on.
            ShowMessageLine();
            done?.Invoke(false);
        });

    private void KeepMine(Action<bool>? done)
    {
        _saver.KeepMine(_editor.Pad);
        if (done is not null)
        {
            _saver.Flush(done);
        }
    }

    // Lets the host close the tab on an answer that said what is dropped. A host that does not close it keeps the tab dirty.
    private void Leave(Action<IEditorSession> close)
    {
        if (Session is not { } session)
        {
            return;
        }

        Leaving = true;
        try
        {
            close(session);
        }
        finally
        {
            Leaving = false;
        }
    }
}
