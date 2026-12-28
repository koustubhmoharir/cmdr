using System.Globalization;
using System.Runtime.InteropServices;

namespace Processes.Core;

/// <summary>
/// Reads the processes of a Linux system from /proc, without the kernel's threads. A process that ends while it is read is left
/// out, and a file that is refused gives a null value. A missing or unreadable root is an exception.
/// </summary>
/// <param name="root">The folder that /proc is mounted on.</param>
public sealed partial class LinuxProcesses(string root = "/proc") : IProcessSource
{
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(10);
    private static readonly long Origin = TimeProvider.System.GetTimestamp();

    private readonly long _ticksPerSecond = TicksPerSecond();
    private readonly Dictionary<uint, string> _users = [];

    // Used by Read only, which is called one at a time. ReadDetails can run beside it and has a buffer of its own.
    private byte[] _buffer = new byte[16 * 1024];
    private Dictionary<ProcessKey, Slow> _slow = [];
    private long? _slowReadAt;

    /// <summary>The clock of <see cref="ProcessSnapshot.At"/> and of the values that are read less often.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Runs between the reading of the details and the second check of the start time, for tests.</summary>
    internal Action? DetailsRead { get; init; }

    // What rarely changes, so it is read less often than the rest.
    private sealed class Slow
    {
        /// <summary>The name when it was read. Another name means that the process runs another program now.</summary>
        public required string Name;
        public IReadOnlyList<string>? Arguments;
        public string? Program;
        public string? User;
        public string? Service;
        public IReadOnlyList<int> Ports = [];

        /// <summary>The io file is not opened again before the next slow read: a refusal costs an exception.</summary>
        public bool IoRefused;
    }

    // PF_KTHREAD in the flags of stat.
    private const long KernelThread = 0x00200000;

    private enum Outcome { Read, Refused, Missing }

    public ProcessSnapshot Read(bool everything, CancellationToken ct)
    {
        long now = Clock.GetTimestamp();
        var (boot, processors) = ProcFile.ParseSystemStat(ReadRequired("stat"));
        var memory = ReadRequired("meminfo");
        long total = ProcFile.ParseMemory(memory, "MemTotal:"u8);
        long used = Math.Max(0, total - ProcFile.ParseMemory(memory, "MemAvailable:"u8));

        bool all = everything || _slowReadAt is not { } last || Clock.GetElapsedTime(last, now) >= SlowInterval;

        var processes = new List<ProcessInfo>();
        var slow = new Dictionary<ProcessKey, Slow>();
        var sockets = new List<(int Index, List<long> Inodes)>();
        var namespaces = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(folder.AsSpan()), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                continue;

            if (ReadProcess(folder, pid, boot, all, out var known, out bool refreshed) is not { } info)
                continue;

            if (refreshed)
            {
                if (LinkTarget(Path.Combine(folder, "ns", "net")) is { } space)
                {
                    if (!namespaces.TryGetValue(space, out var members))
                        namespaces[space] = members = [];
                    members.Add(pid);
                }

                if (Sockets(folder) is { Count: > 0 } inodes)
                    sockets.Add((processes.Count, inodes));
            }

            slow[info.Key] = known;
            processes.Add(info);
        }

        if (sockets.Count > 0)
        {
            var listening = Listening(namespaces.Values);
            foreach (var (index, inodes) in sockets)
            {
                var ports = new SortedSet<int>();
                foreach (long inode in inodes)
                {
                    if (listening.TryGetValue(inode, out int port))
                        ports.Add(port);
                }

                if (ports.Count == 0)
                    continue;

                int[] sorted = [.. ports];
                slow[processes[index].Key].Ports = sorted;
                processes[index] = processes[index] with { Ports = sorted };
            }
        }

        _slow = slow;
        if (all)
            _slowReadAt = now;

        processes.Sort(static (a, b) => a.Key.Pid.CompareTo(b.Key.Pid));
        return new ProcessSnapshot(Clock.GetElapsedTime(Origin, now), processes, Math.Max(1, processors), used, total);
    }

    public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct)
    {
        if (key.System.Length != 0)
            return null;

        string folder = Path.Combine(root, key.Pid.ToString(CultureInfo.InvariantCulture));
        var buffer = new byte[1024];
        if (!IsStill(folder, key, ref buffer))
            return null;

        string? working = LinkTarget(Path.Combine(folder, "cwd"));
        IReadOnlyList<string>? files = null;
        if (Descriptors(folder) is { } descriptors)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var targets = new List<string>();
            foreach (var (_, path) in descriptors.OrderBy(d => d.Number))
            {
                ct.ThrowIfCancellationRequested();
                if (LinkTarget(path) is { } target && seen.Add(target))
                    targets.Add(target);
            }

            files = targets;
        }

        DetailsRead?.Invoke();
        return IsStill(folder, key, ref buffer) ? new ProcessDetails(working, files) : null;
    }

    private static bool IsStill(string folder, ProcessKey key, ref byte[] buffer) =>
        TryRead(Path.Combine(folder, "stat"), ref buffer, out int length) == Outcome.Read
        && ProcFile.ParseStat(buffer.AsSpan(0, length)) is { } stat && stat.StartTicks == key.Started;

    // Null for a process that ended, a kernel thread, and one whose stat is refused: there is nothing to list it by.
    private ProcessInfo? ReadProcess(string folder, int pid, long? boot, bool all, out Slow slow, out bool refreshed)
    {
        slow = null!;
        refreshed = false;
        if (TryRead(Path.Combine(folder, "stat"), ref _buffer, out int length) != Outcome.Read
            || ProcFile.ParseStat(_buffer.AsSpan(0, length)) is not { } stat
            || (stat.Flags & KernelThread) != 0)
            return null;

        var outcome = TryRead(Path.Combine(folder, "statm"), ref _buffer, out length);
        if (outcome == Outcome.Missing)
            return null;
        long memory = outcome == Outcome.Read ? ProcFile.ParseStatm(_buffer.AsSpan(0, length), Environment.SystemPageSize) : 0;

        var key = new ProcessKey("", pid, stat.StartTicks);
        refreshed = !_slow.TryGetValue(key, out var known) || all || known.Name != stat.Name;
        if (!refreshed)
            slow = known!;
        else if (ReadSlow(folder, stat.Name) is { } read)
            slow = read;
        else
            return null;

        // A kernel without task accounting has no io file, so a missing one alone does not say that the process ended.
        long? disk = null;
        if (!slow.IoRefused)
        {
            outcome = TryRead(Path.Combine(folder, "io"), ref _buffer, out length);
            if (outcome == Outcome.Read)
                disk = ProcFile.ParseIo(_buffer.AsSpan(0, length));
            else if (outcome == Outcome.Refused)
                slow.IoRefused = true;
            else if (!File.Exists(Path.Combine(folder, "stat")))
                return null;
        }

        return new ProcessInfo
        {
            Key = key,
            ParentPid = stat.ParentPid,
            Name = stat.Name,
            Arguments = stat.State == 'Z' ? null : slow.Arguments,
            Program = slow.Program,
            User = slow.User,
            StartTime = boot is { } seconds
                ? DateTimeOffset.FromUnixTimeSeconds(seconds) + Ticks(stat.StartTicks)
                : null,
            Cpu = Ticks(stat.CpuTicks),
            Memory = memory,
            Disk = disk,
            Threads = stat.Threads,
            Exited = stat.State is 'Z' or 'X',
            Service = slow.Service,
            Ports = slow.Ports,
        };
    }

    // All but the ports, which need the sockets of all processes. Null when the process ended.
    private Slow? ReadSlow(string folder, string name)
    {
        var slow = new Slow { Name = name };

        var outcome = TryRead(Path.Combine(folder, "cmdline"), ref _buffer, out int length);
        if (outcome == Outcome.Missing)
            return null;
        if (outcome == Outcome.Read)
            slow.Arguments = ProcFile.ParseCmdline(_buffer.AsSpan(0, length));

        outcome = TryRead(Path.Combine(folder, "status"), ref _buffer, out length);
        if (outcome == Outcome.Missing)
            return null;
        if (outcome == Outcome.Read && ProcFile.ParseUid(_buffer.AsSpan(0, length)) is { } uid)
            slow.User = UserName(uid);

        outcome = TryRead(Path.Combine(folder, "cgroup"), ref _buffer, out length);
        if (outcome == Outcome.Read)
            slow.Service = ProcFile.ParseService(_buffer.AsSpan(0, length));
        else if (outcome == Outcome.Missing && !File.Exists(Path.Combine(folder, "stat")))
            return null;

        string? program = LinkTarget(Path.Combine(folder, "exe"));
        slow.Program = program?.EndsWith(" (deleted)", StringComparison.Ordinal) == true ? program[..^" (deleted)".Length] : program;
        return slow;
    }

    private TimeSpan Ticks(long ticks) => TimeSpan.FromTicks((long)((Int128)ticks * TimeSpan.TicksPerSecond / _ticksPerSecond));

    // The descriptors of a process, or null when they are refused or the process ended.
    private static List<(int Number, string Path)>? Descriptors(string folder)
    {
        try
        {
            var result = new List<(int, string)>();
            foreach (string path in Directory.EnumerateFileSystemEntries(Path.Combine(folder, "fd")))
            {
                if (int.TryParse(Path.GetFileName(path.AsSpan()), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                    result.Add((number, path));
            }

            return result;
        }
        catch (Exception ex) when (IsRefused(ex) || IsGone(ex))
        {
            return null;
        }
    }

    private static List<long>? Sockets(string folder)
    {
        if (Descriptors(folder) is not { } descriptors)
            return null;

        var inodes = new List<long>();
        foreach (var (_, path) in descriptors)
        {
            if (LinkTarget(path) is { } target && ProcFile.ParseSocket(target) is { } inode)
                inodes.Add(inode);
        }

        return inodes;
    }

    // The tables of each network namespace, read through the first of its processes that still has them.
    private Dictionary<long, int> Listening(IEnumerable<List<int>> namespaces)
    {
        var ports = new Dictionary<long, int>();
        foreach (var members in namespaces)
        {
            foreach (int pid in members)
            {
                string net = Path.Combine(root, pid.ToString(CultureInfo.InvariantCulture), "net");
                bool read = false;
                foreach (string table in (ReadOnlySpan<string>)["tcp", "tcp6"])
                {
                    if (TryRead(Path.Combine(net, table), ref _buffer, out int length) != Outcome.Read)
                        continue;

                    ProcFile.ParseListening(_buffer.AsSpan(0, length), ports);
                    read = true;
                }

                if (read)
                    break;
            }
        }

        return ports;
    }

    private ReadOnlySpan<byte> ReadRequired(string name)
    {
        string path = Path.Combine(root, name);
        if (TryRead(path, ref _buffer, out int length) != Outcome.Read)
            throw new IOException($"Cannot read {path}.");

        // A copy, as two of these are in use at once.
        return _buffer.AsSpan(0, length).ToArray();
    }

    // Null when the link is refused or not there.
    private static string? LinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception ex) when (IsRefused(ex) || IsGone(ex))
        {
            return null;
        }
    }

    // The files of /proc report no length, so this reads until nothing more comes.
    private static Outcome TryRead(string path, ref byte[] buffer, out int length)
    {
        length = 0;
        try
        {
            using var file = File.OpenHandle(path);
            while (true)
            {
                if (length == buffer.Length)
                    Array.Resize(ref buffer, buffer.Length * 2);

                int read = RandomAccess.Read(file, buffer.AsSpan(length), length);
                if (read == 0)
                    return Outcome.Read;
                length += read;
            }
        }
        catch (Exception ex) when (IsRefused(ex))
        {
            return Outcome.Refused;
        }
        catch (Exception ex) when (IsGone(ex))
        {
            return Outcome.Missing;
        }
    }

    // .NET puts the errno of a failed call on Unix in the HResult of the IOException.
    internal static bool IsRefused(Exception ex) =>
        ex is UnauthorizedAccessException || ex is IOException { HResult: 1 or 13 };

    internal static bool IsGone(Exception ex) =>
        ex is FileNotFoundException or DirectoryNotFoundException || ex is IOException { HResult: 3 };

    private string UserName(uint uid)
    {
        if (!_users.TryGetValue(uid, out string? name))
            _users[uid] = name = LookupUser(uid) ?? uid.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    private static unsafe string? LookupUser(uint uid)
    {
        if (!OperatingSystem.IsLinux())
            return null;

        const int rangeError = 34;
        for (int size = 1024; size <= 1 << 20; size *= 2)
        {
            var buffer = new byte[size];
            fixed (byte* start = buffer)
            {
                int status = GetPasswordEntry(uid, out var entry, start, (nuint)size, out nint found);
                if (status != rangeError)
                    return status == 0 && found != 0 ? Marshal.PtrToStringUTF8(entry.Name) : null;
            }
        }

        return null;
    }

    private static long TicksPerSecond()
    {
        const int clockTicks = 2; // _SC_CLK_TCK
        long ticks = OperatingSystem.IsLinux() ? SystemConfiguration(clockTicks) : 0;
        return ticks > 0 ? ticks : 100;
    }

    /// <summary>The fields of <c>struct passwd</c> at their C layout. Only the name is read.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PasswordEntry
    {
        public nint Name;
        public nint Password;
        public uint Uid;
        public uint Gid;
        public nint Gecos;
        public nint Directory;
        public nint Shell;
    }

    [LibraryImport("libc", EntryPoint = "getpwuid_r")]
    private static unsafe partial int GetPasswordEntry(uint uid, out PasswordEntry entry, byte* buffer, nuint length, out nint result);

    [LibraryImport("libc", EntryPoint = "sysconf")]
    private static partial nint SystemConfiguration(int name);
}
