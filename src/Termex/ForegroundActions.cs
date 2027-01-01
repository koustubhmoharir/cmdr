using System.Diagnostics;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// Opens a shell or runs a command: beside termex when it is in zellij or Windows Terminal (see <see cref="TerminalHost"/>), and else while the
/// application temporarily releases its terminal. The questions before it and its error boxes are shown over the tab the action is for (the browser or
/// the shown document), and the program starts only once the question has been answered and its dialog closed.
/// </summary>
internal sealed class ForegroundActions(IApplication app, Workspace workspace)
{
    private bool _running;

    // Set while a question of an action is open. Another request waits: it would otherwise open a second question over the same tab.
    private bool _asking;

    // Set while a launcher is under way, off the UI thread. Another request waits for it to say what came of it.
    private bool _launching;

    /// <summary>Whether a launcher is under way, which tests wait for.</summary>
    internal bool Launching => _launching;

    /// <summary>Where programs start, and what starts them.</summary>
    internal required TerminalHost Host { get; init; }

    /// <summary>Confirms opening a shell: the detail, and the callback that receives whether to open it. Replaced by tests; null asks in the tab.</summary>
    internal Action<string, Action<bool>>? ConfirmShell { get; set; }
    internal Action<string>? ReportError { get; set; }
    internal Func<IDisposable>? ReleaseTerminal { get; set; }

    /// <summary>Runs a terminal action for the tab of <paramref name="from"/>: the browser, or the shown document. Its question is asked first.</summary>
    /// <param name="action">What to start.</param>
    /// <param name="directory">The working folder.</param>
    /// <param name="from">The view of the tab.</param>
    /// <param name="file">The file that Run command starts with in its field, or null.</param>
    internal void Request(TerminalAction action, string directory, View? from, string? file = null)
    {
        if (_running || _asking || _launching) return;
        LaunchTarget target = Host.Target();

        // A program beside termex leaves the documents as they are, so they matter only when the terminal is handed over.
        if (target == LaunchTarget.CurrentTerminal ? !Ready(directory, from) : !Exists(directory, from)) return;
        HostShell shell = Host.Shell();
        bool dirty = workspace.Sessions.Any(s => s.IsDirty);
        string detail = Detail(directory, dirty);
        if (action == TerminalAction.RunCommand)
        {
            _asking = true;
            AskCommand(shell, detail, RunField.For(shell.Kind, directory, file), from, command =>
            {
                _asking = false;
                if (string.IsNullOrWhiteSpace(command)) return;
                if (target == LaunchTarget.CurrentTerminal) Start(action, directory, command, shell, from);
                else Launch(target, action, directory, command, shell, from);
            });
        }
        else if (action == TerminalAction.OpenShell)
        {
            if (target == LaunchTarget.CurrentTerminal) AskToOpenShell(directory, detail, shell, from);
            else Launch(target, action, directory, null, shell, from);
        }
    }

    private void AskToOpenShell(string directory, string detail, HostShell shell, View? from)
    {
        _asking = true;
        ConfirmOpenShell(detail, from, open =>
        {
            _asking = false;
            if (open) Start(TerminalAction.OpenShell, directory, null, shell, from);
        });
    }

    // Starts the launcher off the UI thread, since it may take seconds to answer.
    private void Launch(LaunchTarget target, TerminalAction action, string directory, string? command, HostShell shell, View? from)
    {
        if (!Exists(directory, from)) return;
        _launching = true;
        _ = Task.Run(() =>
        {
            LaunchReport report;
            try { report = TerminalLaunch.Open(Host, target, shell, directory, command); }
            catch (Exception ex) { report = new LaunchReport(LaunchOutcome.Failed, ex.Message); }
            app.Invoke(() => Launched(report, target, action, directory, command, shell, from));
        });
    }

    private void Launched(LaunchReport report, LaunchTarget target, TerminalAction action, string directory, string? command, HostShell shell, View? from)
    {
        _launching = false;
        if (report.Outcome == LaunchOutcome.Failed) Error(report.Message, from);
        if (report.Outcome != LaunchOutcome.NotOpened) return;

        // Nothing was opened, so it is done in this terminal, with what that asks and checks. The question says why the launcher did not open it.
        if (command is not null) Start(action, directory, command, shell, from);
        else if (Ready(directory, from))
        {
            bool dirty = workspace.Sessions.Any(s => s.IsDirty);
            string detail = Detail(directory, dirty);
            if (report.Message.Length > 0)
            {
                string kind = target == LaunchTarget.Zellij ? "No new pane" : "No new tab";
                detail = $"{kind}: {report.Message}\n{detail}";
            }

            AskToOpenShell(directory, detail, shell, from);
        }
    }

    private static string Detail(string directory, bool dirty) =>
        $"Working directory: {directory}" + (dirty ? "\nUnsaved changes remain in termex; programs see the files on disk." : "");

    private bool Exists(string directory, View? from)
    {
        if (Directory.Exists(directory)) return true;
        Error($"Directory does not exist: {directory}", from);
        return false;
    }

    // Whether a program may start in the directory now: the directory exists, no document is busy, and the shown document may be left. The error box
    // says why not. Checked again when the question has been answered, since it may have been open for a while.
    private bool Ready(string directory, View? from)
    {
        if (!Exists(directory, from)) return false;
        if (workspace.Sessions.Any(s => s.IsBusy)) { Error("A document is busy. Wait for it to finish before running a program.", from); return false; }
        var active = workspace.Active;
        return active is null || active.PrepareToLeave();
    }

    // Runs the program, once its question is answered. The shown document is the one that was shown when the question closed.
    private void Start(TerminalAction action, string directory, string? command, HostShell shell, View? from)
    {
        if (!Ready(directory, from)) return;
        Run(CreateStartInfo(Host, action, directory, command, shell), action == TerminalAction.RunCommand, from);
    }

    private void Run(ProcessStartInfo start, bool waitForEnter, View? from)
    {
        var active = workspace.Active;
        View? focus = app.TopRunnableView?.MostFocused;
        _running = true;
        try
        {
            active?.Deactivate();
            ForegroundProgram.Run(app, start, ReleaseTerminal, waitForEnter ? "termex" : null, message => Error(message, from));
        }
        finally
        {
            workspace.ResumeAfterTerminal();
            focus?.SetFocus();
            _running = false;
        }
    }

    /// <summary>
    /// The program that gets this terminal. A command goes to the shell without -i, since an interactive shell would take the terminal's
    /// foreground group from termex.
    /// </summary>
    internal static ProcessStartInfo CreateStartInfo(TerminalHost host, TerminalAction action, string directory, string? command, HostShell shell)
    {
        var start = new ProcessStartInfo(shell.Path) { WorkingDirectory = directory, UseShellExecute = false };
        if (action == TerminalAction.RunCommand)
        {
            ArgumentNullException.ThrowIfNull(command);

            // cmd does not read the escaping of an argument list, so the line is given whole: /s strips the outer quotes and leaves the command's.
            if (shell.Kind == ShellKind.Cmd) start.Arguments = $"/s /c \"{command}\"";
            else
            {
                start.ArgumentList.Add(host.Windows ? "-Command" : "-c");
                start.ArgumentList.Add(command);
            }
        }
        return start;
    }

    // Opens the shell after the confirmation. The default answer is to open it.
    private void ConfirmOpenShell(string detail, View? from, Action<bool> answered)
    {
        if (ConfirmShell is { } confirm)
        {
            confirm(detail, answered);
            return;
        }

        Confirm.Choose(app, from, "Open shell", detail, ["_Open", "_Cancel"], choice => answered(choice == 0));
    }

    // The command dialog, in the tab of from: the command to run, or null when cancelled.
    private void AskCommand(HostShell shell, string detail, string initial, View? from, Action<string?> done)
    {
        var dialog = new CommandDialog(shell.Name, detail, initial);
        DialogScope.Show(app, from, dialog, closed => done(closed.Result == true ? closed.Command : null));
    }

    private void Error(string message, View? from)
    {
        if (ReportError != null) ReportError(message);
        else Confirm.Error(app, from, "Terminal", message);
    }

    // The command to run in the working directory. Run gives the command as typed; Cancel gives none. The field has the focus.
    private sealed class CommandDialog : Dialog<bool>, IScopedDialog
    {
        private readonly TextField _field;

        public CommandDialog(string shell, string detail, string initial)
        {
            Title = $"Run command ({shell})";
            Width = 70;
            Height = 9;
            var label = new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 3, Text = detail };
            _field = new TextField { X = 0, Y = 3, Width = Dim.Fill(), Height = 1, Text = initial };
            TextFieldCopy.SendToTerminal(_field);
            var cancel = new Button { Text = "_Cancel" };
            var run = new Button { Text = "_Run" };
            cancel.Accepting += (_, e) => { e.Handled = true; RequestStop(); };
            run.Accepting += (_, e) => { e.Handled = true; Result = true; RequestStop(); };
            Add(label, _field);
            AddButton(run);
            AddButton(cancel);
            DefaultButtonIndex = 0;
            _field.SetFocus();

            // All of it is selected, so that typing replaces it.
            _field.SelectAll();
            TabRing.Attach(this);
        }

        /// <summary>The text of the field. Read once the dialog has closed.</summary>
        public string Command => _field.Text;

        /// <inheritdoc/>
        public override void RequestStop()
        {
            if (!DialogScope.Stop(this))
            {
                base.RequestStop();
            }
        }
    }
}
