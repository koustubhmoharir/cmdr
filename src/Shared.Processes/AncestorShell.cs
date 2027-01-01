using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Processes;

/// <summary>
/// The shell this process was started from on Windows: the nearest ancestor that is PowerShell or cmd. Windows has no variable that names it.
/// </summary>
/// <remarks>NOT VERIFIED ON WINDOWS: the native reading was written without a Windows machine to run it on.</remarks>
public static class AncestorShell
{
    // A shell is close: it started termex itself, or through a launcher or two.
    private const int MaxSteps = 8;

    /// <summary>What is read of a process.</summary>
    /// <param name="ParentId">The id of the process that started it.</param>
    /// <param name="Path">The full path of its program.</param>
    /// <param name="Started">When it was started, in any unit that grows with time.</param>
    internal sealed record ProcessFacts(int ParentId, string Path, long Started);

    /// <summary>The full path of the shell this process was started from, or null when there is none. Always null off Windows.</summary>
    public static string? Find() => FindWhere(IsShell);

    /// <summary>The full path of the nearest ancestor of this process that <paramref name="wanted"/> accepts, or null. Always null off Windows.</summary>
    /// <param name="wanted">Whether a program, by its full path, is the one looked for.</param>
    public static string? FindWhere(Func<string, bool> wanted) =>
        OperatingSystem.IsWindows() ? Find(Environment.ProcessId, Read, wanted) : null;

    /// <summary>The walk up from a process, over what <paramref name="read"/> gives, to a shell; null for a process that cannot be read.</summary>
    internal static string? Find(int processId, Func<int, ProcessFacts?> read) => Find(processId, read, IsShell);

    /// <summary>The walk up from a process, over what <paramref name="read"/> gives, to the nearest one that <paramref name="wanted"/> accepts.</summary>
    internal static string? Find(int processId, Func<int, ProcessFacts?> read, Func<string, bool> wanted)
    {
        ProcessFacts? child = read(processId);
        for (int step = 0; step < MaxSteps && child is not null; step++)
        {
            ProcessFacts? parent = read(child.ParentId);

            // The parent's id is only a number: a process that started after its child has taken the id of the one that has ended.
            if (parent is null || parent.Started > child.Started) return null;
            if (wanted(parent.Path)) return parent.Path;
            child = parent;
        }

        return null;
    }

    private static bool IsShell(string path)
    {
        string name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Equals("pwsh", StringComparison.OrdinalIgnoreCase)
            || name.Equals("powershell", StringComparison.OrdinalIgnoreCase)
            || name.Equals("cmd", StringComparison.OrdinalIgnoreCase);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe ProcessFacts? Read(int processId)
    {
        nint process = WindowsNative.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, (uint)processId);
        if (process == 0) return null;
        try
        {
            // PROCESS_BASIC_INFORMATION is six values of pointer size; the last is the parent's id.
            nint* basic = stackalloc nint[6];
            if (WindowsNative.NtQueryInformationProcess(process, 0, (nint)basic, (uint)(6 * sizeof(nint)), out _) != 0) return null;
            if (WindowsNative.GetProcessTimes(process, out long started, out _, out _, out _) == 0) return null;

            const int Capacity = 32768;
            var buffer = new char[Capacity];
            uint size = Capacity;
            fixed (char* chars = buffer)
            {
                if (WindowsNative.QueryFullProcessImageNameW(process, 0, (nint)chars, ref size) == 0) return null;
            }

            return new ProcessFacts((int)basic[5], new string(buffer, 0, (int)size), started);
        }
        finally
        {
            WindowsNative.CloseHandle(process);
        }
    }
}
