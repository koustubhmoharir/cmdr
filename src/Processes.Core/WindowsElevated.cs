using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Processes.Core;

/// <summary>What the administrator process of Windows does for one request. It reads or ends the processes, and starts nothing.</summary>
public static class WindowsElevated
{
    /// <summary>The answer to a request, as <see cref="ElevatedFormat"/> writes it.</summary>
    /// <param name="verb">"end", "force", "read" or "read-all".</param>
    public static byte[] Answer(string verb, IReadOnlyList<ProcessKey> keys)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Only on Windows.");

        // With the debug privilege more can be read. Without it the request still gets what it can.
        try { Process.EnterDebugMode(); }
        catch (Exception) { }

        return Answer(verb, keys, () => new WindowsProcessEnder(), () => new WindowsSystem());
    }

    internal static byte[] Answer(string verb, IReadOnlyList<ProcessKey> keys, Func<IProcessEnder> ender, Func<IWindowsSystem> system) =>
        verb switch
        {
            "end" or "force" => ElevatedFormat.Write(ender().EndAsync(keys, verb == "force", CancellationToken.None).GetAwaiter().GetResult()),
            "read" => ElevatedFormat.Write(Read(system(), keys)),
            "read-all" => ElevatedFormat.Write(Read(system(), null)),
            _ => throw new ArgumentException("Unknown request.", nameof(verb)),
        };

    /// <summary>
    /// The command line, user and program of the given processes, with their working folders, or of all processes without them. A
    /// process that has ended, or whose PID has a new owner, has no entry. One that cannot be opened has an entry without values.
    /// </summary>
    internal static IReadOnlyList<LearnedProcess> Read(IWindowsSystem system, IReadOnlyList<ProcessKey>? keys)
    {
        var users = new Dictionary<string, string>();
        IReadOnlyList<(string Drive, string Device)>? drives = null;
        var results = new List<LearnedProcess>();
        bool folders = keys is not null;
        keys ??= [.. WindowsParsers.Processes(system.ProcessList()).Select(row => new ProcessKey("", row.Pid, row.Created))];
        foreach (var key in keys)
        {
            var readable = folders ? system.Open(key.Pid, memory: true, out _) : null;
            bool gone = false;
            using var process = readable ?? system.Open(key.Pid, memory: false, out gone);
            if (process is null)
            {
                if (!gone)
                    results.Add(new(key, null, null, null, null));
                continue;
            }

            long? created = process.CreateTime();
            if (created is not null && created != key.Started || process.Ended())
                continue;
            // Nothing is read of what may be another process.
            if (created is null)
            {
                results.Add(new(key, null, null, null, null));
                continue;
            }

            string? program = process.ImagePath();
            if (program is null && system.ImagePath(key.Pid) is { } device && device.StartsWith('\\'))
                program = WindowsParsers.DrivePath(device, drives ??= system.Drives());

            results.Add(new(key, process.CommandLine() is { Length: > 0 } line ? line : null, User(process.UserSid()), program,
                folders ? process.WorkingFolder() : null));
        }

        return results;

        string? User(byte[]? bytes)
        {
            if (bytes is null || WindowsParsers.Sid(bytes) is not { } sid)
                return null;
            if (users.TryGetValue(sid, out var name))
                return name;
            return users[sid] = system.Account(bytes) is var (domain, account) && account.Length > 0
                ? WindowsProcesses.UserName(system.ComputerName, domain, account) : sid;
        }
    }
}

/// <summary>Who is at the other end of a named pipe of Windows.</summary>
public static partial class WindowsPipes
{
    /// <summary>The PID of the process that connected to a server's pipe, or null.</summary>
    public static int? ClientProcessId(SafePipeHandle pipe) => GetNamedPipeClientProcessId(pipe, out uint pid) ? (int)pid : null;

    /// <summary>The PID of the process that made the pipe a client is connected to, or null.</summary>
    public static int? ServerProcessId(SafePipeHandle pipe) => GetNamedPipeServerProcessId(pipe, out uint pid) ? (int)pid : null;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
}
