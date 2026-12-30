namespace Processes.Core;

/// <summary>
/// One process for as long as it lives. The start time tells it from a later process with the same PID.
/// </summary>
/// <param name="System">Where it runs: empty for the system termex runs on, else the name of a WSL distro.</param>
/// <param name="Pid">Its PID in that system.</param>
/// <param name="Started">Its start time in the units of that system, only to be compared: clock ticks since boot on Linux.</param>
public readonly record struct ProcessKey(string System, int Pid, long Started);

/// <summary>What one read says about a process. A null value is one that the system withholds.</summary>
public sealed record ProcessInfo
{
    public required ProcessKey Key { get; init; }

    public required int ParentPid { get; init; }

    /// <summary>The name the system has for the process. On Linux it is cut to 15 bytes, and a program can change it.</summary>
    public required string Name { get; init; }

    /// <summary>The program and its arguments, or null when they are withheld or there are none.</summary>
    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>The path of the program file.</summary>
    public string? Program { get; init; }

    public string? User { get; init; }

    public DateTimeOffset? StartTime { get; init; }

    /// <summary>The processor time used since the start.</summary>
    public required TimeSpan Cpu { get; init; }

    /// <summary>The bytes of memory that ending the process would free.</summary>
    public required long Memory { get; init; }

    /// <summary>The bytes of all its pages in memory, the shared ones too.</summary>
    public long? Resident { get; init; }

    public long? PeakResident { get; init; }

    /// <summary>The bytes the system has promised it, in memory or the page file.</summary>
    public long? Commit { get; init; }

    public long? PeakCommit { get; init; }

    public long? Swap { get; init; }

    /// <summary>The bytes of address space in use.</summary>
    public long? Virtual { get; init; }

    public long? PagedPool { get; init; }

    public long? NonpagedPool { get; init; }

    public long? PageFaults { get; init; }

    public int? Handles { get; init; }

    public TimeSpan? KernelTime { get; init; }

    public TimeSpan? UserTime { get; init; }

    /// <summary>The base priority on Windows, the nice value on Linux.</summary>
    public int? Priority { get; init; }

    public int? Session { get; init; }

    /// <summary>The bytes read since the start, see <see cref="ProcessSnapshot.DiskIsAllIo"/>.</summary>
    public long? Read { get; init; }

    public long? Written { get; init; }

    /// <summary><see cref="Read"/> and <see cref="Written"/> together.</summary>
    public long? Disk { get; init; }

    /// <summary>The command line as one text, exactly as Windows has it. <see cref="Arguments"/> are its parts.</summary>
    public string? CommandLine { get; init; }

    public int Threads { get; init; }

    /// <summary>It has ended, and is listed only until its parent takes notice. No signal reaches it any more.</summary>
    public bool Exited { get; init; }

    /// <summary>The service the process belongs to, without ".service".</summary>
    public string? Service { get; init; }

    /// <summary>The TCP ports it listens on, sorted, each once.</summary>
    public IReadOnlyList<int> Ports { get; init; } = [];
}

/// <summary>One read of a system.</summary>
/// <param name="At">When it was read, on a clock that only goes forward.</param>
/// <param name="Processes">The processes, without the kernel's threads.</param>
/// <param name="Processors">The number of processors the CPU shares are of.</param>
/// <param name="MemoryUsed">The bytes of memory in use, without what the system would give back at once.</param>
public sealed record ProcessSnapshot(TimeSpan At, IReadOnlyList<ProcessInfo> Processes, int Processors, long MemoryUsed, long MemoryTotal)
{
    public SystemFigures System { get; init; } = new();

    /// <summary>What was read and written counts all input and output, the network and pipes too.</summary>
    public bool DiskIsAllIo { get; init; }

    /// <summary>
    /// This read, with what it has withheld taken from another read of the same system. Root in a container can be refused what the owner of a
    /// process may read.
    /// </summary>
    public ProcessSnapshot FilledFrom(ProcessSnapshot other)
    {
        var known = other.Processes.ToDictionary(info => info.Key);
        return this with
        {
            Processes = [.. Processes.Select(info => !known.TryGetValue(info.Key, out var more) || info.Exited ? info : info with
            {
                Arguments = info.Arguments ?? more.Arguments,
                Program = info.Program ?? more.Program,
                User = info.User ?? more.User,
                Read = info.Read ?? more.Read,
                Written = info.Written ?? more.Written,
                Disk = info.Disk ?? more.Disk,
                Swap = info.Swap ?? more.Swap,
                PeakResident = info.PeakResident ?? more.PeakResident,
                CommandLine = info.CommandLine ?? more.CommandLine,
                Service = info.Service ?? more.Service,
                Ports = info.Ports.Count > 0 ? info.Ports : more.Ports,
            })],
        };
    }
}

/// <summary>The figures of a whole system. Sizes are in bytes. A null value is one that was not read or that the system does not have.</summary>
public sealed record SystemFigures
{
    public long? CommitUsed { get; init; }

    public long? CommitLimit { get; init; }

    public long? CommitPeak { get; init; }

    /// <summary>Whether the system refuses memory beyond <see cref="CommitLimit"/>, or null when not known. Read on Linux only.</summary>
    public bool? CommitEnforced { get; init; }

    public long? Cache { get; init; }

    public long? Buffers { get; init; }

    /// <summary>The kernel memory that it gives back when it is wanted.</summary>
    public long? Reclaimable { get; init; }

    public long? KernelPaged { get; init; }

    public long? KernelNonpaged { get; init; }

    public long? SwapUsed { get; init; }

    public long? SwapTotal { get; init; }

    public IReadOnlyList<PageFile>? PageFiles { get; init; }

    public int? Handles { get; init; }

    public int? Threads { get; init; }

    /// <summary>How often the kernel ended a process for want of memory, since boot.</summary>
    public long? OutOfMemoryEnds { get; init; }

    public MemoryPressure? Pressure { get; init; }
}

public sealed record PageFile(string Path, long Size, long Used, long Peak);

/// <summary>The time programs waited for memory.</summary>
/// <param name="Some">When at least one waited.</param>
/// <param name="Full">When all that wanted to run waited.</param>
public sealed record MemoryPressure(PressureShares Some, PressureShares Full);

/// <summary>The percentage of the last 10, 60 and 300 seconds, and the time since boot.</summary>
public sealed record PressureShares(double Last10, double Last60, double Last300, TimeSpan Total);

/// <summary>What is read for one process only, when its details are shown.</summary>
/// <param name="Folder">Its working folder, or null when withheld.</param>
/// <param name="Files">The files, sockets and pipes it has open, or null when withheld.</param>
public sealed record ProcessDetails(string? Folder, IReadOnlyList<string>? Files)
{
    /// <summary>The open files are not read on this system, so none are missing for want of rights.</summary>
    public bool FilesUnsupported { get; init; }

    /// <summary>The titles of its visible top-level windows.</summary>
    public IReadOnlyList<string> Windows { get; init; } = [];

    /// <summary>These details, with what they have withheld taken from others of the same process.</summary>
    public ProcessDetails FilledFrom(ProcessDetails? other) => this with
    {
        Folder = Folder ?? other?.Folder,
        Files = Files ?? other?.Files,
        Windows = Windows.Count > 0 ? Windows : other?.Windows ?? [],
    };
}

/// <summary>Reads the processes of one system.</summary>
public interface IProcessSource
{
    /// <summary>Reads all processes. It blocks, so it is called on a background thread, one call at a time.</summary>
    /// <param name="everything">Also read again now what is otherwise read less often: arguments, program, user, service and ports.</param>
    ProcessSnapshot Read(bool everything, CancellationToken ct);

    /// <summary>Reads the details of a process, or null when it has ended. Can be called during a <see cref="Read"/>.</summary>
    ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct);
}

/// <summary>A source that keeps what another has read of its processes.</summary>
public interface ILearningSource : IProcessSource
{
    /// <summary>Keeps what was read until the process ends. It never replaces what is known.</summary>
    void Learn(IReadOnlyList<LearnedProcess> learned);
}

/// <summary>A process as the list has it: its last read, and what follows from the reads before.</summary>
/// <param name="Title">What is running, see ProcessNames.</param>
/// <param name="CpuShare">Its share of the whole machine's processor time since the read before, from 0 to 100.</param>
/// <param name="DiskRate">Bytes read and written per second since the read before, or null when withheld.</param>
/// <param name="Ended">It was not in the last read. It is shown a little longer, and counts in no total.</param>
public sealed record ProcessRow(ProcessInfo Info, string Title, double CpuShare, double? DiskRate, bool Ended)
{
    public double? ReadRate { get; init; }

    public double? WriteRate { get; init; }

    public ProcessKey Key => Info.Key;
}

public enum ProcessView { Apps, Tree, Flat }

public enum ProcessSort { Cpu, Memory, Disk, Name, Pid, Command, Resident, Commit, Swap, Read, Written, User, CpuTime, Threads, Handles, Started }

/// <summary>A line of the list.</summary>
/// <param name="Process">The process. For an app it is the app's first process.</param>
/// <param name="IsApp">The line stands for all processes of an app, which are the lines below it when it is expanded.</param>
/// <param name="Children">The number of processes the line stands for besides <paramref name="Process"/>: an app's others, or all descendants in the tree.</param>
/// <param name="Expanded">Null when there is nothing to expand.</param>
/// <param name="CpuShare">The value to show and to sort by: a total for an app and for a collapsed tree line, else the process's own.</param>
public sealed record ProcessLine(ProcessRow Process, int Depth, bool IsApp, int Children, bool? Expanded, double CpuShare, long Memory, double? DiskRate)
{
    /// <summary>
    /// The listening ports to show, sorted, each once: the process's own, and for an app line and a collapsed tree line with
    /// children those of all live processes it stands for.
    /// </summary>
    public IReadOnlyList<int> Ports { get; init; } = Process.Info.Ports;

    /// <summary>
    /// A total as <see cref="Memory"/> is, or null when no process of it has one. Shared pages count in each process, so a total
    /// is more than what is in memory.
    /// </summary>
    public long? Resident { get; init; } = Process.Info.Resident;

    public long? Commit { get; init; } = Process.Info.Commit;

    public long? Swap { get; init; } = Process.Info.Swap;

    public double? ReadRate { get; init; } = Process.ReadRate;

    public double? WriteRate { get; init; } = Process.WriteRate;

    /// <summary>A total as <see cref="Memory"/> is.</summary>
    public TimeSpan CpuTime { get; init; } = Process.Info.Cpu;

    public int Threads { get; init; } = Process.Info.Threads;

    /// <summary>A total as <see cref="Resident"/> is.</summary>
    public int? Handles { get; init; } = Process.Info.Handles;

    /// <summary>The line stands for several processes, and not all have the user of <see cref="Process"/>, a withheld one too.</summary>
    public bool UsersDiffer { get; init; }
}
