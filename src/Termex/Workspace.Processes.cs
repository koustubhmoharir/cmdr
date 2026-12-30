using System.Diagnostics;
using System.Runtime.InteropServices;
using Processes.Core;

namespace Termex;

public sealed partial class Workspace
{
    // WindowsProcesses reads for a 64-bit process only.
    private static bool ProcessesAvailable => OperatingSystem.IsLinux()
        || OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;

    /// <summary>
    /// The processes of the tab are those of Windows: all that differs between the systems there follows this, so that a test can
    /// show the tab as Windows does with a source that stands in.
    /// </summary>
    internal bool ProcessesOnWindows { get; init; } = OperatingSystem.IsWindows();

    private IProcessSource? _processSource;

    // Made when it is first wanted, so that a system without one can still start.
    internal IProcessSource ProcessSource
    {
        get => _processSource ??= OperatingSystem.IsWindows() ? new WindowsProcesses() : new LinuxProcesses();
        init => _processSource = value;
    }

    // The reader of "Show all with sudo", which gets a script on its input.
    internal Func<ProcessStartInfo> ProcessReaderCommand { get; init; } = ScriptProcesses.Sudo;
    private IProcessEnder? _processEnder;

    internal IProcessEnder ProcessEnder
    {
        get => _processEnder ??= OperatingSystem.IsWindows() ? new WindowsProcessEnder() : new LinuxProcessEnder();
        init => _processEnder = value;
    }

    // One request to an elevated copy of termex on Windows: its verb and processes, and the bytes of its answer.
    internal Func<string, IReadOnlyList<ProcessKey>, CancellationToken, Task<byte[]>> ProcessAdministrator { get; init; } = ProcessElevation.RunAsync;

    // The current user as the list of Windows shows it.
    internal string ProcessUser { get; init; } = WindowsProcesses.UserName(Environment.MachineName, Environment.UserDomainName, Environment.UserName);
    internal TimeProvider ProcessClock { get; init; } = TimeProvider.System;

    // Runs sudo where it asks nothing, and gives its exit code, output and errors.
    internal Func<ProcessStartInfo, CancellationToken, Task<(int Code, string Output, string Error)>> ProcessElevated { get; init; } = RunElevated;

    internal IReadOnlyDictionary<ProcessSort, bool> ProcessColumns => _settings.ProcessColumns;

    internal void SetProcessColumn(ProcessSort column, bool on)
    {
        if (!_settings.SaveProcessColumn(column, on)) ShowInfo("Could not save the columns to the settings file. They apply until termex closes.");
    }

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
