using System.Globalization;
using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

/// <summary>The text of the details of a process. Pure.</summary>
public static class ProcessDetailsText
{
    private const string Withheld = "withheld";
    private const string Bars = "▁▂▃▄▅▆▇█";

    // A CPU share from this one, of a processor, is worth the warning colour.
    private const double BusyShare = 95;

    /// <summary>
    /// The details, one value on a line, in groups. A value that the system does not give has no line, and a withheld one says so. The text is
    /// coloured by what the values are (see <see cref="TextTone"/>); its plain text is the same whatever the colours.
    /// </summary>
    /// <param name="row">The process.</param>
    /// <param name="rows">All processes, to name the parents.</param>
    /// <param name="details">What was read for this process only.</param>
    /// <param name="history">The CPU share and memory of its last reads, oldest first.</param>
    /// <param name="now">The time the age is counted from.</param>
    /// <param name="zone">The time zone the start time is shown in.</param>
    /// <param name="windows">The process is one of Windows, which has other names for some values.</param>
    public static StyledText Build(ProcessRow row, IReadOnlyList<ProcessRow> rows, ProcessDetails details,
        IReadOnlyList<(double Cpu, long Memory)> history, DateTimeOffset now, TimeZoneInfo zone, bool windows = false)
    {
        var info = row.Info;
        var groups = new List<StyledText>();
        var text = new StyledTextBuilder();
        void Line(string label, StyledText value)
        {
            text.Add(label.PadRight(16), TextTone.Label).Add(value).Add("\n");
        }

        void Plain(string label, string value, TextTone? tone = null) => Line(label, Styled(value, tone));
        void Missing(string label) => Plain(label, Withheld, TextTone.Dim);
        void Group()
        {
            if (text.Length > 0) groups.Add(text.Build());
            text = new StyledTextBuilder();
        }

        void Number(string label, long? value, TextTone? tone = null)
        {
            if (value is { } number) Plain(label, number.ToString(CultureInfo.InvariantCulture), tone);
        }

        void Bytes(string label, long? value, long? highest = null)
        {
            if (value is not { } bytes) return;
            var size = new StyledTextBuilder().Add(ProcessFormat.Size(bytes), TextTone.Size(bytes));
            if (highest is { } peak) size.Add(" (highest ").Add(ProcessFormat.Size(peak), TextTone.Size(peak)).Add(")");
            Line(label, size.Build());
        }

        // What it is.
        if (info.Exited) Plain("State", "exited, waiting for its parent to take notice", TextTone.Dim);
        else if (info.CommandLine is { } command) Plain("Command", TextWidth.Clean(command));
        else if (info.Arguments is { } arguments) Plain("Command", ProcessFormat.Command(arguments));
        else Missing("Command");
        if (info.Program is { } program) Line("Program", Path(TextWidth.Clean(program)));
        else Missing("Program");
        if (details.Folder is { } folder) Line("Folder", Path(TextWidth.Clean(folder)));
        else Missing("Folder");
        for (int i = 0; i < details.Windows.Count; i++) Plain(i == 0 ? "Window" : "", TextWidth.Clean(details.Windows[i]), TextTone.Name);
        if (info.User is { } user) Plain("User", TextWidth.Clean(user), TextTone.Name);
        else Missing("User");
        if (info.Service is { Length: > 0 } service) Plain("Service", TextWidth.Clean(service), TextTone.Name);
        Number("Session", info.Session);
        Group();

        Plain("PID", info.Key.Pid.ToString(CultureInfo.InvariantCulture));
        Plain("Parent PID", info.ParentPid.ToString(CultureInfo.InvariantCulture));
        if (Parents(row, rows) is { Count: > 0 } parents)
        {
            var names = new StyledTextBuilder();
            for (int i = 0; i < parents.Count; i++)
            {
                if (i > 0) names.Add(" › ", TextTone.Dim);
                names.Add(TextWidth.Clean(parents[i]), TextTone.Name);
            }

            Line("Parents", names.Build());
        }

        if (info.StartTime is { } started)
        {
            var local = TimeZoneInfo.ConvertTime(started, zone);
            Line("Started", new StyledTextBuilder().Add(local.ToString("dd-MMM-yyyy HH:mm", CultureInfo.InvariantCulture) + " ")
                .Add($"({Ago(now - started)})", TextTone.Dim).Build());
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

        Plain("CPU", ProcessFormat.Percent(row.CpuShare) + "%", Busy(row.CpuShare));
        Plain("CPU time", ProcessFormat.Time(info.Cpu));
        if (info.UserTime is { } own) Plain("User time", ProcessFormat.Time(own));
        if (info.KernelTime is { } kernel) Plain("Kernel time", ProcessFormat.Time(kernel));
        Group();

        string disk = windows ? "I/O" : "Disk";
        // Not "withheld": the button of the details reads no disk use, so it would stay after it.
        if (row.DiskRate is null && info.Read is null && info.Written is null) Plain(disk, "—", TextTone.Dim);
        else
        {
            if (row.DiskRate is { } rate)
            {
                if (rate < 1) Plain(disk, "–", TextTone.Dim);
                else Plain(disk, ProcessFormat.Rate(rate));
            }

            Bytes("Read", info.Read);
            Bytes("Written", info.Written);
        }

        Group();

        if (info.Ports.Count > 0) Plain("Ports", string.Join(", ", info.Ports), TextTone.Count);
        Group();

        if (history.Count > 0)
        {
            double cpu = history.Max(read => read.Cpu);
            long memory = history.Max(read => read.Memory);
            Line("CPU history", new StyledTextBuilder().Add(Graph(history.Select(read => read.Cpu), cpu), TextTone.Folder)
                .Add("  highest ").Add(ProcessFormat.Percent(cpu) + "%", Busy(cpu)).Build());
            Line("Memory history", new StyledTextBuilder().Add(Graph(history.Select(read => (double)read.Memory), memory), TextTone.Folder)
                .Add("  highest ").Add(ProcessFormat.Size(memory), TextTone.Size(memory)).Build());
        }

        Group();

        if (details.Files is { } files)
        {
            text.Add($"Open files ({files.Count})", TextTone.Heading).Add("\n");
            foreach (string file in files) text.Add(Path(TextWidth.Clean(file))).Add("\n");
        }
        else if (details.FilesUnsupported) Plain("Open files", "not read on Windows", TextTone.Dim);
        else Missing("Open files");

        Group();

        var all = new StyledTextBuilder();
        for (int i = 0; i < groups.Count; i++)
        {
            if (i > 0) all.Add("\n");
            all.Add(groups[i]);
        }

        return all.Build().TrimEnd('\n');
    }

    // The colour of a CPU share: the warning colour from a whole processor on, otherwise the normal one.
    private static TextTone? Busy(double share) => share >= BusyShare ? TextTone.Warning : null;

    private static StyledText Styled(string text, TextTone? tone) => new StyledTextBuilder().Add(text, tone).Build();

    private static StyledText Path(string path) => new StyledTextBuilder().AddPath(path).Build();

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
