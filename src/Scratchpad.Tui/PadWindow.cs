using Mdedit.Core;
using Mdedit.Tui;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Core.Saving;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Scratchpad.Tui;

/// <summary>
/// The window of one scratchpad: the canvas, the message line and the key hints. Every change of the pad goes to the saver.
/// </summary>
/// <remarks>
/// This part has the state and the session's work; the others have the keys (<c>PadWindow.Keys.cs</c>), the mouse
/// (<c>PadWindow.Mouse.cs</c>), the palette and the
/// dialogs (<c>PadWindow.Commands.cs</c>) and the questions about the file (<c>PadWindow.Questions.cs</c>).
/// </remarks>
internal sealed partial class PadWindow : Window, ISearchHost
{
    /// <summary>How often the file is checked for a change from outside while the tab is shown.</summary>
    internal static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    private readonly PadSaver _saver;
    private readonly PadEditor _editor;
    private readonly IEditorHost _host;
    private readonly PadView _view;
    private readonly DocumentSearch _search;
    private readonly MessageLine _message = new() { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
    private readonly HintsLine _hints = new() { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };

    // A message about the last key, which the next key removes; a problem of saving stays behind it.
    private (string Text, bool Error)? _transient;
    private bool _active;
    private object? _checkTimer;
    private bool _dirty;

    public PadWindow(PadSaver saver, Pad pad, IEditorHost host, IIncludeSource? includes)
    {
        _saver = saver;
        _host = host;
        _editor = new PadEditor(pad, TextMateColorizer.Shared, includes);

        // The cursor starts on the first block in Tab order.
        if (pad.Blocks.OrderBy(block => block.Y).ThenBy(block => block.X).FirstOrDefault() is { } first)
        {
            _editor.GoTo(first.Id);
        }

        BorderStyle = LineStyle.None;
        _view = new PadView(_editor) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2), Keys = HandleKey, Pointer = HandleMouse };
        _view.TextPasted += text => PasteText(text);

        // The search bar sits above the canvas, and is shown with the canvas one row shorter (see ShowSearchBar).
        _search = new DocumentSearch(this, new PadSearchTarget(_editor));
        _search.Bar.PassThroughKeys.Add(FindKey);
        _search.Bar.PassThroughKeys.Add(ReplaceKey);
        _search.Bar.EscapeCloses = true;
        _search.Bar.X = 0;
        _search.Bar.Y = 0;
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;
        _hints.Follow(_search.Bar);
        Add(_view, _search.Bar, _message, _hints);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        _editor.Changed += OnEdited;
        _saver.StateChanged += OnSaving;
        _saver.TookOver += TakeOver;
        _saver.CheckFailed += OnCheckFailed;
        _dirty = _saver.IsDirty;
        ShowHints();
        ShowMessageLine();
        _view.SetFocus();
    }

    /// <summary>The session of the tab that shows the window.</summary>
    internal IEditorSession? Session { get; set; }

    /// <summary>Raised when the pad or the dirty mark changed.</summary>
    internal event Action? SessionChanged;

    internal long Revision { get; private set; }

    /// <summary>
    /// True while the host closes the tab on an answer that said what is dropped, so that it does not ask again.
    /// </summary>
    internal bool Leaving { get; private set; }

    /// <summary>The longest time that leaving the tab waits for a write.</summary>
    internal TimeSpan LeaveLimit { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Writes a raw sequence to the terminal; a test replaces it.</summary>
    internal Action<string> WriteRaw { get; set; }

    internal PadEditor Editor => _editor;
    internal PadView Canvas => _view;
    internal PadSaver Saver => _saver;
    internal string? Message => _transient?.Text ?? Problem;

    private IApplication Ui => _host.App;

    internal void PrepareLeave()
    {
        CloseCaption(commit: true, refocus: false);
        _saver.Wait(LeaveLimit);
    }

    internal void ActivateSession()
    {
        _active = true;
        _checkTimer ??= App?.AddTimeout(CheckInterval, () =>
        {
            Tick();
            return true;
        });
        Tick();
    }

    internal void DeactivateSession()
    {
        CloseCaption(commit: true, refocus: false);
        _active = false;
        StopTimer();
    }

    /// <summary>The check of each second: of the file, and for a question that waits to be asked.</summary>
    internal void Tick()
    {
        if (!IsIdle)
        {
            return;
        }

        _saver.Check();
        AskWhenDue();
    }

    internal void SaveSession(Action<bool> completed)
    {
        CommitCaption();
        if (_saver.Pause != PadPause.None)
        {
            Ask(completed);
            return;
        }

        _editor.NormalizeText();
        _saver.Flush(completed);
    }

    internal Action CapturePosition()
    {
        PadCursor cursor = _editor.Cursor;
        PadPoint cell = _editor.Layout.CursorCell;
        PadPoint origin = _view.Origin;
        return () =>
        {
            _editor.MoveTo(cursor, cell);
            _view.Origin = origin;
            _view.Follow();
        };
    }

    /// <summary>Stops listening to the saver and the timer, before both are ended.</summary>
    internal void Detach()
    {
        StopTimer();
        _saver.StateChanged -= OnSaving;
        _saver.TookOver -= TakeOver;
        _saver.CheckFailed -= OnCheckFailed;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopTimer();
        }

        base.Dispose(disposing);
    }

    private void StopTimer()
    {
        if (_checkTimer is not null)
        {
            App?.RemoveTimeout(_checkTimer);
            _checkTimer = null;
        }
    }

    // The tab is shown and nothing else has the user: no dialog or menu is open over it.
    private bool IsIdle
    {
        get
        {
            if (!_active || _caption is not null || DialogScope.Of(this)?.HasOpenDialog == true)
            {
                return false;
            }

            for (View? view = this; view is not null; view = view.SuperView)
            {
                if (view == App?.TopRunnableView)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private void OnEdited(bool padChanged)
    {
        if (padChanged)
        {
            Revision++;
            _saver.Changed(_editor.Pad);
            if (_search.IsOpen)
            {
                // The matches are those of the text as it is now, and the active one is dropped.
                _search.Refresh();
            }
        }

        ShowHints();
        ShowMessageLine();
        if (_byMouse)
        {
            // The place under the pointer stays there.
            _view.Show();
        }
        else
        {
            _view.Follow();
        }

        if (padChanged)
        {
            SessionChanged?.Invoke();
        }
    }

    // The file was changed from outside with nothing waiting to be written, or the user chose to reload it.
    private void TakeOver(Pad pad)
    {
        if (_editor.Replace(pad))
        {
            ShowMessage("Reloaded: the file changed on disk", error: false);
        }
    }

    private void OnSaving()
    {
        ShowMessageLine();
        if (_saver.IsDirty != _dirty)
        {
            _dirty = _saver.IsDirty;
            SessionChanged?.Invoke();
        }

        NoteQuestion();
    }

    private void OnCheckFailed(string reason) => ShowMessage(reason, error: true);

    // What keeps the changes from the file, or null. Saving that works says nothing.
    private string? Problem => _saver.Pause switch
    {
        PadPause.Changed => "Saving is paused: the file changed on disk. ^S asks again.",
        PadPause.Deleted => "Saving is paused: the file was deleted on disk. ^S asks again.",
        PadPause.NotAScratchpad => "Saving is paused: the file is no longer a scratchpad. ^S asks again.",
        _ => _saver.Failure is { } reason ? $"Not saved: {reason}" : null,
    };

    private void ShowHints() => _hints.Show(
        _caption is null ? ScratchpadHints.For(_editor.Cursor, _editor.CanFitEdge) : ScratchpadHints.CaptionField,
        ScratchpadHints.Right);

    private void ShowMessage(string text, bool error)
    {
        _transient = (text, error);
        ShowMessageLine();
    }

    private void ClearMessage()
    {
        if (_transient is not null)
        {
            _transient = null;
            ShowMessageLine();
        }
    }

    private void ShowMessageLine()
    {
        if (_transient is { } transient)
        {
            _message.ShowMessage(transient.Text, transient.Error);
        }
        else if (Problem is { } problem)
        {
            _message.ShowMessage(problem, error: true);
        }
        else if (_editor.CaretLink() is { } link)
        {
            _message.ShowMessage(MainWindow.LinkArrow + link, false);
        }
        else
        {
            string indicator = _editor.IsSource ? "Source" : _editor.TypingIndicator;
            if (indicator.Length == 0) _message.ClearMessage();
            else _message.ShowMessage(indicator, false);
        }
    }
}
