using System.Diagnostics;
using System.Runtime.InteropServices;
using Processes.Core;

namespace Smgr;

public sealed partial class SmgrWindow
{
    // Whether there is a Processes tab. WindowsProcesses reads for a 64-bit process only.
    internal bool ProcessesAvailable { get; init; } = OperatingSystem.IsLinux()
        || OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64;

    /// <summary>
    /// The processes of the tab are those of Windows: all that differs between the systems there, and in the window's name and its
    /// restart command, follows this, so that a test can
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

    // The reader that shows all of one process with sudo, which gets a script on its input.
    internal Func<ProcessStartInfo> ProcessReaderCommand { get; init; } = ScriptProcesses.Sudo;
    private IProcessEnder? _processEnder;

    internal IProcessEnder ProcessEnder
    {
        get => _processEnder ??= OperatingSystem.IsWindows() ? new WindowsProcessEnder() : new LinuxProcessEnder();
        init => _processEnder = value;
    }

    private IDesktopShell? _desktopShell;

    // The Explorer of the desktop, which is restarted rather than ended. Null on other systems.
    internal IDesktopShell? DesktopShell
    {
        get => _desktopShell ??= OperatingSystem.IsWindows() ? new WindowsDesktopShell() : null;
        init => _desktopShell = value;
    }

    private Wsl? _wsl;

    // Runs wsl.exe for the WSL distros of the tab. Null on other systems than Windows.
    internal Wsl? Wsl
    {
        get => _wsl ??= OperatingSystem.IsWindows() ? new Wsl() : null;
        init => _wsl = value;
    }

    private IWslProcesses? _wslProcesses;

    // The processes of the running WSL distros. Null on other systems than Windows.
    internal IWslProcesses? WslProcesses
    {
        get => _wslProcesses ??= OperatingSystem.IsWindows() ? new Processes.Core.WslProcesses(Wsl!) : null;
        init => _wslProcesses = value;
    }

    // One request to an elevated copy of smgr on Windows: its verb and processes, and the bytes of its answer.
    internal Func<string, IReadOnlyList<ProcessKey>, CancellationToken, Task<byte[]>> ProcessAdministrator { get; init; } = ProcessElevation.RunAsync;

    // The current user as the list of Windows shows it.
    internal string ProcessUser { get; init; } = WindowsProcesses.UserName(Environment.MachineName, Environment.UserDomainName, Environment.UserName);
    internal TimeProvider ProcessClock { get; init; } = TimeProvider.System;

    // Runs sudo where it asks nothing, and gives its exit code, output and errors.
    internal Func<ProcessStartInfo, CancellationToken, Task<(int Code, string Output, string Error)>> ProcessElevated { get; init; } = RunElevated;

    private readonly SmgrSettings _settings;

    internal IReadOnlyDictionary<ProcessSort, bool> ProcessColumns => _settings.ProcessColumns;

    // False when the choice is kept only until smgr closes, as the settings file could not take it.
    internal bool SetProcessColumn(ProcessSort column, bool on) => _settings.SaveProcessColumn(column, on);

    private static async Task<(int Code, string Output, string Error)> RunElevated(ProcessStartInfo start, CancellationToken ct)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start command.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await output, await error);
    }

    internal void OpenProcesses() => Open(FixedTab.Processes);
}
