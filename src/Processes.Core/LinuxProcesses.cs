using System.Globalization;

namespace Processes.Core;

/// <summary>
/// Reads the processes of a Linux system from /proc, without the kernel's threads. A process that ends while it is read is left
/// out, and a file that is refused gives a null value. A missing or unreadable root is an exception.
/// </summary>
/// <param name="root">The folder that /proc is mounted on.</param>
public sealed class LinuxProcesses(string root = "/proc") : IProcessSource
{
    private readonly long _ticksPerSecond = ProcessReading.TicksPerSecond();
    private readonly ProcessReading _reading = new();

    // Used by Read only, which is called one at a time. ReadDetails can run beside it and has a buffer of its own.
    private byte[] _buffer = new byte[16 * 1024];

    // A setting of the system, read once. Null until it could be read.
    private bool? _commitEnforced;

    /// <summary>The clock of <see cref="ProcessSnapshot.At"/> and of the values that are read less often.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Runs between the reading of the details and the second check of the start time, for tests.</summary>
    internal Action? DetailsRead { get; init; }

    private enum Outcome { Read, Refused, Missing }

    public ProcessSnapshot Read(bool everything, CancellationToken ct)
    {
        var pass = _reading.Start(everything, Clock);
        var (boot, processors) = ProcFile.ParseSystemStat(ReadRequired("stat"));
        var meminfo = ReadRequired("meminfo");
        var (used, total) = ProcessReading.Memory(meminfo);
        _commitEnforced ??= ProcFile.ParseCommitEnforced(ReadOptional("sys/vm/overcommit_memory"));
        var system = ProcessReading.Figures(meminfo, ReadOptional("pressure/memory"), ReadOptional("vmstat")) with { CommitEnforced = _commitEnforced };

        var namespaces = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            ct.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(folder.AsSpan()), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                continue;

            if (!ReadProcess(folder, pid, boot, pass, out bool refreshed) || !refreshed)
                continue;

            if (LinkTarget(Path.Combine(folder, "ns", "net")) is { } space)
            {
                if (!namespaces.TryGetValue(space, out var members))
                    namespaces[space] = members = [];
                members.Add(pid);
            }

            if (Sockets(folder) is { } inodes)
                pass.Sockets(inodes);
        }

        var listening = pass.HasSockets ? Listening(namespaces.Values) : [];
        return pass.Finish(listening, processors, used, total, system);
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

    // False for a process that ended, a kernel thread, and one whose stat is refused: there is nothing to list it by.
    private bool ReadProcess(string folder, int pid, long? boot, ProcessReading.Pass pass, out bool refreshed)
    {
        refreshed = false;
        if (TryRead(Path.Combine(folder, "stat"), ref _buffer, out int length) != Outcome.Read
            || ProcFile.ParseStat(_buffer.AsSpan(0, length)) is not { } stat)
            return false;
        pass.CountThreads(stat);
        if ((stat.Flags & ProcessReading.KernelThread) != 0)
            return false;

        var outcome = TryRead(Path.Combine(folder, "statm"), ref _buffer, out length);
        if (outcome == Outcome.Missing)
            return false;
        var measured = outcome == Outcome.Read
            ? ProcessReading.Measured.Of(_buffer.AsSpan(0, length), Environment.SystemPageSize, null)
            : default;

        var key = new ProcessKey("", pid, stat.StartTicks);
        var slow = pass.Kept(key, stat.Name);
        refreshed = slow is null;
        slow ??= ReadSlow(folder, stat.Name);
        if (slow is null)
            return false;

        // A kernel without task accounting has no io file, so a missing one alone does not say that the process ended.
        if (!slow.IoRefused)
        {
            outcome = TryRead(Path.Combine(folder, "io"), ref _buffer, out length);
            if (outcome == Outcome.Read)
                measured = measured with { Io = ProcFile.ParseIo(_buffer.AsSpan(0, length)) };
            else if (outcome == Outcome.Refused)
                slow.IoRefused = true;
            else if (!File.Exists(Path.Combine(folder, "stat")))
                return false;
        }

        pass.Add(stat, key, measured, slow, boot, _ticksPerSecond);
        return true;
    }

    // All but the ports, which need the sockets of all processes. Null when the process ended.
    private ProcessReading.Slow? ReadSlow(string folder, string name)
    {
        var slow = new ProcessReading.Slow { Name = name };

        var outcome = TryRead(Path.Combine(folder, "cmdline"), ref _buffer, out int length);
        if (outcome == Outcome.Missing)
            return null;
        if (outcome == Outcome.Read)
            slow.Arguments = ProcFile.ParseCmdline(_buffer.AsSpan(0, length));

        outcome = TryRead(Path.Combine(folder, "status"), ref _buffer, out length);
        if (outcome == Outcome.Missing)
            return null;
        if (outcome == Outcome.Read)
        {
            (slow.Swap, slow.PeakResident) = ProcFile.ParseStatusMemory(_buffer.AsSpan(0, length));
            if (ProcFile.ParseUid(_buffer.AsSpan(0, length)) is { } uid)
                slow.User = _reading.UserName(uid);
        }

        outcome = TryRead(Path.Combine(folder, "cgroup"), ref _buffer, out length);
        if (outcome == Outcome.Read)
            slow.Service = ProcFile.ParseService(_buffer.AsSpan(0, length));
        else if (outcome == Outcome.Missing && !File.Exists(Path.Combine(folder, "stat")))
            return null;

        slow.SetProgram(LinkTarget(Path.Combine(folder, "exe")));
        return slow;
    }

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

    // Empty when it is not there or is refused.
    private byte[] ReadOptional(string name) =>
        TryRead(Path.Combine(root, name), ref _buffer, out int length) == Outcome.Read ? _buffer.AsSpan(0, length).ToArray() : [];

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
}
