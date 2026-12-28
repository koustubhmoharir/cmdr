using System.Diagnostics;
using Processes.Core;

namespace Termex;

public sealed partial class Workspace
{
    private static bool ProcessesAvailable => OperatingSystem.IsLinux();
    internal IProcessSource ProcessSource { get; init; } = new LinuxProcesses();
    // The reader of "Show all with sudo", which gets a script on its input.
    internal Func<ProcessStartInfo> ProcessReaderCommand { get; init; } = ScriptProcesses.Sudo;
    internal IProcessEnder ProcessEnder { get; init; } = new LinuxProcessEnder();
    internal TimeProvider ProcessClock { get; init; } = TimeProvider.System;

    // Runs sudo where it asks nothing, and gives its exit code, output and errors.
    internal Func<ProcessStartInfo, CancellationToken, Task<(int Code, string Output, string Error)>> ProcessElevated { get; init; } = RunElevated;

    private static async Task<(int Code, string Output, string Error)> RunElevated(ProcessStartInfo start, CancellationToken ct)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start command.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await output, await error);
    }

    internal void OpenProcesses()
    {
        if (_closing || !ProcessesAvailable) return;
        if (_tabs.FirstOrDefault(t => t.Session is ProcessesSession) is { } tab) Select(tab);
        else OpenTool(new ProcessesSession(this));
    }

    // As a path is revealed for a tool's tab, but with the folder's content shown rather than the folder in its parent.
    internal void ShowFolder(string folder)
    {
        if (_browserShown) GoToBrowser(_browser, browser => browser.Active.List.Open(folder));
        else OpenTemporaryBrowser()?.Active.List.Open(folder);
    }
}
