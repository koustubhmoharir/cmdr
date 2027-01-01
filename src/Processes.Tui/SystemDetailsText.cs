using System.Globalization;
using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

/// <summary>The text of the details of the whole system. Pure.</summary>
public static class SystemDetailsText
{
    private const int MostCommit = 5;

    // The width of the size column of the processes with the most commit.
    private const int SizeColumn = 9;

    /// <summary>
    /// The figures of the last read, one quantity on a line, in groups. A quantity that is not known has no line. The text is coloured by what the
    /// figures are (see <see cref="TextTone"/>); its plain text is the same whatever the colours.
    /// </summary>
    /// <param name="snapshot">The last read.</param>
    /// <param name="rows">Its processes, with those that ended a moment ago, which count in nothing.</param>
    public static StyledText Build(ProcessSnapshot snapshot, IReadOnlyList<ProcessRow> rows, bool windows)
    {
        var system = snapshot.System;
        var live = rows.Where(row => !row.Ended).ToList();
        var groups = new List<List<(string Label, StyledText Value, TextTone? LabelTone)>>();
        var group = new List<(string Label, StyledText Value, TextTone? LabelTone)>();
        void Group()
        {
            if (group.Count > 0) groups.Add(group);
            group = [];
        }

        void Line(string label, StyledText value, TextTone? labelTone = null) => group.Add((label, value, labelTone));
        void Plain(string label, string value, TextTone? tone = null) => Line(label, Styled(value, tone));
        void Number(string label, long? value, TextTone? tone = null)
        {
            if (value is { } number) Plain(label, number.ToString(CultureInfo.InvariantCulture), tone);
        }

        void Bytes(string label, long? value)
        {
            if (value is { } bytes) Line(label, Styled(ProcessFormat.Size(bytes), TextTone.Size(bytes)));
        }

        Number("Processors", snapshot.Processors);
        Number("Processes", live.Count);
        Number("Threads", system.Threads);
        if (windows) Number("Handles", system.Handles);
        Group();

        Bytes("Memory total", snapshot.MemoryTotal);
        Bytes("Memory in use", snapshot.MemoryUsed);
        Bytes("Memory available", Math.Max(0, snapshot.MemoryTotal - snapshot.MemoryUsed));
        Group();

        if (!windows)
        {
            Bytes("Cache", system.Cache);
            Bytes("Buffers", system.Buffers);
            Bytes("Reclaimable", system.Reclaimable);
            Group();
            Bytes("Swap used", system.SwapUsed);
            Bytes("Swap total", system.SwapTotal);
            Group();
        }

        if (system.CommitUsed is { } used)
        {
            if (system.CommitLimit is { } limit && limit > 0)
            {
                string share = (100.0 * used / limit).ToString("0", CultureInfo.CurrentCulture);
                string note = !windows && system.CommitEnforced == false ? " (not enforced)" : "";
                var committed = new StyledTextBuilder().Add(ProcessFormat.Size(used), TextTone.Size(used)).Add(" of ")
                    .Add(ProcessFormat.Size(limit), TextTone.Size(limit)).Add($" ({share}%)").Add(note, TextTone.Dim);
                Line("Committed", committed.Build());
                if (windows) Bytes("Free to commit", Math.Max(0, limit - used));
            }
            else Bytes("Committed", used);
        }

        Bytes("Highest since start", system.CommitPeak);
        if (live.Any(row => row.Info.Commit is not null))
        {
            long sum = live.Sum(row => row.Info.Commit ?? 0);
            Bytes("Commit of processes", sum);
            // The kernel, shared memory and what else no process has.
            if (system.CommitUsed - sum is >= 0 and { } rest) Bytes("Commit of the rest", rest);
        }

        Group();

        var most = live.Where(row => row.Info.Commit > 0).OrderByDescending(row => row.Info.Commit).ThenBy(row => row.Key.Pid)
            .Take(MostCommit).ToList();

        if (windows)
        {
            Bytes("Cache", system.Cache);
            Bytes("Kernel paged", system.KernelPaged);
            Bytes("Kernel nonpaged", system.KernelNonpaged);
            Group();
            foreach (var file in system.PageFiles ?? [])
            {
                Line("Page file", Path(TextWidth.Clean(file.Path)));
                Bytes("  Size", file.Size);
                Bytes("  Used", file.Used);
                Bytes("  Highest use", file.Peak);
                Group();
            }
        }
        else
        {
            if (system.Pressure is { } pressure)
            {
                Line("Waiting for memory", Styled("", null), TextTone.Heading);
                Waiting("some", pressure.Some);
                Waiting("full", pressure.Full);
                Group();
            }

            Number("Processes ended for want of memory", system.OutOfMemoryEnds, system.OutOfMemoryEnds > 0 ? TextTone.Error : null);
            Group();
        }

        // A share of waiting above zero is worth seeing in the warning colour.
        void Waiting(string who, PressureShares shares)
        {
            void Share(string label, double value) =>
                Plain(label, value.ToString("0.00", CultureInfo.CurrentCulture) + "%", value > 0 ? TextTone.Warning : null);
            Share($"  {who}, last 10 s", shares.Last10);
            Share($"  {who}, last 60 s", shares.Last60);
            Share($"  {who}, last 5 min", shares.Last300);
            Plain($"  {who}, since start", Waited(shares.Total));
        }

        int width = groups.SelectMany(lines => lines).Select(line => line.Label.Length).DefaultIfEmpty(0).Max() + 2;
        var blocks = groups.Select(lines => Join(lines.Select(line => Row(line, width)), "\n")).ToList();
        if (most.Count > 0)
        {
            var heading = new StyledTextBuilder().Add("Most commit", TextTone.Heading);
            foreach (var row in most)
            {
                string size = ProcessFormat.Size(row.Info.Commit!.Value);
                heading.Add("\n").Add(new string(' ', Math.Max(0, SizeColumn - size.Length)))
                    .Add(size, TextTone.Size(row.Info.Commit.Value)).Add("  ").Add(TextWidth.Clean(row.Title), TextTone.Name)
                    .Add(" (PID ").Add(row.Key.Pid.ToString(CultureInfo.InvariantCulture)).Add(")");
            }

            // Below the commit of all processes, which is in the group after the memory.
            int at = blocks.FindIndex(block => block.Text.Contains("Commit of processes", StringComparison.Ordinal));
            blocks.Insert(at + 1, heading.Build());
        }

        return Join(blocks, "\n\n");
    }

    // One line of a group: its label padded to the width, then its value, without the white space at its end.
    private static StyledText Row((string Label, StyledText Value, TextTone? LabelTone) line, int width) =>
        new StyledTextBuilder().Add(line.Label.PadRight(width), line.LabelTone ?? TextTone.Label).Add(line.Value).Build().TrimEnd();

    private static StyledText Join(IEnumerable<StyledText> parts, string separator)
    {
        var all = new StyledTextBuilder();
        bool first = true;
        foreach (StyledText part in parts)
        {
            if (!first) all.Add(separator);
            all.Add(part);
            first = false;
        }

        return all.Build();
    }

    private static StyledText Styled(string text, TextTone? tone) => new StyledTextBuilder().Add(text, tone).Build();

    private static StyledText Path(string path) => new StyledTextBuilder().AddPath(path).Build();

    // Fractions of a second count: any waiting for memory is worth seeing.
    private static string Waited(TimeSpan time) => time < TimeSpan.FromMinutes(1)
        ? time.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture) + " s" : ProcessFormat.Time(time);
}
