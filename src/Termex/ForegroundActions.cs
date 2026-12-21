using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// Runs a requested program while the application temporarily releases its terminal. The questions before it and its error boxes are shown over the
/// tab the action is for (the browser or the shown document), and the program starts only once the question has been answered and its dialog closed.
/// </summary>
internal sealed class ForegroundActions(IApplication app, Workspace workspace)
{
    private bool _running;

    // Set while a question of an action is open. Another request waits: it would otherwise open a second question over the same tab.
    private bool _asking;

    /// <summary>Confirms opening a shell: the detail, and the callback that receives whether to open it. Replaced by tests; null asks in the tab.</summary>
    internal Action<string, Action<bool>>? ConfirmShell { get; set; }
    internal Action<string>? ReportError { get; set; }
    internal Func<IDisposable>? ReleaseTerminal { get; set; }

    /// <summary>Runs a terminal action for the tab of <paramref name="from"/>: the browser, or the shown document. Its question is asked first.</summary>
    internal void Request(TerminalAction action, string directory, View? from)
    {
        if (_running || _asking) return;
        if (!Ready(directory, from)) return;
        bool dirty = workspace.Sessions.Any(s => s.IsDirty);
        string detail = $"Working directory: {directory}" + (dirty ? "\nUnsaved changes remain in termex; programs see the files on disk." : "");
        if (action == TerminalAction.RunCommand)
        {
            _asking = true;
            AskCommand(detail, from, command =>
            {
                _asking = false;
                if (string.IsNullOrWhiteSpace(command)) return;
                Start(action, directory, command, from);
            });
        }
        else if (action == TerminalAction.OpenShell)
        {
            _asking = true;
            ConfirmOpenShell(detail, from, open =>
            {
                _asking = false;
                if (open) Start(action, directory, null, from);
            });
        }
    }

    // Whether a program may start in the directory now: the directory exists, no document is busy, and the shown document may be left. The error box
    // says why not. Checked again when the question has been answered, since it may have been open for a while.
    private bool Ready(string directory, View? from)
    {
        if (!Directory.Exists(directory)) { Error($"Directory does not exist: {directory}", from); return false; }
        if (workspace.Sessions.Any(s => s.IsBusy)) { Error("A document is busy. Wait for it to finish before running a program.", from); return false; }
        var active = workspace.Active;
        return active is null || active.PrepareToLeave();
    }

    // Runs the program, once its question is answered. The shown document is the one that was shown when the question closed.
    private void Start(TerminalAction action, string directory, string? command, View? from)
    {
        if (!Ready(directory, from)) return;
        Run(CreateStartInfo(action, directory, command), action == TerminalAction.RunCommand, from);
    }

    // Sudo owns the terminal for the prompt. Never pass the command through the shell.
    internal int? Authenticate(ProcessStartInfo start, View from)
    {
        if (_running || _asking || workspace.Active?.View != from || !Ready("/", from)) return null;
        return Run(start, false, from);
    }

    private int? Run(ProcessStartInfo start, bool waitForEnter, View? from)
    {
        var active = workspace.Active;
        View? focus = app.TopRunnableView?.MostFocused;
        _running = true;
        ConsoleCancelEventHandler cancel = (_, e) => e.Cancel = true;
        try
        {
            active?.Deactivate();
            Console.CancelKeyPress += cancel;
            try
            {
                using (ReleaseTerminal?.Invoke() ?? app.ReleaseTerminal())
                {
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
                    process.WaitForExit();
                    if (waitForEnter)
                    {
                        Console.WriteLine($"\nExit status: {process.ExitCode}. Press Enter to return to termex.");
                        if (OperatingSystem.IsWindows()) Console.ReadLine();
                        else
                        {
                            // Console input caches terminal state and can restore the UI's raw mode on exit.
                            using var input = new FileStream(new SafeFileHandle(IntPtr.Zero, ownsHandle: false), FileAccess.Read, bufferSize: 1);
                            WaitForEnter(input);
                        }
                    }
                    return process.ExitCode;
                }
            }
            finally { Console.CancelKeyPress -= cancel; }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { Error($"Could not run program: {ex.Message}", from); return null; }
        finally
        {
            workspace.ResumeAfterTerminal();
            focus?.SetFocus();
            _running = false;
        }
    }

    internal static void WaitForEnter(Stream input)
    {
        // Read only through the newline so input intended for the resumed UI stays available.
        byte[] buffer = new byte[1];
        while (input.Read(buffer, 0, 1) != 0 && buffer[0] != (byte)'\n') { }
    }

    internal static ProcessStartInfo CreateStartInfo(TerminalAction action, string directory, string? command)
    {
        bool windows = OperatingSystem.IsWindows();
        string interpreter = windows ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : "/bin/sh";
        string executable = action == TerminalAction.OpenShell
            ? (windows ? interpreter : Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : interpreter)
            : interpreter;
        var start = new ProcessStartInfo(executable) { WorkingDirectory = directory, UseShellExecute = false };
        if (action == TerminalAction.RunCommand)
        {
            start.ArgumentList.Add(windows ? "/c" : "-c");
            start.ArgumentList.Add(command ?? throw new ArgumentNullException(nameof(command)));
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
    private void AskCommand(string detail, View? from, Action<string?> done)
    {
        var dialog = new CommandDialog(detail);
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

        public CommandDialog(string detail)
        {
            Title = $"Run command ({(OperatingSystem.IsWindows() ? "cmd" : "sh")})";
            Width = 70;
            Height = 9;
            var label = new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 3, Text = detail };
            _field = new TextField { X = 0, Y = 3, Width = Dim.Fill(), Height = 1 };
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
