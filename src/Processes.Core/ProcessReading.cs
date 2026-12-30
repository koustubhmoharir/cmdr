using System.Globalization;
using System.Runtime.InteropServices;

namespace Processes.Core;

/// <summary>
/// What every source of a Linux system does with what it has read, however it was read: which values are read less often, how a
/// process is put together, and the names of users. A source has one, and uses it from one read at a time.
/// </summary>
internal sealed partial class ProcessReading
{
    /// <summary>PF_KTHREAD in the flags of stat.</summary>
    internal const long KernelThread = 0x00200000;

    private static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(10);

    // One clock for all sources, so that rates stay right when the list changes from one to another.
    internal static readonly long Origin = TimeProvider.System.GetTimestamp();

    private readonly Dictionary<uint, string> _users = [];
    private Dictionary<ProcessKey, Slow> _slow = [];
    private long? _slowReadAt;

    /// <summary>What rarely changes, so it is read less often than the rest.</summary>
    internal sealed class Slow
    {
        /// <summary>The name when it was read. Another name means that the process runs another program now.</summary>
        public required string Name;
        public IReadOnlyList<string>? Arguments;
        public string? Program;
        public string? User;
        public string? Service;
        public IReadOnlyList<int> Ports = [];
        public long? Swap;
        public long? PeakResident;

        /// <summary>The io file is not opened again before the next slow read: a refusal costs an exception.</summary>
        public bool IoRefused;

        public void SetProgram(string? target) =>
            Program = target?.EndsWith(" (deleted)", StringComparison.Ordinal) == true ? target[..^" (deleted)".Length] : target;
    }

    /// <summary>What is read about a process each time. A null value was withheld.</summary>
    /// <param name="Memory">The resident memory that is not shared, 0 when withheld.</param>
    internal readonly record struct Measured(long Memory, long? Resident, long? Virtual, (long Read, long Written)? Io)
    {
        public static Measured Of(ReadOnlySpan<byte> statm, long pageSize, (long Read, long Written)? io) =>
            ProcFile.ParseSizes(statm, pageSize) is { } sizes
                ? new(ProcFile.ParseStatm(statm, pageSize), sizes.Resident, sizes.Virtual, io)
                : new(0, null, null, io);
    }

    /// <summary>Begins a read. It changes nothing until it is finished, so a cancelled one leaves no trace.</summary>
    public Pass Start(bool everything, TimeProvider clock)
    {
        long now = clock.GetTimestamp();
        bool all = everything || _slowReadAt is not { } last || clock.GetElapsedTime(last, now) >= SlowInterval;
        return new Pass(this, now, clock.GetElapsedTime(Origin, now), all);
    }

    /// <summary>What /proc says about the whole system. A file that was not read, and a line it does not have, give null.</summary>
    internal static SystemFigures Figures(ReadOnlySpan<byte> meminfo, ReadOnlySpan<byte> pressure, ReadOnlySpan<byte> vmstat)
    {
        long? swapTotal = ProcFile.FindMemory(meminfo, "SwapTotal:"u8);
        long? swapFree = ProcFile.FindMemory(meminfo, "SwapFree:"u8);
        return new SystemFigures
        {
            Cache = ProcFile.FindMemory(meminfo, "Cached:"u8),
            Buffers = ProcFile.FindMemory(meminfo, "Buffers:"u8),
            Reclaimable = ProcFile.FindMemory(meminfo, "SReclaimable:"u8),
            SwapTotal = swapTotal,
            SwapUsed = swapTotal - swapFree,
            CommitUsed = ProcFile.FindMemory(meminfo, "Committed_AS:"u8),
            CommitLimit = ProcFile.FindMemory(meminfo, "CommitLimit:"u8),
            Pressure = ProcFile.ParsePressure(pressure),
            OutOfMemoryEnds = ProcFile.ParseOutOfMemoryEnds(vmstat),
        };
    }

    /// <summary>The memory in use and in total, in bytes, of /proc/meminfo.</summary>
    internal static (long Used, long Total) Memory(ReadOnlySpan<byte> meminfo)
    {
        long total = ProcFile.ParseMemory(meminfo, "MemTotal:"u8);
        return (Math.Max(0, total - ProcFile.ParseMemory(meminfo, "MemAvailable:"u8)), total);
    }

    internal sealed class Pass(ProcessReading reading, long now, TimeSpan at, bool all)
    {
        private readonly List<ProcessInfo> _processes = [];
        private readonly Dictionary<ProcessKey, Slow> _slow = [];
        private readonly List<(int Index, List<long> Inodes)> _sockets = [];

        private int _threads;

        /// <summary>For each process there is, the kernel's threads too.</summary>
        public void CountThreads(in ProcFile.Stat stat) => _threads += stat.Threads;

        /// <summary>Every process has its slow values read again.</summary>
        public bool All => all;

        /// <summary>Whether a process that was added has sockets, so that the listening ones are wanted.</summary>
        public bool HasSockets => _sockets.Count > 0;

        /// <summary>The slow values of a process from before, or null when they must be read.</summary>
        public Slow? Kept(ProcessKey key, string name) =>
            !all && reading._slow.TryGetValue(key, out var known) && known.Name == name ? known : null;

        public void Add(in ProcFile.Stat stat, ProcessKey key, in Measured measured, Slow slow, long? boot, long ticksPerSecond)
        {
            _slow[key] = slow;
            _processes.Add(new ProcessInfo
            {
                Key = key,
                ParentPid = stat.ParentPid,
                Name = stat.Name,
                Arguments = stat.State == 'Z' ? null : slow.Arguments,
                Program = slow.Program,
                User = slow.User,
                StartTime = boot is { } seconds
                    ? DateTimeOffset.FromUnixTimeSeconds(seconds) + Ticks(stat.StartTicks, ticksPerSecond)
                    : null,
                Cpu = Ticks(stat.CpuTicks, ticksPerSecond),
                Memory = measured.Memory,
                Resident = measured.Resident,
                PeakResident = slow.PeakResident,
                Virtual = measured.Virtual,
                Swap = slow.Swap,
                PageFaults = stat.Faults,
                KernelTime = Ticks(stat.SystemTicks, ticksPerSecond),
                UserTime = Ticks(stat.UserTicks, ticksPerSecond),
                Priority = stat.Nice,
                Session = stat.Session,
                Read = measured.Io?.Read,
                Written = measured.Io?.Written,
                Disk = measured.Io is { } io ? io.Read + io.Written : null,
                Threads = stat.Threads,
                Exited = stat.State is 'Z' or 'X',
                Service = slow.Service,
                Ports = slow.Ports,
            });
        }

        /// <summary>The sockets of the process that was added last, when its slow values were read just now.</summary>
        public void Sockets(List<long> inodes)
        {
            if (inodes.Count > 0)
                _sockets.Add((_processes.Count - 1, inodes));
        }

        /// <param name="listening">The listening sockets, as inode and port.</param>
        public ProcessSnapshot Finish(IReadOnlyDictionary<long, int> listening, int processors, long used, long total, SystemFigures system)
        {
            foreach (var (index, inodes) in _sockets)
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
                _slow[_processes[index].Key].Ports = sorted;
                _processes[index] = _processes[index] with { Ports = sorted };
            }

            reading._slow = _slow;
            if (all)
                reading._slowReadAt = now;

            _processes.Sort(static (a, b) => a.Key.Pid.CompareTo(b.Key.Pid));
            return new ProcessSnapshot(at, _processes, Math.Max(1, processors), used, total) { System = system with { Threads = _threads } };
        }
    }

    private static TimeSpan Ticks(long ticks, long perSecond) => TimeSpan.FromTicks((long)((Int128)ticks * TimeSpan.TicksPerSecond / perSecond));

    public string UserName(uint uid)
    {
        lock (_users)
        {
            if (!_users.TryGetValue(uid, out string? name))
                _users[uid] = name = LookupUser(uid) ?? uid.ToString(CultureInfo.InvariantCulture);
            return name;
        }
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

    /// <summary>The clock ticks in a second of the system this runs on.</summary>
    internal static long TicksPerSecond()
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
