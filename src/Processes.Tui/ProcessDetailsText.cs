using System.Globalization;
using System.Text;
using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

/// <summary>The text of the details of a process. Pure.</summary>
public static class ProcessDetailsText
{
    private const string Withheld = "withheld";
    private const string Bars = "▁▂▃▄▅▆▇█";

    /// <summary>
    /// The details, one value on a line, in groups. A value that the system does not give has no line, and a withheld one says so.
    /// </summary>
    /// <param name="row">The process.</param>
    /// <param name="rows">All processes, to name the parents.</param>
    /// <param name="details">What was read for this process only.</param>
    /// <param name="history">The CPU share and memory of its last reads, oldest first.</param>
    /// <param name="now">The time the age is counted from.</param>
    /// <param name="zone">The time zone the start time is shown in.</param>
    /// <param name="windows">The process is one of Windows, which has other names for some values.</param>
    public static string Build(ProcessRow row, IReadOnlyList<ProcessRow> rows, ProcessDetails details,
        IReadOnlyList<(double Cpu, long Memory)> history, DateTimeOffset now, TimeZoneInfo zone, bool windows = false)
    {
        var info = row.Info;
        var groups = new List<StringBuilder>();
        var text = new StringBuilder();
        void Line(string label, string value) => text.Append(label.PadRight(16)).Append(value).Append('\n');
        void Group()
        {
            if (text.Length > 0) groups.Add(text);
            text = new StringBuilder();
        }

        void Number(string label, long? value)
        {
            if (value is { } number) Line(label, number.ToString(CultureInfo.InvariantCulture));
        }

        void Bytes(string label, long? value, long? highest = null)
        {
            if (value is not { } bytes) return;
            Line(label, highest is { } peak ? $"{ProcessFormat.Size(bytes)} (highest {ProcessFormat.Size(peak)})" : ProcessFormat.Size(bytes));
        }

        // What it is.
        if (info.Exited) Line("State", "exited, waiting for its parent to take notice");
        else Line("Command", info.CommandLine is { } command ? TextWidth.Clean(command)
            : info.Arguments is { } arguments ? ProcessFormat.Command(arguments) : Withheld);
        Line("Program", info.Program is { } program ? TextWidth.Clean(program) : Withheld);
        Line("Folder", details.Folder is { } folder ? TextWidth.Clean(folder) : Withheld);
        for (int i = 0; i < details.Windows.Count; i++) Line(i == 0 ? "Window" : "", TextWidth.Clean(details.Windows[i]));
        Line("User", info.User is { } user ? TextWidth.Clean(user) : Withheld);
        if (info.Service is { Length: > 0 } service) Line("Service", TextWidth.Clean(service));
        Number("Session", info.Session);
        Group();

        Line("PID", info.Key.Pid.ToString(CultureInfo.InvariantCulture));
        Line("Parent PID", info.ParentPid.ToString(CultureInfo.InvariantCulture));
        if (Parents(row, rows) is { Count: > 0 } parents) Line("Parents", TextWidth.Clean(string.Join(" › ", parents)));
        if (info.StartTime is { } started)
        {
            var local = TimeZoneInfo.ConvertTime(started, zone);
            Line("Started", $"{local.ToString("dd-MMM-yyyy HH:mm", CultureInfo.InvariantCulture)} ({Ago(now - started)})");
        }

        if (info.Threads > 0) Number("Threads", info.Threads);
        Number("Handles", info.Handles);
        Number(windows ? "Priority" : "Nice", info.Priority);
        Group();

        Bytes("Private", info.Memory);
        Bytes(windows ? "Working set" : "Resident", info.Resident, info.PeakResident);
        Bytes("Commit", info.Commit, info.PeakCommit);
        Bytes("Swap", info.Swap);
        Bytes("Virtual", info.Virtual);
        Bytes("Paged pool", info.PagedPool);
        Bytes("Nonpaged pool", info.NonpagedPool);
        Number("Page faults", info.PageFaults);
        Group();

        Line("CPU", ProcessFormat.Percent(row.CpuShare) + "%");
        Line("CPU time", ProcessFormat.Time(info.Cpu));
        if (info.UserTime is { } own) Line("User time", ProcessFormat.Time(own));
        if (info.KernelTime is { } kernel) Line("Kernel time", ProcessFormat.Time(kernel));
        Group();

        string disk = windows ? "I/O" : "Disk";
        // Not "withheld": the button of the details reads no disk use, so it would stay after it.
        if (row.DiskRate is null && info.Read is null && info.Written is null) Line(disk, "—");
        else
        {
            if (row.DiskRate is { } rate) Line(disk, rate < 1 ? "–" : ProcessFormat.Rate(rate));
            Bytes("Read", info.Read);
            Bytes("Written", info.Written);
        }

        Group();

        if (info.Ports.Count > 0) Line("Ports", string.Join(", ", info.Ports));
        Group();

        if (history.Count > 0)
        {
            double cpu = history.Max(read => read.Cpu);
            long memory = history.Max(read => read.Memory);
            Line("CPU history", $"{Graph(history.Select(read => read.Cpu), cpu)}  highest {ProcessFormat.Percent(cpu)}%");
            Line("Memory history", $"{Graph(history.Select(read => (double)read.Memory), memory)}  highest {ProcessFormat.Size(memory)}");
        }

        Group();

        if (details.Files is { } files)
        {
            text.Append($"Open files ({files.Count})\n");
            foreach (string file in files) text.Append(TextWidth.Clean(file)).Append('\n');
        }
        else Line("Open files", details.FilesUnsupported ? "not read on Windows" : Withheld);

        Group();

        return string.Join("\n", groups.Select(group => group.ToString())).TrimEnd('\n');
    }

    private static string Graph(IEnumerable<double> values, double highest) => new([.. values.Select(value =>
        Bars[highest <= 0 ? 0 : (int)Math.Clamp(Math.Round(value / highest * (Bars.Length - 1)), 0, Bars.Length - 1)])]);

    private static string Ago(TimeSpan age)
    {
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        return age switch
        {
            { Days: > 0 } => $"{age.Days} d {age.Hours} h ago",
            { Hours: > 0 } => $"{age.Hours} h {age.Minutes} min ago",
            { Minutes: > 0 } => $"{age.Minutes} min ago",
            _ => $"{age.Seconds} s ago",
        };
    }

    // The titles of the ancestors, the highest first. A parent that started after its child only has its PID again.
    private static List<string> Parents(ProcessRow row, IReadOnlyList<ProcessRow> rows)
    {
        var titles = new List<string>();
        var seen = new HashSet<ProcessKey> { row.Key };
        for (var at = row; ;)
        {
            var parent = rows.Where(other => other.Key.System == at.Key.System && other.Key.Pid == at.Info.ParentPid
                    && other.Key.Started <= at.Key.Started)
                .MaxBy(other => other.Key.Started);
            if (parent is null || !seen.Add(parent.Key)) break;
            titles.Add(parent.Title);
            at = parent;
        }

        titles.Reverse();
        return titles;
    }
}
