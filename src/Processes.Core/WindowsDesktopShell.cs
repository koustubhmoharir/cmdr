using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Processes.Core;

/// <summary>What became of a restart of the shell.</summary>
public enum ShellOutcome
{
    Restarted,

    /// <summary>It had ended already, and its PID may have a new owner. Nothing was done.</summary>
    Gone,

    /// <summary>Windows refused. Nothing was done.</summary>
    Denied,

    /// <summary>It was told to end, and the shell is not known to be back.</summary>
    NotBack,

    /// <summary>Nothing was done.</summary>
    Failed,
}

/// <param name="Message">What to tell the user, empty after a restart.</param>
public sealed record ShellRestart(ShellOutcome Outcome, string Message);

/// <summary>The process that runs the desktop and the taskbar, which is restarted and never only ended.</summary>
public interface IDesktopShell
{
    /// <summary>The PID of the process that owns the shell, or null when there is none.</summary>
    int? Pid();

    /// <summary>
    /// Ends the shell and sees that it comes back. The token is honoured only until it is ended: after that the restart goes on,
    /// so that the user is not left without a desktop.
    /// </summary>
    Task<ShellRestart> RestartAsync(ProcessKey key, CancellationToken ct);
}

/// <summary>The calls of <see cref="WindowsDesktopShell"/> to Windows. Errors are those of Windows, and 0 is success.</summary>
internal interface IWindowsShellSystem
{
    /// <summary>Whether this process runs with an elevated token.</summary>
    bool Elevated { get; }

    /// <summary>The PID of the owner of the shell window, or of the taskbar while there is no shell window.</summary>
    int? ShellPid();

    /// <summary>The PID of the owner of the taskbar, or null when there is none.</summary>
    int? TaskbarPid();

    /// <summary>Opens a process to ask about it, end it and wait for it, or null with the error.</summary>
    IShellProcess? Open(int pid, out int error);

    /// <summary>
    /// Starts Explorer of the Windows folder without arguments: with the token that <see cref="IShellProcess.UserToken"/> gave, or
    /// with the rights of this process when it is null.
    /// </summary>
    int StartExplorer(IDisposable? token);

    Task Pause(TimeSpan time);
}

/// <summary>An open process. While it is open its PID gets no other owner.</summary>
internal interface IShellProcess : IDisposable
{
    long? CreateTime();

    bool Ended();

    /// <summary>A primary token with the rights of this process's user, to start a program with, or null with the error.</summary>
    IDisposable? UserToken(out int error);

    /// <summary>TerminateProcess.</summary>
    int Terminate();

    bool WaitForEnd(TimeSpan time);
}

/// <summary>
/// Restarts the shell of Windows. It is checked and ended through one handle. When this process is elevated, the shell's token is
/// taken before it is ended, so that the new one has the user's normal rights, and nothing is ended when that fails.
/// </summary>
public sealed class WindowsDesktopShell : IDesktopShell
{
    private const int AccessDenied = 5, InvalidParameter = 87;
    private const string HowToStart = "To start it, press Ctrl+Shift+Esc, then Run new task, explorer.";

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan EndWait = TimeSpan.FromSeconds(5);
    // Windows often starts the shell again by itself (AutoRestartShell of Winlogon).
    private static readonly TimeSpan ReturnWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(5);

    private readonly IWindowsShellSystem _system;

    public WindowsDesktopShell() : this(OperatingSystem.IsWindows()
        ? new WindowsShellSystem() : throw new PlatformNotSupportedException("Only on Windows.")) { }

    internal WindowsDesktopShell(IWindowsShellSystem system) => _system = system;

    public int? Pid() => _system.ShellPid();

    public async Task<ShellRestart> RestartAsync(ProcessKey key, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (key.System.Length != 0 || key.Pid <= 0)
            return new(ShellOutcome.Failed, "This process cannot be restarted here.");

        // Held to the end, so that the new shell cannot get the PID of the old one.
        using var process = _system.Open(key.Pid, out int error);
        if (process is null)
            return Failure(error);
        if (process.CreateTime() is not { } created)
            return new(ShellOutcome.Failed, "The start time of Explorer cannot be read.");
        if (created != key.Started || process.Ended())
            return Gone();
        if (_system.ShellPid() != key.Pid)
            return new(ShellOutcome.Failed, "That Explorer no longer runs the desktop.");

        IDisposable? token = null;
        if (_system.Elevated)
        {
            token = process.UserToken(out error);
            if (token is null)
                return new(ShellOutcome.Failed,
                    $"Explorer could not be started again with the user's normal rights, so it was not ended: {Text(error)}");
        }

        using (token)
        {
            ct.ThrowIfCancellationRequested();
            error = process.Terminate();
            if (error != 0)
                return process.Ended() ? Gone() : Failure(error);

            // From here on nothing is cancelled.
            if (!process.WaitForEnd(EndWait))
                return new(ShellOutcome.NotBack, $"Explorer has not ended yet. If the desktop goes away: {HowToStart}");
            // A second one would only open a folder window.
            if (await CameBack(key.Pid, ReturnWait).ConfigureAwait(false))
                return Restarted();
            error = _system.StartExplorer(token);
            if (error == 0 && await CameBack(key.Pid, StartWait).ConfigureAwait(false))
                return Restarted();
            string reason = error == 0 ? "" : $" {Text(error)}";
            return new(ShellOutcome.NotBack, $"Explorer is not running. {HowToStart}{reason}");
        }
    }

    private async Task<bool> CameBack(int old, TimeSpan limit)
    {
        for (var waited = TimeSpan.Zero; ; waited += Step)
        {
            if (_system.TaskbarPid() is { } pid && pid != old)
                return true;
            if (waited >= limit)
                return false;
            await _system.Pause(Step).ConfigureAwait(false);
        }
    }

    private static ShellRestart Restarted() => new(ShellOutcome.Restarted, "");

    private static ShellRestart Gone() => new(ShellOutcome.Gone, "Explorer has ended already.");

    private static ShellRestart Failure(int error) => error switch
    {
        InvalidParameter => Gone(),
        AccessDenied => new(ShellOutcome.Denied, "Not permitted."),
        _ => new(ShellOutcome.Failed, Text(error)),
    };

    private static string Text(int error) => Marshal.GetPInvokeErrorMessage(error);
}

/// <summary>The calls of <see cref="WindowsDesktopShell"/>. Nothing is decided here.</summary>
internal sealed unsafe partial class WindowsShellSystem : IWindowsShellSystem
{
    private const uint Terminate = 0x1, QueryLimitedInformation = 0x1000, Synchronize = 0x00100000;
    private const uint TokenAssignPrimary = 0x1, TokenDuplicate = 0x2, TokenQuery = 0x8, TokenAdjustDefault = 0x80, TokenAdjustSessionId = 0x100;
    private const int SecurityImpersonation = 2, TokenPrimary = 1;
    private const uint StillActive = 259, WaitObject = 0, UnicodeEnvironment = 0x400;

    public bool Elevated => Environment.IsPrivilegedProcess;

    public int? ShellPid() => Owner(GetShellWindow()) ?? TaskbarPid();

    public int? TaskbarPid() => Owner(FindWindow("Shell_TrayWnd", null));

    private static int? Owner(nint window) => window != 0 && GetWindowThreadProcessId(window, out uint pid) != 0 ? (int)pid : null;

    public IShellProcess? Open(int pid, out int error)
    {
        var handle = OpenProcess(Terminate | QueryLimitedInformation | Synchronize, false, (uint)pid);
        if (!handle.IsInvalid)
        {
            error = 0;
            return new Opened(handle);
        }

        error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return null;
    }

    public int StartExplorer(IDisposable? token)
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string path = Path.Combine(folder, "explorer.exe");
        // Windows may write into the command line.
        char[] command = $"\"{path}\"\0".ToCharArray();
        var startup = new StartupInfo { Size = (uint)sizeof(StartupInfo) };
        ProcessInformation started;
        bool done;
        int error;
        nint environment = UserEnvironment(token as SafeAccessTokenHandle);
        try
        {
            fixed (char* application = path, line = command, current = folder)
            {
                done = token is SafeAccessTokenHandle user
                    ? CreateProcessWithToken(user, 0, application, line, UnicodeEnvironment, environment, current, &startup, &started)
                    : CreateProcess(application, line, 0, 0, false, UnicodeEnvironment, environment, current, &startup, &started);
            }

            error = Marshal.GetLastPInvokeError();
        }
        finally
        {
            if (environment != 0)
                DestroyEnvironmentBlock(environment);
        }

        if (!done)
            return error;
        CloseHandle(started.Thread);
        CloseHandle(started.Process);
        return 0;
    }

    // The variables of a new logon. Those of this process would go on to every program that the new shell starts, and some of them,
    // such as WT_SESSION, are true only in this terminal. When they cannot be made it is 0, which stands for those of this process.
    private static nint UserEnvironment(SafeAccessTokenHandle? token)
    {
        if (token != null)
            return CreateEnvironmentBlock(out nint block, token, false) ? block : 0;

        using var self = OpenProcess(QueryLimitedInformation, false, (uint)Environment.ProcessId);
        if (self.IsInvalid)
            return 0;
        bool opened = OpenProcessToken(self, TokenQuery | TokenDuplicate, out var own);
        using (own)
            return opened && CreateEnvironmentBlock(out nint block, own, false) ? block : 0;
    }

    public Task Pause(TimeSpan time) => Task.Delay(time);

    private sealed class Opened(SafeProcessHandle process) : IShellProcess
    {
        public void Dispose() => process.Dispose();

        public long? CreateTime() => GetProcessTimes(process, out long created, out _, out _, out _) ? created : null;

        public bool Ended() => GetExitCodeProcess(process, out uint code) && code != StillActive;

        public IDisposable? UserToken(out int error)
        {
            if (!OpenProcessToken(process, TokenQuery | TokenDuplicate | TokenAssignPrimary, out var own))
            {
                error = Marshal.GetLastPInvokeError();
                own.Dispose();
                return null;
            }

            using (own)
            {
                const uint access = TokenQuery | TokenDuplicate | TokenAssignPrimary | TokenAdjustDefault | TokenAdjustSessionId;
                if (!DuplicateTokenEx(own, access, 0, SecurityImpersonation, TokenPrimary, out var copy))
                {
                    error = Marshal.GetLastPInvokeError();
                    copy.Dispose();
                    return null;
                }

                error = 0;
                return copy;
            }
        }

        public int Terminate() => TerminateProcess(process, 1) ? 0 : Marshal.GetLastPInvokeError();

        public bool WaitForEnd(TimeSpan time) => WaitForSingleObject(process, (uint)time.TotalMilliseconds) == WaitObject;
    }

    /// <summary>STARTUPINFOW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInfo
    {
        public uint Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize;
        public nint ReservedData, StandardInput, StandardOutput, StandardError;
    }

    /// <summary>PROCESS_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string? className, string? title);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint code);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, nint attributes, int level, int type,
        out SafeAccessTokenHandle copy);

    [LibraryImport("advapi32.dll", EntryPoint = "CreateProcessWithTokenW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessWithToken(SafeAccessTokenHandle token, uint logonFlags, char* application, char* commandLine,
        uint creationFlags, nint environment, char* currentDirectory, StartupInfo* startup, ProcessInformation* information);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcess(char* application, char* commandLine, nint processAttributes, nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags, nint environment, char* currentDirectory,
        StartupInfo* startup, ProcessInformation* information);

    [LibraryImport("userenv.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateEnvironmentBlock(out nint environment, SafeAccessTokenHandle token, [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [LibraryImport("userenv.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyEnvironmentBlock(nint environment);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
