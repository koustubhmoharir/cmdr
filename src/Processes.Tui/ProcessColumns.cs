using Processes.Core;

namespace Processes.Tui;

/// <summary>The columns of the list, which are also what it can be sorted by. Pure.</summary>
public static class ProcessColumns
{
    /// <summary>The columns from left to right.</summary>
    internal static readonly ProcessSort[] Screen =
    [
        ProcessSort.Name, ProcessSort.Cpu, ProcessSort.Memory, ProcessSort.Resident, ProcessSort.Commit, ProcessSort.Swap, ProcessSort.Disk,
        ProcessSort.Read, ProcessSort.Written, ProcessSort.CpuTime, ProcessSort.Threads, ProcessSort.Handles, ProcessSort.User,
        ProcessSort.Started, ProcessSort.Pid, ProcessSort.Command,
    ];

    /// <summary>The columns from the most important to the least. When space runs out, they go from the end.</summary>
    internal static readonly ProcessSort[] Importance =
    [
        ProcessSort.Name, ProcessSort.Cpu, ProcessSort.Memory, ProcessSort.Pid, ProcessSort.Commit, ProcessSort.Disk, ProcessSort.Resident,
        ProcessSort.User, ProcessSort.Command, ProcessSort.CpuTime, ProcessSort.Swap, ProcessSort.Threads, ProcessSort.Started,
        ProcessSort.Handles, ProcessSort.Read, ProcessSort.Written,
    ];

    /// <summary>Whether a column is on until the user says otherwise.</summary>
    public static bool ShownByDefault(ProcessSort column) => column is not (ProcessSort.Read or ProcessSort.Written);

    /// <summary>Whether any process has a value of the column. The system may not have the quantity at all.</summary>
    internal static bool Has(ProcessSort column, IReadOnlyList<ProcessRow> rows) => column switch
    {
        ProcessSort.Resident => rows.Any(row => row.Info.Resident is not null),
        ProcessSort.Commit => rows.Any(row => row.Info.Commit is not null),
        ProcessSort.Swap => rows.Any(row => row.Info.Swap is not null),
        ProcessSort.Disk => rows.Any(row => row.DiskRate is not null),
        ProcessSort.Read => rows.Any(row => row.ReadRate is not null),
        ProcessSort.Written => rows.Any(row => row.WriteRate is not null),
        ProcessSort.Handles => rows.Any(row => row.Info.Handles is not null),
        ProcessSort.User => rows.Any(row => row.Info.User is not null),
        ProcessSort.Started => rows.Any(row => row.Info.StartTime is not null),
        _ => true,
    };

    internal static string Name(ProcessSort column, bool windows) => column switch
    {
        ProcessSort.Cpu => "CPU %",
        ProcessSort.Memory => "Private",
        ProcessSort.Resident => windows ? "Working set" : "Resident",
        ProcessSort.Disk => windows ? "I/O" : "Disk",
        ProcessSort.CpuTime => "CPU time",
        ProcessSort.Pid => "PID",
        ProcessSort.Command => "Command line",
        _ => column.ToString(),
    };

    // The width holds the heading with its arrow and the longest usual value.
    internal static int Width(ProcessSort column) => column switch
    {
        ProcessSort.Cpu => 7,
        ProcessSort.Pid => 7,
        ProcessSort.Commit or ProcessSort.Swap => 8,
        ProcessSort.Resident or ProcessSort.CpuTime or ProcessSort.User => 10,
        ProcessSort.Started => 11,
        _ => 9,
    };

    internal static bool Right(ProcessSort column) => column is not (ProcessSort.Name or ProcessSort.User or ProcessSort.Command);

    /// <summary>The first direction of a sort: the most first for quantities and times, from A or 1 for names and the PID.</summary>
    internal static bool DescendingFirst(ProcessSort column) =>
        column is not (ProcessSort.Name or ProcessSort.User or ProcessSort.Command or ProcessSort.Pid);
}
