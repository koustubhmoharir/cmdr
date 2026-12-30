namespace Processes.Core;

/// <summary>How the list is shown.</summary>
/// <param name="Toggled">The lines that are not as they are by default: collapsed in the tree, expanded among the apps.</param>
/// <param name="KeepOrder">The lines shown before, top to bottom, to keep their order instead of sorting; or null.</param>
public sealed record ProcessListOptions(
    ProcessView View, ProcessSort Sort, bool Descending, string Filter, IReadOnlySet<ProcessKey> Toggled, IReadOnlyList<ProcessLine>? KeepOrder);

/// <summary>Makes the lines of the list from the rows: filtering, grouping and order.</summary>
public static class ProcessList
{
    /// <summary>The lines, top to bottom. With a filter it is a flat list of the matches in all views.</summary>
    public static IReadOnlyList<ProcessLine> Build(IReadOnlyList<ProcessRow> rows, ProcessListOptions options)
    {
        var order = new Order(options);
        if (!string.IsNullOrWhiteSpace(options.Filter))
        {
            var words = Words(options.Filter);
            return Flat(rows.Where(row => Matches(row, words)), order);
        }

        return options.View switch
        {
            ProcessView.Tree => Tree(rows, options, order),
            ProcessView.Apps => Apps(rows, options, order),
            _ => Flat(rows, order),
        };
    }

    /// <summary>
    /// The live processes of the keys and all below them, by their true parents as the tree has them: parents before children,
    /// each once. The process the system cannot do without by its number, PID 1 on Linux and PID 4 on Windows, is never among
    /// them, and a key of it stands for nothing. The process of <paramref name="except"/> is not reached from above: it and what is
    /// below it are left out, but for what the keys themselves lead to.
    /// </summary>
    public static IReadOnlyList<ProcessRow> Descendants(IReadOnlyList<ProcessRow> rows, IReadOnlyCollection<ProcessKey> keys, bool windows = false,
        ProcessKey? except = null)
    {
        int spared = windows ? 4 : 1;
        var parents = Parents(rows);
        var children = new List<int>?[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            if (parents[i] >= 0)
                (children[parents[i]] ??= []).Add(i);
        }

        var chosen = keys.ToHashSet();
        var included = new bool[rows.Count];
        var pending = new Queue<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (chosen.Contains(rows[i].Key) && !rows[i].Ended && rows[i].Key.Pid != spared)
                pending.Enqueue(i);
        }

        while (pending.TryDequeue(out int row))
        {
            if (included[row] || rows[row].Key == except)
                continue;
            included[row] = true;
            foreach (int child in children[row] ?? [])
                pending.Enqueue(child);
        }

        // From those whose parent is not included, so that a chosen child of a chosen process does not come first.
        var order = new List<int>(Enumerable.Range(0, rows.Count).Where(i => included[i] && (parents[i] < 0 || !included[parents[i]])));
        for (int i = 0; i < order.Count; i++)
            order.AddRange((children[order[i]] ?? []).Where(child => included[child]));
        return [.. order.Select(i => rows[i]).Where(row => !row.Ended && row.Key.Pid != spared)];
    }

    /// <summary>
    /// Whether every word of the filter is in the title, name, command line, program, user or service, ignoring case, or is the PID.
    /// A word <c>:N</c> matches only a listening port whose number starts with N, and <c>:</c> alone any port.
    /// </summary>
    public static bool Matches(ProcessRow row, string filter) => Matches(row, Words(filter));

    private static string[] Words(string filter) => filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool Matches(ProcessRow row, string[] words)
    {
        var info = row.Info;
        string? command = null;
        foreach (string word in words)
        {
            if (word[0] == ':' && IsDigits(word.AsSpan(1)))
            {
                var start = word.AsSpan(1);
                bool found = false;
                foreach (int port in info.Ports)
                    found |= port.ToString(System.Globalization.CultureInfo.InvariantCulture).AsSpan().StartsWith(start);
                if (!found)
                    return false;
                continue;
            }

            command ??= CommandText(info) ?? "";
            if (!(Has(row.Title, word) || Has(info.Name, word) || Has(command, word) || Has(info.Program, word)
                  || Has(info.User, word) || Has(info.Service, word)
                  || (IsDigits(word) && int.TryParse(word, out int pid) && pid == info.Key.Pid)))
                return false;
        }

        return true;
    }

    private static string? CommandText(ProcessInfo info) =>
        info.CommandLine ?? (info.Arguments is { } arguments ? string.Join(' ', arguments) : null);

    private static long? Sum(long? a, long? b) => a is null ? b : a + (b ?? 0);

    private static double? Sum(double? a, double? b) => a is null ? b : a + (b ?? 0);

    private static bool Has(string? text, string word) => text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsDigits(ReadOnlySpan<char> text) => !text.ContainsAnyExceptInRange('0', '9');

    // The values of a line, or of several processes together. Ended processes count in none.
    private struct Total
    {
        public double Cpu;
        public long Memory;
        public long? Resident, Commit, Swap;
        public double? Disk, Read, Written;
        public TimeSpan CpuTime;
        public int Threads;
        public int? Handles;

        public void Add(ProcessRow row)
        {
            if (row.Ended)
                return;

            Add(Of(row));
        }

        public void Add(in Total other)
        {
            Cpu += other.Cpu;
            Memory += other.Memory;
            Resident = Sum(Resident, other.Resident);
            Commit = Sum(Commit, other.Commit);
            Swap = Sum(Swap, other.Swap);
            Disk = Sum(Disk, other.Disk);
            Read = Sum(Read, other.Read);
            Written = Sum(Written, other.Written);
            CpuTime += other.CpuTime;
            Threads += other.Threads;
            Handles = Handles is null ? other.Handles : Handles + (other.Handles ?? 0);
        }

        public static Total Of(ProcessRow row) => new()
        {
            Cpu = row.CpuShare,
            Memory = row.Info.Memory,
            Resident = row.Info.Resident,
            Commit = row.Info.Commit,
            Swap = row.Info.Swap,
            Disk = row.DiskRate,
            Read = row.ReadRate,
            Written = row.WriteRate,
            CpuTime = row.Info.Cpu,
            Threads = row.Info.Threads,
            Handles = row.Info.Handles,
        };
    }

    // What a line is ordered by.
    private sealed class Item
    {
        public required ProcessRow Row;
        public required Total Values;
        public bool IsApp;
        public string? Command;

        public static Item Own(ProcessRow row) => new() { Row = row, Values = Total.Of(row) };

        public static Item Of(ProcessRow row, in Total total) => new() { Row = row, Values = total };

        public ProcessLine Line(int depth, bool isApp, int children, bool? expanded) =>
            new(Row, depth, isApp, children, expanded, Values.Cpu, Values.Memory, Values.Disk)
            {
                Resident = Values.Resident,
                Commit = Values.Commit,
                Swap = Values.Swap,
                ReadRate = Values.Read,
                WriteRate = Values.Written,
                CpuTime = Values.CpuTime,
                Threads = Values.Threads,
                Handles = Values.Handles,
            };
    }

    private sealed class Order(ProcessListOptions options)
    {
        private readonly Dictionary<(ProcessKey, bool), int>? _lines = Positions(options.KeepOrder);
        private readonly Dictionary<ProcessKey, int>? _top = TopPositions(options);

        private static Dictionary<(ProcessKey, bool), int>? Positions(IReadOnlyList<ProcessLine>? lines)
        {
            if (lines is null)
                return null;

            var positions = new Dictionary<(ProcessKey, bool), int>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
                positions.TryAdd((lines[i].Process.Key, lines[i].IsApp), i);
            return positions;
        }

        // Among the apps a line keeps its place when it turns from a plain line into an app line or back.
        private static Dictionary<ProcessKey, int>? TopPositions(ProcessListOptions options)
        {
            if (options.KeepOrder is not { } lines || options.View != ProcessView.Apps || !string.IsNullOrWhiteSpace(options.Filter))
                return null;

            var positions = new Dictionary<ProcessKey, int>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Depth == 0)
                    positions.TryAdd(lines[i].Process.Key, i);
            }

            return positions;
        }

        public void Sort(List<Item> siblings, int depth)
        {
            if (options.Sort == ProcessSort.Command)
            {
                foreach (var item in siblings)
                    item.Command ??= CommandText(item.Row.Info);
            }

            siblings.Sort((a, b) =>
            {
                int left = Position(a, depth), right = Position(b, depth);
                return left != right ? left.CompareTo(right) : Compare(a, b);
            });
        }

        private int Position(Item item, int depth)
        {
            if (depth == 0 && _top is not null)
                return _top.GetValueOrDefault(item.Row.Key, int.MaxValue);
            return _lines?.GetValueOrDefault((item.Row.Key, item.IsApp), int.MaxValue) ?? int.MaxValue;
        }

        private int Compare(Item a, Item b)
        {
            var (v, w) = (a.Values, b.Values);
            var (i, j) = (a.Row.Info, b.Row.Info);
            int result = options.Sort switch
            {
                ProcessSort.Cpu => Directed(Math.Round(v.Cpu, 1).CompareTo(Math.Round(w.Cpu, 1))),
                ProcessSort.Memory => Directed(v.Memory.CompareTo(w.Memory)),
                ProcessSort.Disk => Known(v.Disk, w.Disk),
                ProcessSort.Resident => Known(v.Resident, w.Resident),
                ProcessSort.Commit => Known(v.Commit, w.Commit),
                ProcessSort.Swap => Known(v.Swap, w.Swap),
                ProcessSort.Read => Known(v.Read, w.Read),
                ProcessSort.Written => Known(v.Written, w.Written),
                ProcessSort.User => i.User is { } u && j.User is { } t ? Directed(CompareText(u, t)) : (i.User is null).CompareTo(j.User is null),
                ProcessSort.CpuTime => Directed(v.CpuTime.CompareTo(w.CpuTime)),
                ProcessSort.Threads => Directed(v.Threads.CompareTo(w.Threads)),
                ProcessSort.Handles => Known(v.Handles, w.Handles),
                ProcessSort.Started => Known(i.StartTime, j.StartTime),
                ProcessSort.Name => Directed(CompareText(a.Row.Title, b.Row.Title)),
                ProcessSort.Pid => Directed(a.Row.Key.Pid.CompareTo(b.Row.Key.Pid)),
                _ => a.Command is { } c && b.Command is { } d ? Directed(CompareText(c, d)) : (a.Command is null).CompareTo(b.Command is null),
            };
            if (result == 0 && options.Sort == ProcessSort.Cpu)
                result = w.Memory.CompareTo(v.Memory);
            if (result == 0)
                result = CompareText(a.Row.Title, b.Row.Title);
            if (result == 0)
                result = a.Row.Key.Pid.CompareTo(b.Row.Key.Pid);
            if (result == 0)
                result = string.CompareOrdinal(a.Row.Key.System, b.Row.Key.System);
            return result != 0 ? result : a.Row.Key.Started.CompareTo(b.Row.Key.Started);
        }

        // Unknown values are last in both directions.
        private int Known<T>(T? a, T? b) where T : struct, IComparable<T> =>
            a is { } x && b is { } y ? Directed(x.CompareTo(y)) : (a is null).CompareTo(b is null);

        private int Directed(int result) => options.Descending ? -result : result;

        private static int CompareText(string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static List<ProcessLine> Flat(IEnumerable<ProcessRow> rows, Order order)
    {
        var items = rows.Select(Item.Own).ToList();
        order.Sort(items, 0);
        return items.ConvertAll(item => Plain(item, 0));
    }

    private static ProcessLine Plain(Item item, int depth) => item.Line(depth, isApp: false, children: 0, expanded: null);

    // The index of each row's parent, or -1. There are no cycles in the result.
    private static int[] Parents(IReadOnlyList<ProcessRow> rows)
    {
        // A PID can stand twice: a process that ended and is still shown, and the one that has its PID now.
        var byPid = new Dictionary<(string, int), List<int>>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var key = rows[i].Key;
            if (!byPid.TryGetValue((key.System, key.Pid), out var same))
                byPid[(key.System, key.Pid)] = same = new(1);
            same.Add(i);
        }

        var parents = new int[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            var info = rows[i].Info;
            int parent = -1;
            if (byPid.TryGetValue((info.Key.System, info.ParentPid), out var candidates))
            {
                foreach (int candidate in candidates)
                {
                    // The latest of those that started no later than the child: a later one only reuses the PID.
                    long started = rows[candidate].Key.Started;
                    if (candidate != i && started <= info.Key.Started && (parent < 0 || started > rows[parent].Key.Started))
                        parent = candidate;
                }
            }

            parents[i] = parent;
        }

        Cut(rows, parents);
        return parents;
    }

    // Processes that started in the same tick can name each other. Each such ring loses the link of its lowest PID.
    private static void Cut(IReadOnlyList<ProcessRow> rows, int[] parents)
    {
        var walk = new int[parents.Length];
        for (int i = 0; i < parents.Length; i++)
        {
            int at = i;
            while (at >= 0 && walk[at] == 0)
            {
                walk[at] = i + 1;
                at = parents[at];
            }

            if (at < 0 || walk[at] != i + 1)
                continue;

            int lowest = at;
            for (int next = parents[at]; next != at; next = parents[next])
            {
                if (rows[next].Key.Pid < rows[lowest].Key.Pid)
                    lowest = next;
            }

            parents[lowest] = -1;
        }
    }

    private static List<ProcessLine> Tree(IReadOnlyList<ProcessRow> rows, ProcessListOptions options, Order order)
    {
        var parents = Parents(rows);
        var children = new List<int>?[rows.Count];
        var roots = new List<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (parents[i] < 0)
                roots.Add(i);
            else
                (children[parents[i]] ??= []).Add(i);
        }

        // Parents before children, so that the totals can be added up from the end.
        var downwards = new List<int>(roots);
        for (int i = 0; i < downwards.Count; i++)
        {
            if (children[downwards[i]] is { } below)
                downwards.AddRange(below);
        }

        var totals = new Total[rows.Count];
        var descendants = new int[rows.Count];
        for (int i = downwards.Count - 1; i >= 0; i--)
        {
            int row = downwards[i];
            totals[row].Add(rows[row]);
            if (parents[row] is var parent && parent >= 0)
            {
                totals[parent].Add(totals[row]);
                descendants[parent] += descendants[row] + (rows[row].Ended ? 0 : 1);
            }
        }

        var lines = new List<ProcessLine>(rows.Count);
        var pending = new Stack<(Item Item, int Index, int Depth)>();
        Push(roots, 0);
        while (pending.TryPop(out var next))
        {
            var (item, index, depth) = next;
            var row = item.Row;
            var below = children[index];
            bool? expanded = below is null ? null : !options.Toggled.Contains(row.Key);
            var shown = expanded == false ? item : Item.Own(row);
            var line = shown.Line(depth, isApp: false, descendants[index], expanded);
            if (expanded == false)
            {
                var subtree = Subtree(children, index);
                line = line with { Ports = Ports(rows, subtree), UsersDiffer = UsersDiffer(rows, subtree, index) };
            }

            lines.Add(line);
            if (expanded == true)
                Push(below!, depth + 1);
        }

        return lines;

        void Push(List<int> siblings, int depth)
        {
            var indexes = new Dictionary<Item, int>(siblings.Count);
            var items = new List<Item>(siblings.Count);
            foreach (int index in siblings)
            {
                // Siblings are sorted by their subtree, expanded or not. A leaf stands for itself, also when it ended.
                var item = children[index] is null ? Item.Own(rows[index]) : Item.Of(rows[index], totals[index]);
                indexes[item] = index;
                items.Add(item);
            }

            order.Sort(items, depth);
            for (int i = items.Count - 1; i >= 0; i--)
                pending.Push((items[i], indexes[items[i]], depth));
        }
    }

    private static List<int> Subtree(List<int>?[] children, int top)
    {
        List<int> result = [top];
        for (int i = 0; i < result.Count; i++)
        {
            if (children[result[i]] is { } below)
                result.AddRange(below);
        }

        return result;
    }

    private static bool UsersDiffer(IReadOnlyList<ProcessRow> rows, List<int> indexes, int first) =>
        indexes.Any(index => !rows[index].Ended && rows[index].Info.User != rows[first].Info.User);

    // The ports of the live ones, sorted, each once.
    private static int[] Ports(IReadOnlyList<ProcessRow> rows, List<int> indexes)
    {
        var ports = new SortedSet<int>();
        foreach (int index in indexes)
        {
            if (!rows[index].Ended)
                ports.UnionWith(rows[index].Info.Ports);
        }

        return [.. ports];
    }

    private static List<ProcessLine> Apps(IReadOnlyList<ProcessRow> rows, ProcessListOptions options, Order order)
    {
        var parents = Parents(rows);
        var launcher = new bool[rows.Count];
        for (int i = 0; i < rows.Count; i++)
            launcher[i] = ProcessNames.IsLauncher(rows[i].Info);

        // The first process of each row's app, found once for each chain.
        var first = new int[rows.Count];
        Array.Fill(first, -1);
        var chain = new List<int>();
        var apps = new Dictionary<int, List<int>>();
        for (int i = 0; i < rows.Count; i++)
        {
            int at = i;
            chain.Clear();
            while (first[at] < 0 && !launcher[at] && parents[at] >= 0 && !launcher[parents[at]])
            {
                chain.Add(at);
                at = parents[at];
            }

            int top = first[at] < 0 ? at : first[at];
            first[at] = top;
            foreach (int member in chain)
                first[member] = top;

            if (!apps.TryGetValue(top, out var members))
                apps[top] = members = new(1);
            members.Add(i);
        }

        var items = new List<Item>(apps.Count);
        var membersOf = new Dictionary<Item, (int Top, List<int> Members)>();
        foreach (var (top, members) in apps)
        {
            if (members.Count == 1)
            {
                items.Add(Item.Own(rows[top]));
                continue;
            }

            var total = new Total();
            foreach (int member in members)
                total.Add(rows[member]);
            var item = Item.Of(rows[top], total);
            item.IsApp = true;
            membersOf[item] = (top, members);
            items.Add(item);
        }

        order.Sort(items, 0);
        var lines = new List<ProcessLine>(rows.Count);
        foreach (var item in items)
        {
            if (!membersOf.TryGetValue(item, out var app))
            {
                lines.Add(Plain(item, 0));
                continue;
            }

            var (top, members) = app;
            bool expanded = options.Toggled.Contains(item.Row.Key);
            int others = members.Count(member => member != top && !rows[member].Ended);
            lines.Add(item.Line(0, isApp: true, others, expanded) with { Ports = Ports(rows, members), UsersDiffer = UsersDiffer(rows, members, top) });
            if (!expanded)
                continue;

            var own = members.ConvertAll(member => Item.Own(rows[member]));
            order.Sort(own, 1);
            foreach (var process in own)
                lines.Add(Plain(process, 1));
        }

        return lines;
    }
}
