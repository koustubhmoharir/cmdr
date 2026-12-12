using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>Runs a requested program while the application temporarily releases its terminal.</summary>
internal sealed class ForegroundActions(IApplication app, Workspace workspace)
{
    private bool _running;
    internal Func<string, bool>? ConfirmShell { get; set; }
    internal Action<string>? ReportError { get; set; }
    internal Func<IDisposable>? ReleaseTerminal { get; set; }

    internal void Request(FileBrowserAction action, string directory)
    {
        if (_running) return;
        if (!Directory.Exists(directory)) { Error($"Directory does not exist: {directory}"); return; }
        if (workspace.Sessions.Any(s => s.IsBusy)) { Error("A document is busy. Wait for it to finish before running a program."); return; }
        var active = workspace.Active;
        if (active != null && !active.PrepareToLeave()) return;
        bool dirty = workspace.Sessions.Any(s => s.IsDirty);
        string detail = $"Working directory: {directory}" + (dirty ? "\nUnsaved changes remain in termex; programs see the files on disk." : "");
        string? command = null;
        if (action == FileBrowserAction.RunCommand)
        {
            command = AskCommand(detail);
            if (string.IsNullOrWhiteSpace(command)) return;
        }
        else if (action == FileBrowserAction.OpenShell)
        {
            if (!(ConfirmShell?.Invoke(detail) ?? (Confirm.Choose(app, "Open shell", detail, "_Open", "_Cancel") == 0))) return;
        }
        else return;
        var start = CreateStartInfo(action, directory, command);
        View? focus = app.TopRunnableView?.MostFocused;
        _running = true;
        bool deactivated = false;
        ConsoleCancelEventHandler cancel = (_, e) => e.Cancel = true;
        try
        {
            active?.Deactivate();
            deactivated = active != null;
            Console.CancelKeyPress += cancel;
            try
            {
                using (ReleaseTerminal?.Invoke() ?? app.ReleaseTerminal())
                {
                    using var process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
                    process.WaitForExit();
                    if (action == FileBrowserAction.RunCommand)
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
                }
            }
            finally { Console.CancelKeyPress -= cancel; }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        { Error($"Could not run program: {ex.Message}"); }
        finally
        {
            if (deactivated) workspace.ResumeAfterTerminal(active!);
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

    internal static ProcessStartInfo CreateStartInfo(FileBrowserAction action, string directory, string? command)
    {
        bool windows = OperatingSystem.IsWindows();
        string interpreter = windows ? Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe" : "/bin/sh";
        string executable = action == FileBrowserAction.OpenShell
            ? (windows ? interpreter : Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } shell ? shell : interpreter)
            : interpreter;
        var start = new ProcessStartInfo(executable) { WorkingDirectory = directory, UseShellExecute = false };
        if (action == FileBrowserAction.RunCommand)
        {
            start.ArgumentList.Add(windows ? "/c" : "-c");
            start.ArgumentList.Add(command ?? throw new ArgumentNullException(nameof(command)));
        }
        return start;
    }

    private string? AskCommand(string detail)
    {
        using var dialog = new Dialog<bool> { Title = $"Run command ({(OperatingSystem.IsWindows() ? "cmd" : "sh")})", Width = 70, Height = 10 };
        var label = new Label { X = 0, Y = 0, Width = Dim.Fill(), Height = 3, Text = detail };
        var field = new TextField { X = 0, Y = 3, Width = Dim.Fill(), Height = 1 };
        var cancel = new Button { Text = "_Cancel" };
        var run = new Button { Text = "_Run", IsDefault = true };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        run.Accepting += (_, e) => { e.Handled = true; dialog.Result = true; app.RequestStop(dialog); };
        dialog.Add(label, field); dialog.AddButton(cancel); dialog.AddButton(run); field.SetFocus();
        app.Run(dialog);
        return dialog.Result == true ? field.Text : null;
    }
    private void Error(string message)
    {
        if (ReportError != null) ReportError(message);
        else MessageBox.ErrorQuery(app, "Terminal", message, "_OK");
    }
}
