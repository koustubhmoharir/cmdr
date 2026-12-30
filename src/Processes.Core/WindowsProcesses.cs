using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Processes.Core;

/// <summary>The calls that <see cref="WindowsProcesses"/> makes. A null answer is a refusal or a failure of that one thing.</summary>
internal interface IWindowsSystem
{
    string ComputerName { get; }

    /// <summary>SystemProcessInformation. The buffer is used again by the next call. A failure is an exception.</summary>
    WindowsBuffer ProcessList();

    /// <summary>Opens a process to ask about it, and with <paramref name="memory"/> to read its memory too.</summary>
    /// <param name="gone">There is no such process.</param>
    IWindowsProcess? Open(int pid, bool memory, out bool gone);

    /// <summary>The device path of a process's program, without opening the process.</summary>
    string? ImagePath(int pid);

    /// <summary>The processors of all processor groups.</summary>
    int Processors();

    /// <summary>A MEMORYSTATUSEX, or empty.</summary>
    ReadOnlySpan<byte> MemoryStatus();

    /// <summary>A PERFORMANCE_INFORMATION, or empty.</summary>
    ReadOnlySpan<byte> Performance();

    WindowsBuffer? PageFiles();

    /// <summary>The active services, in as many parts as they came.</summary>
    IReadOnlyList<(WindowsBuffer Buffer, int Count)>? Services();

    /// <summary>The table of listening sockets with their owners.</summary>
    byte[]? Listeners(bool v6);

    /// <summary>The device of each drive letter, as "C:".</summary>
    IReadOnlyList<(string Drive, string Device)> Drives();

    /// <summary>The domain and name of a SID. It can wait for a domain server.</summary>
    (string Domain, string Name)? Account(byte[] sid);

    /// <summary>The titles of the visible top-level windows of a process.</summary>
    IReadOnlyList<string> WindowTitles(int pid);
}

/// <summary>An open process. While it is open its PID gets no other owner.</summary>
internal interface IWindowsProcess : IDisposable
{
    long? CreateTime();

    bool Ended();

    string? CommandLine();

    byte[]? UserSid();

    /// <summary>The path of the program, with its drive.</summary>
    string? ImagePath();

    /// <summary>The working folder, of a 64-bit process that was opened for its memory.</summary>
    string? WorkingFolder();
}

/// <summary>
/// Reads the processes of Windows, for 64-bit termex only. The idle process is left out. Command line, user and program are read
/// once for each process, as they do not change, and a refusal is kept too until a read of everything.
/// </summary>
public sealed class WindowsProcesses : ILearningSource
{
    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(10);

    private readonly IWindowsSystem _system;

    // What a SID is shown as: the name once it is known, else the SID.
    private readonly ConcurrentDictionary<string, string> _users = new();

    // What another has read of processes. Added to by any thread, and dropped by Read when a process has ended.
    private readonly ConcurrentDictionary<ProcessKey, LearnedProcess> _learned = new();

    // Used by Read only, which is called one at a time.
    private Dictionary<ProcessKey, Kept> _kept = [];
    private Dictionary<int, string> _services = [];
    private Dictionary<int, SortedSet<int>> _ports = [];
    private IReadOnlyList<(string Drive, string Device)>? _drives;
    private long? _slowReadAt;

    public WindowsProcesses() : this(Supported()) { }

    internal WindowsProcesses(IWindowsSystem system) => _system = system;

    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Runs the lookup of a user's name away from the read.</summary>
    internal Action<Action> Background { get; init; } = work => Task.Run(work);

    private static IWindowsSystem Supported() =>
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.Arm64
            ? new WindowsSystem()
            : throw new PlatformNotSupportedException("Processes are read by the 64-bit termex on Windows only.");

    private sealed class Kept
    {
        public string? CommandLine;
        public IReadOnlyList<string>? Arguments;
        public string? Sid;
        public string? Program;

        public Kept Copy() => (Kept)MemberwiseClone();
    }

    /// <summary>The name of a user as the list shows it.</summary>
    public static string UserName(string computer, string domain, string name) =>
        domain.Length == 0 || domain.Equals(computer, StringComparison.OrdinalIgnoreCase) ? name : $@"{domain}\{name}";

    public void Learn(IReadOnlyList<LearnedProcess> learned)
    {
        foreach (var process in learned)
        {
            _learned.AddOrUpdate(process.Key, process, (_, known) => known with
            {
                CommandLine = known.CommandLine ?? process.CommandLine,
                User = known.User ?? process.User,
                Program = known.Program ?? process.Program,
            });
        }
    }

    public ProcessSnapshot Read(bool everything, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        long now = Clock.GetTimestamp();
        var rows = WindowsParsers.Processes(_system.ProcessList());
        var drives = everything ? null : _drives;

        var kept = new Dictionary<ProcessKey, Kept>(rows.Count);
        bool added = false;
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            var key = new ProcessKey("", row.Pid, row.Created);
            if (!_kept.TryGetValue(key, out var known))
            {
                added = true;
                kept[key] = ReadOnce(key, new Kept(), ref drives);
            }
            else
            {
                // A copy, so that a cancelled read leaves no trace.
                kept[key] = everything && (known.CommandLine is null || known.Sid is null || known.Program is null)
                    ? ReadOnce(key, known.Copy(), ref drives)
                    : known;
            }
        }

        var services = _services;
        var ports = _ports;
        bool slow = everything || added || _slowReadAt is not { } last || Clock.GetElapsedTime(last, now) >= SlowInterval;
        if (slow)
        {
            ct.ThrowIfCancellationRequested();
            services = Services();
            ports = Ports();
        }

        var processes = new List<ProcessInfo>(rows.Count);
        foreach (var row in rows)
        {
            var key = new ProcessKey("", row.Pid, row.Created);
            var own = kept[key];
            var info = new ProcessInfo
            {
                Key = key,
                ParentPid = row.ParentPid,
                Name = row.Name,
                Arguments = own.Arguments,
                CommandLine = own.CommandLine,
                Program = own.Program,
                User = own.Sid is { } sid ? _users.GetValueOrDefault(sid, sid) : null,
                StartTime = StartTime(row.Created),
                Cpu = new TimeSpan(row.UserTime + row.KernelTime),
                UserTime = new TimeSpan(row.UserTime),
                KernelTime = new TimeSpan(row.KernelTime),
                Memory = row.PrivateWorkingSet,
                Resident = row.WorkingSet,
                PeakResident = row.PeakWorkingSet,
                Commit = row.Commit,
                PeakCommit = row.PeakCommit,
                Virtual = row.Virtual,
                PagedPool = row.PagedPool,
                NonpagedPool = row.NonpagedPool,
                PageFaults = row.PageFaults,
                Handles = row.Handles,
                Priority = row.Priority,
                Session = row.Session,
                Read = row.Read,
                Written = row.Written,
                Disk = row.Read + row.Written,
                Threads = row.Threads,
                Service = services.GetValueOrDefault(row.Pid),
                Ports = ports.TryGetValue(row.Pid, out var listening) ? [.. listening] : [],
            };
            processes.Add(_learned.TryGetValue(key, out var learned) ? learned.Fill(info) : info);
        }

        processes.Sort(static (a, b) => a.Key.Pid.CompareTo(b.Key.Pid));
        var (used, total) = WindowsParsers.Memory(_system.MemoryStatus());
        var figures = (WindowsParsers.Performance(_system.Performance()) ?? new SystemFigures()) with { PageFiles = PageFiles() };
        int processors = Math.Max(1, _system.Processors());
        ct.ThrowIfCancellationRequested();

        _kept = kept;
        foreach (var key in _learned.Keys)
        {
            if (!kept.ContainsKey(key))
                _learned.TryRemove(key, out _);
        }

        _drives = drives;
        _services = services;
        _ports = ports;
        if (slow)
            _slowReadAt = now;

        return new ProcessSnapshot(Clock.GetElapsedTime(ProcessReading.Origin, now), processes, processors, used, total)
        {
            System = figures,
            DiskIsAllIo = true,
        };
    }

    public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct)
    {
        if (key.System.Length != 0)
            return null;

        ct.ThrowIfCancellationRequested();
        var process = _system.Open(key.Pid, memory: true, out bool gone) ?? (gone ? null : _system.Open(key.Pid, memory: false, out gone));
        using (process)
        {
            // Without the right to open it nothing is known about it, and nothing can be read by a PID that is not held.
            if (process is null)
                return gone ? null : new ProcessDetails(null, null) { FilesUnsupported = true };

            if (process.CreateTime() != key.Started || process.Ended())
                return null;

            return new ProcessDetails(process.WorkingFolder(), null)
            {
                FilesUnsupported = true,
                Windows = _system.WindowTitles(key.Pid),
            };
        }
    }

    // What is not known yet of what does not change.
    private Kept ReadOnce(ProcessKey key, Kept kept, ref IReadOnlyList<(string Drive, string Device)>? drives)
    {
        using var process = _system.Open(key.Pid, memory: false, out bool gone);
        if (gone)
            return kept;

        if (process is not null)
        {
            // Another process has the PID now, and what it says is not about this one.
            if (process.CreateTime() != key.Started)
                return kept;

            if (kept.CommandLine is null && process.CommandLine() is { Length: > 0 } line)
            {
                kept.CommandLine = line;
                kept.Arguments = WindowsParsers.Arguments(line);
            }

            if (kept.Sid is null && process.UserSid() is { } bytes && WindowsParsers.Sid(bytes) is { } sid)
            {
                kept.Sid = sid;
                LookUp(sid, bytes);
            }

            kept.Program ??= process.ImagePath();
        }

        if (kept.Program is null && _system.ImagePath(key.Pid) is { } device && device.StartsWith('\\'))
            kept.Program = WindowsParsers.DrivePath(device, drives ??= _system.Drives());

        return kept;
    }

    // Once for each SID. A failure leaves the SID to be shown.
    private void LookUp(string sid, byte[] bytes)
    {
        if (!_users.TryAdd(sid, sid))
            return;

        string computer = _system.ComputerName;
        Background(() =>
        {
            if (_system.Account(bytes) is var (domain, name) && name.Length > 0)
                _users[sid] = UserName(computer, domain, name);
        });
    }

    private Dictionary<int, string> Services()
    {
        if (_system.Services() is not { } parts)
            return [];

        var services = new List<(int Pid, string Name)>();
        foreach (var (buffer, count) in parts)
            WindowsParsers.Services(buffer, count, services);
        return services.GroupBy(service => service.Pid)
            .ToDictionary(group => group.Key, group => string.Join(", ", group.Select(service => service.Name).Order(StringComparer.OrdinalIgnoreCase)));
    }

    private Dictionary<int, SortedSet<int>> Ports()
    {
        var ports = new Dictionary<int, SortedSet<int>>();
        foreach (bool v6 in (ReadOnlySpan<bool>)[false, true])
        {
            if (_system.Listeners(v6) is { } table)
                WindowsParsers.Listeners(table, v6, ports);
        }

        return ports;
    }

    private IReadOnlyList<PageFile>? PageFiles()
    {
        if (_system.PageFiles() is not { } buffer)
            return null;

        try
        {
            return WindowsParsers.PageFiles(buffer, Environment.SystemPageSize);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static DateTimeOffset? StartTime(long fileTime) =>
        fileTime > 0 && fileTime <= DateTime.MaxValue.ToFileTimeUtc() ? new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime)) : null;
}
