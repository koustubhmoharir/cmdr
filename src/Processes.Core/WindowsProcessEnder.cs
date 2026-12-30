using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Processes.Core;

/// <summary>An ender of a system whose programs are asked to end by closing their windows.</summary>
public interface IWindowProcessEnder : IProcessEnder
{
    /// <summary>Those of the processes that have a window that can be asked to close.</summary>
    IReadOnlySet<ProcessKey> WithWindow(IReadOnlyCollection<ProcessKey> keys);
}

/// <summary>The calls of <see cref="WindowsProcessEnder"/> to Windows. Errors are those of Windows, and 0 is success.</summary>
internal interface IWindowsEndSystem
{
    /// <summary>Opens a process to ask about it and to end it, or null with the error.</summary>
    IEndableProcess? Open(int pid, out int error);

    /// <summary>
    /// The visible top-level windows without an owner, each with the PID of its process. The desktop and the taskbar are not among
    /// them: asked to close, they show the dialog that shuts Windows down.
    /// </summary>
    IReadOnlyList<(nint Window, int Pid)> Windows();

    /// <summary>Posts WM_CLOSE to a window.</summary>
    int Close(nint window);
}

/// <summary>An open process. While it is open its PID gets no other owner.</summary>
internal interface IEndableProcess : IDisposable
{
    long? CreateTime();

    bool Ended();

    /// <summary>Whether Windows depends on the process, or null when it does not say.</summary>
    bool? Critical();

    /// <summary>TerminateProcess.</summary>
    int Terminate();
}

/// <summary>
/// Ends processes of Windows. A process is opened once, its creation time is compared through that handle, and it is ended
/// through it, so that the PID cannot be given to another process in between. No process that Windows depends on is ended:
/// that would crash the machine.
/// </summary>
public sealed class WindowsProcessEnder : IWindowProcessEnder
{
    private const int AccessDenied = 5, InvalidParameter = 87, InvalidWindow = 1400;

    private readonly IWindowsEndSystem _system;

    public WindowsProcessEnder() : this(OperatingSystem.IsWindows()
        ? new WindowsEndSystem() : throw new PlatformNotSupportedException("Only on Windows.")) { }

    internal WindowsProcessEnder(IWindowsEndSystem system) => _system = system;

    public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
    {
        var results = new List<EndResult>(keys.Count);
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(End(key, force));
        }

        return Task.FromResult<IReadOnlyList<EndResult>>(results);
    }

    public IReadOnlySet<ProcessKey> WithWindow(IReadOnlyCollection<ProcessKey> keys)
    {
        var owners = _system.Windows().Select(window => window.Pid).ToHashSet();
        return keys.Where(key => key.System.Length == 0 && owners.Contains(key.Pid)).ToHashSet();
    }

    // The idle process and System are never ended.
    private static bool Valid(ProcessKey key) => key.System.Length == 0 && key.Pid > 0 && key.Pid != 4;

    private EndResult End(ProcessKey key, bool force)
    {
        if (!Valid(key))
            return new(key, EndOutcome.Failed, "This process cannot be ended here.");

        using var process = _system.Open(key.Pid, out int error);
        if (process is null)
            return Failure(key, error);
        if (process.CreateTime() is not { } created)
            return new(key, EndOutcome.Failed, "Its start time cannot be read.");
        if (created != key.Started || process.Ended())
            return Gone(key);

        return CheckAndEnd(key, process, force);
    }

    // The only place that ends a process, so that none is ended without the check.
    private EndResult CheckAndEnd(ProcessKey key, IEndableProcess process, bool force)
    {
        if (process.Critical() != false)
            return new(key, EndOutcome.Protected, "Windows depends on it.");

        if (force)
        {
            int error = process.Terminate();
            if (error == 0)
                return new(key, EndOutcome.Signalled, "");
            // Windows refuses to end what has just ended.
            return process.Ended() ? Gone(key) : Failure(key, error);
        }

        // While the process is held, a window with its PID is one of its own.
        var errors = _system.Windows().Where(window => window.Pid == key.Pid).Select(window => _system.Close(window.Window)).ToList();
        if (errors.Contains(0))
            return new(key, EndOutcome.Signalled, "");
        if (errors.Contains(AccessDenied))
            return Failure(key, AccessDenied);
        // None, or all closed by themselves.
        if (errors.All(error => error == InvalidWindow))
            return new(key, EndOutcome.NoWindow, "It has no window that could be asked to close.");
        return Failure(key, errors.First(error => error != InvalidWindow));
    }

    private static EndResult Gone(ProcessKey key) => new(key, EndOutcome.Gone, "It has ended already.");

    private static EndResult Failure(ProcessKey key, int error) => error switch
    {
        InvalidParameter => Gone(key),
        AccessDenied => new(key, EndOutcome.Denied, "Not permitted."),
        _ => new(key, EndOutcome.Failed, Marshal.GetPInvokeErrorMessage(error)),
    };
}

/// <summary>The calls of <see cref="WindowsProcessEnder"/>. Nothing is decided here.</summary>
/// <param name="access">The rights a process is opened with. A test leaves out the right to end it.</param>
internal sealed unsafe partial class WindowsEndSystem(uint access = WindowsEndSystem.Terminate | WindowsEndSystem.QueryLimitedInformation)
    : IWindowsEndSystem
{
    internal const uint Terminate = 0x1, QueryLimitedInformation = 0x1000;
    private const uint OwnerWindow = 4, CloseMessage = 0x10, StillActive = 259;

    public IEndableProcess? Open(int pid, out int error)
    {
        var handle = OpenProcess(access, false, (uint)pid);
        if (!handle.IsInvalid)
        {
            error = 0;
            return new Opened(handle);
        }

        error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return null;
    }

    public IReadOnlyList<(nint Window, int Pid)> Windows()
    {
        var windows = new List<(nint, int)>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return windows;
    }

    public int Close(nint window) => PostMessage(window, CloseMessage, 0, 0) ? 0 : Marshal.GetLastPInvokeError();

    private static bool IsDesktop(nint window)
    {
        char* name = stackalloc char[256];
        int length = GetClassName(window, name, 256);
        return new ReadOnlySpan<char>(name, Math.Max(0, length)) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW";
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint window, nint parameter)
    {
        // An exception must not reach Windows.
        try
        {
            if (IsWindowVisible(window) && GetWindow(window, OwnerWindow) == 0 && !IsDesktop(window))
            {
                var windows = (List<(nint, int)>)GCHandle.FromIntPtr(parameter).Target!;
                if (GetWindowThreadProcessId(window, out uint pid) != 0)
                    windows.Add((window, (int)pid));
            }

            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private sealed class Opened(SafeProcessHandle process) : IEndableProcess
    {
        public void Dispose() => process.Dispose();

        public long? CreateTime() => GetProcessTimes(process, out long created, out _, out _, out _) ? created : null;

        public bool Ended() => GetExitCodeProcess(process, out uint code) && code != StillActive;

        public bool? Critical() => IsProcessCritical(process, out bool critical) ? critical : null;

        public int Terminate() => TerminateProcess(process, 1) ? 0 : Marshal.GetLastPInvokeError();
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessCritical(SafeProcessHandle process, [MarshalAs(UnmanagedType.Bool)] out bool critical);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(SafeProcessHandle process, uint code);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint relation);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(nint window, char* name, int size);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint first, nint second);
}
