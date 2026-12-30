using System.Globalization;
using System.Text;
using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

/// <summary>The text of the details of the whole system. Pure.</summary>
public static class SystemDetailsText
{
    private const int MostCommit = 5;

    /// <summary>The figures of the last read, one quantity on a line, in groups. A quantity that is not known has no line.</summary>
    /// <param name="snapshot">The last read.</param>
    /// <param name="rows">Its processes, with those that ended a moment ago, which count in nothing.</param>
    public static string Build(ProcessSnapshot snapshot, IReadOnlyList<ProcessRow> rows, bool windows)
    {
        var system = snapshot.System;
        var live = rows.Where(row => !row.Ended).ToList();
        var groups = new List<List<(string Label, string Value)>>();
        var group = new List<(string, string)>();
        void Group()
        {
            if (group.Count > 0) groups.Add(group);
            group = [];
        }

        void Line(string label, string value) => group.Add((label, value));
        void Number(string label, long? value)
        {
            if (value is { } number) Line(label, number.ToString(CultureInfo.InvariantCulture));
        }

        void Bytes(string label, long? value)
        {
            if (value is { } bytes) Line(label, ProcessFormat.Size(bytes));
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
                Line("Committed", $"{ProcessFormat.Size(used)} of {ProcessFormat.Size(limit)} ({share}%){note}");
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
                Line("Page file", TextWidth.Clean(file.Path));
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
                Line("Waiting for memory", "");
                Waiting("some", pressure.Some);
                Waiting("full", pressure.Full);
                Group();
            }

            Number("Processes ended for want of memory", system.OutOfMemoryEnds);
            Group();
        }

        void Waiting(string who, PressureShares shares)
        {
            string Percent(double value) => value.ToString("0.00", CultureInfo.CurrentCulture) + "%";
            Line($"  {who}, last 10 s", Percent(shares.Last10));
            Line($"  {who}, last 60 s", Percent(shares.Last60));
            Line($"  {who}, last 5 min", Percent(shares.Last300));
            Line($"  {who}, since start", Waited(shares.Total));
        }

        int width = groups.SelectMany(lines => lines).Select(line => line.Label.Length).DefaultIfEmpty(0).Max() + 2;
        var blocks = groups.Select(lines => string.Join('\n', lines.Select(line => (line.Label.PadRight(width) + line.Value).TrimEnd()))).ToList();
        if (most.Count > 0)
        {
            var text = new StringBuilder("Most commit");
            foreach (var row in most)
                text.Append('\n').Append(ProcessFormat.Size(row.Info.Commit!.Value).PadLeft(9)).Append("  ")
                    .Append(TextWidth.Clean(row.Title)).Append(" (PID ").Append(row.Key.Pid.ToString(CultureInfo.InvariantCulture)).Append(')');
            // Below the commit of all processes, which is in the group after the memory.
            int at = blocks.FindIndex(block => block.Contains("Commit of processes", StringComparison.Ordinal));
            blocks.Insert(at + 1, text.ToString());
        }

        return string.Join("\n\n", blocks);
    }

    // Fractions of a second count: any waiting for memory is worth seeing.
    private static string Waited(TimeSpan time) => time < TimeSpan.FromMinutes(1)
        ? time.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture) + " s" : ProcessFormat.Time(time);
}
