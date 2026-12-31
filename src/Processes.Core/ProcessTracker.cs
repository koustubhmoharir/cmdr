namespace Processes.Core;

/// <summary>
/// Follows one system from read to read: the rates since the read before, the processes that ended a moment ago, and a short
/// history of each. It is not thread safe.
/// </summary>
public sealed class ProcessTracker
{
    private const int HistoryLength = 60;
    private static readonly TimeSpan EndedShown = TimeSpan.FromSeconds(5);

    private Dictionary<ProcessKey, Entry> _entries = [];
    private Dictionary<string, long> _latestStart = [];
    private TimeSpan? _at;
    private int _reads;
    private ProcessSnapshot? _last;
    private IReadOnlyList<ProcessRow> _rows = [];

    private sealed class Entry
    {
        public required ProcessInfo Info;
        public required string Title;
        public readonly Queue<(double Cpu, long Memory)> History = new();

        /// <summary>When it was first missing, or null while it is in the reads.</summary>
        public TimeSpan? EndedAt;
    }

    /// <summary>The share of all processes together, or null before the second read.</summary>
    public double? CpuShare { get; private set; }

    /// <summary>The disk rate of all processes together, or null before the second read and when all are withheld.</summary>
    public double? DiskRate { get; private set; }

    /// <summary>The last reads of a process that is shown, oldest first, at most 60.</summary>
    public IReadOnlyList<(double Cpu, long Memory)> History(ProcessKey key) =>
        _entries.TryGetValue(key, out var entry) ? [.. entry.History] : [];

    /// <summary>
    /// The rows of a new read, followed by those of the processes that ended in the last 5 seconds. The read that was given last,
    /// given again, is no new one and has the same rows, as when a slower system has not been read since.
    /// </summary>
    /// <param name="processors">
    /// The processors the CPU shares are of, or null for those of the read: a WSL distro's shares are of the machine's.
    /// </param>
    public IReadOnlyList<ProcessRow> Update(ProcessSnapshot snapshot, int? processors = null)
    {
        if (ReferenceEquals(snapshot, _last))
            return _rows;

        double elapsed = _at is { } last ? (snapshot.At - last).TotalSeconds : 0;
        double capacity = elapsed * Math.Max(1, processors ?? snapshot.Processors);
        var entries = new Dictionary<ProcessKey, Entry>(snapshot.Processes.Count);
        var latest = new Dictionary<string, long>();
        var rows = new List<ProcessRow>(snapshot.Processes.Count);
        double cpuSum = 0;
        double? diskSum = null;

        foreach (var info in snapshot.Processes)
        {
            var key = info.Key;
            _entries.TryGetValue(key, out var entry);
            var before = entry is { EndedAt: null } ? entry.Info : null;

            // The start times of a system only go up, so one above all of the read before started after it.
            bool startedSince = before is null && _latestStart.TryGetValue(key.System, out long start) && key.Started > start;

            double share = 0;
            double? rate = info.Disk is null ? null : 0;
            double? read = info.Read is null ? null : 0;
            double? written = info.Written is null ? null : 0;
            if (before is not null)
            {
                if (before.Disk is null)
                    rate = null;
                if (before.Read is null)
                    read = null;
                if (before.Written is null)
                    written = null;
                if (elapsed > 0)
                {
                    share = 100 * (info.Cpu - before.Cpu).TotalSeconds / capacity;
                    rate = Rate(info.Disk, before.Disk, elapsed, rate);
                    read = Rate(info.Read, before.Read, elapsed, read);
                    written = Rate(info.Written, before.Written, elapsed, written);
                }
            }
            else if (startedSince && elapsed > 0)
            {
                share = 100 * info.Cpu.TotalSeconds / capacity;
                rate = info.Disk / elapsed;
                read = info.Read / elapsed;
                written = info.Written / elapsed;
            }

            share = Math.Clamp(share, 0, 100);
            cpuSum += share;
            if (rate is { } value)
                diskSum = (diskSum ?? 0) + value;

            if (entry is null)
            {
                entry = new Entry { Info = info, Title = ProcessNames.Title(info) };
            }
            else
            {
                if (!SameTitle(entry.Info, info))
                    entry.Title = ProcessNames.Title(info);
                entry.Info = info;
                entry.EndedAt = null;
            }

            entry.History.Enqueue((share, info.Memory));
            if (entry.History.Count > HistoryLength)
                entry.History.Dequeue();

            entries[key] = entry;
            if (!latest.TryGetValue(key.System, out long most) || key.Started > most)
                latest[key.System] = key.Started;
            rows.Add(new ProcessRow(info, entry.Title, share, rate, Ended: false) { ReadRate = read, WriteRate = written });
        }

        foreach (var (key, entry) in _entries)
        {
            if (entries.ContainsKey(key))
                continue;

            entry.EndedAt ??= snapshot.At;
            if (snapshot.At - entry.EndedAt >= EndedShown)
                continue;

            entries[key] = entry;
            rows.Add(new ProcessRow(entry.Info, entry.Title, 0, entry.Info.Disk is null ? null : 0, Ended: true)
            {
                ReadRate = entry.Info.Read is null ? null : 0,
                WriteRate = entry.Info.Written is null ? null : 0,
            });
        }

        _entries = entries;
        _latestStart = latest;
        _at = snapshot.At;
        _reads = Math.Min(2, _reads + 1);
        CpuShare = _reads < 2 ? null : Math.Min(100, cpuSum);
        DiskRate = _reads < 2 ? null : diskSum;
        _last = snapshot;
        _rows = rows;
        return rows;
    }

    private static double? Rate(long? now, long? before, double elapsed, double? otherwise) =>
        now is { } a && before is { } b ? Math.Max(0, a - b) / elapsed : otherwise;

    private static bool SameTitle(ProcessInfo a, ProcessInfo b) =>
        a.Name == b.Name && a.Program == b.Program && a.Service == b.Service && a.Exited == b.Exited
        && (a.Arguments is null ? b.Arguments is null : b.Arguments is not null && a.Arguments.SequenceEqual(b.Arguments));
}
