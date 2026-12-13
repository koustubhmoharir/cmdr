using Cmdr.Core.Session;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cmdr.Tui;

/// <summary>
/// The quit sequence of the main window: unsaved changes first, then running commands. Each step is a modal dialog; the
/// waiting for processes to exit polls with a timer, so the UI keeps running. Returns true when the application may exit.
/// Backing out at any step leaves the commands and the pending starts as they were: only a committed quit (the stop or kill
/// that the flow itself triggers) calls <c>onStopping</c>.
/// </summary>
internal sealed class QuitFlow
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IApplication _app;
    private readonly Session _session;
    private readonly string _title;
    private readonly Func<bool> _save;
    private readonly Action _onStopping;
    private readonly Func<string, string, string[], int?> _choose;
    private readonly string? _namedFile;

    /// <param name="app">The application, for the waiting dialog and the timer.</param>
    /// <param name="session">The session being quit.</param>
    /// <param name="title">The title of every dialog of the flow: "Quit", or "Open" when the flow runs before the picker.</param>
    /// <param name="save">Saves the session, showing any error. Returns false when the save failed.</param>
    /// <param name="onStopping">
    /// Called just before the quit stops the commands: cancels anything that would start more. Not called when the user backs out.
    /// </param>
    /// <param name="choose">Shows a question (title, message, buttons) and returns the index of the button, or null when cancelled.</param>
    /// <param name="namedFile">
    /// The file name the question about running commands names first, for a session that a host shows among others; null for none.
    /// </param>
    public QuitFlow(
        IApplication app,
        Session session,
        string title,
        Func<bool> save,
        Action onStopping,
        Func<string, string, string[], int?> choose,
        string? namedFile = null)
    {
        _app = app;
        _session = session;
        _title = title;
        _save = save;
        _onStopping = onStopping;
        _choose = choose;
        _namedFile = namedFile;
    }

    /// <summary>What the user chose about the running commands (see <see cref="AskAboutRunning"/>).</summary>
    internal enum RunningChoice
    {
        /// <summary>Stop the commands and wait for them to exit.</summary>
        Stop,

        /// <summary>Kill the commands and wait for them to exit.</summary>
        Kill,

        /// <summary>Keep the commands running and do not quit.</summary>
        Cancel,
    }

    /// <summary>
    /// Runs the quit steps. Returns false when the user cancelled or a save failed. <c>onStopping</c> runs before each stop or kill
    /// that the flow starts, so a quit that is cancelled at the waiting dialog has already cancelled the pending starts.
    /// </summary>
    public bool Run()
    {
        if (_session.IsDirty && !ResolveUnsaved())
        {
            return false;
        }

        return FinishRunning(AskAboutRunning());
    }

    /// <summary>
    /// Asks about the running commands, with the choices "Stop and wait", "Force kill" and "Cancel" (Esc too). Shows nothing and returns null when
    /// no command is active. Nothing is stopped here: <see cref="FinishRunning"/> carries the choice out.
    /// </summary>
    public RunningChoice? AskAboutRunning()
    {
        int active = _session.ActiveEntries.Count;
        if (active == 0)
        {
            return null;
        }

        string subject = _namedFile is null ? string.Empty : _namedFile + ": ";
        int? choice = _choose(_title, $"{subject}{active} command(s) are running or have leftover processes.", ["_Stop and wait", "_Force kill", "_Cancel"]);
        return choice switch
        {
            0 => RunningChoice.Stop,
            1 => RunningChoice.Kill,
            _ => RunningChoice.Cancel,
        };
    }

    /// <summary>
    /// Carries out the answer of <see cref="AskAboutRunning"/>: <see cref="RunningChoice.Stop"/> stops the commands and waits, <see cref="RunningChoice.Kill"/>
    /// kills them and waits, and <see cref="RunningChoice.Cancel"/> stops nothing and returns false. <c>onStopping</c> runs before a stop or kill.
    /// Null means nothing was active when asked. A command that started since is asked about now, so that it is not stopped unseen; with
    /// nothing active, the pending starts are cancelled and the quit goes on.
    /// </summary>
    public bool FinishRunning(RunningChoice? choice)
    {
        choice ??= AskAboutRunning();
        switch (choice)
        {
            case RunningChoice.Stop:
                _onStopping();
                _session.StopAll();
                return WaitForProcesses();
            case RunningChoice.Kill:
                _onStopping();
                _session.ForceKillAll();
                return WaitForProcesses();
            case RunningChoice.Cancel:
                return false;
            default:
                // Nothing is running, but a pending restart or a sequence between steps could still start something.
                _onStopping();
                _session.StopAll();
                return true;
        }
    }

    /// <summary>Save, discard or cancel. Returns true when the quit may continue.</summary>
    private bool ResolveUnsaved()
    {
        string file = Path.GetFileName(_session.ConfigPath);
        int? choice = _choose(_title, $"Save changes to {file}?", ["_Save", "_Discard", "_Cancel"]);
        return choice switch
        {
            0 => _save(),
            1 => true,
            _ => false,
        };
    }

    /// <summary>
    /// Shows the waiting dialog until no command is active (returns true) or the user cancels (returns false). Processes
    /// keep stopping after a cancel.
    /// </summary>
    private bool WaitForProcesses()
    {
        using var dialog = new WaitDialog(_app, _title, _session.ActiveEntries.Count, _session.ForceKillAll);

        object? timer = _app.AddTimeout(PollInterval, () =>
        {
            int remaining = _session.ActiveEntries.Count;
            dialog.SetRemaining(remaining);
            if (remaining == 0)
            {
                dialog.Finish();
                return false;
            }

            return true;
        });

        try
        {
            _app.Run(dialog);
        }
        finally
        {
            if (timer is not null)
            {
                _app.RemoveTimeout(timer);
            }
        }

        return dialog.Finished;
    }

    /// <summary>
    /// The waiting dialog. Shows the number of active commands; "Force kill" kills them and keeps waiting; "Cancel" or Esc
    /// closes it. The dialog stops itself through <see cref="Finish"/> when nothing is active.
    /// </summary>
    private sealed class WaitDialog : Dialog<bool>
    {
        private readonly IApplication _app;
        private readonly Action _forceKill;
        private readonly Label _text;

        public WaitDialog(IApplication app, string title, int remaining, Action forceKill)
        {
            _app = app;
            _forceKill = forceKill;
            Title = title;
            Width = 56;
            Height = 6;

            _text = new Label { X = 1, Y = 0, Width = 52, Height = 2 };
            Add(_text);
            SetRemaining(remaining);

            var force = new Button { Text = "_Force kill" };
            force.Accepting += (_, e) =>
            {
                // Keep the dialog open: the processes are being killed and the timer closes it when they are gone.
                e.Handled = true;
                _forceKill();
            };
            AddButton(force);
            AddButton(new Button { Text = "_Cancel", IsDefault = true });
        }

        /// <summary>True when the dialog closed because no command remained active.</summary>
        public bool Finished { get; private set; }

        public void SetRemaining(int remaining)
        {
            _text.Text = $"Stopping {remaining} command(s)…";
        }

        /// <summary>Closes the dialog as finished. Call on the UI thread.</summary>
        public void Finish()
        {
            Finished = true;
            Result = true;
            _app.RequestStop(this);
        }
    }
}
