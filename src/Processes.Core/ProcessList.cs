namespace Processes.Core;

/// <summary>How the list is shown.</summary>
/// <param name="Toggled">The lines that are not as they are by default: collapsed in the tree, expanded among the apps.</param>
/// <param name="KeepOrder">The lines shown before, top to bottom, to keep their order instead of sorting; or null.</param>
public sealed record ProcessListOptions(
    ProcessView View, ProcessSort Sort, bool Descending, string Filter, IReadOnlySet<ProcessKey> Toggled, IReadOnlyList<ProcessLine>? KeepOrder)
{
    /// <summary>
    /// The running WSL distros, when the rows are those of Windows, followed by those of the distros. Null when there is no WSL to
    /// show: then the rows are all of one system.
    /// </summary>
    public IReadOnlyList<WslDistro>? Distros { get; init; }
}

/// <summary>Makes the lines of the list from the rows: filtering, grouping and order.</summary>
public static class ProcessList
{
    /// <summary>The name of the line of the virtual machine of WSL.</summary>
    public const string WslTitle = "WSL";

    /// <summary>The name of the line of <see cref="LineKind.Cache"/>.</summary>
    public const string CacheTitle = "Linux cache and system";

    /// <summary>The key of the line of <see cref="LineKind.Cache"/>. No process has a negative PID.</summary>
    public static ProcessKey CacheKey { get; } = new("", -2, 0);

    /// <summary>The key of the line of a distro.</summary>
    public static ProcessKey DistroKey(string distro) => new(distro, -1, 0);

    /// <summary>Whether a line that has lines below it is expanded unless it is in <see cref="ProcessListOptions.Toggled"/>.</summary>
    public static bool ExpandedByDefault(ProcessView view, LineKind kind) => kind switch
    {
        LineKind.Wsl => false,
        LineKind.Distro => true,
        _ => view == ProcessView.Tree,
    };

    /// <summary>
    /// The lines, top to bottom. With a filter it is a flat list of the matches in all views. With distros, the process of the
    /// virtual machine is the line of WSL, at the top level, and the distros are below it. Without a virtual machine the distros and
    /// their rows are left out.
    /// </summary>
    public static IReadOnlyList<ProcessLine> Build(IReadOnlyList<ProcessRow> rows, ProcessListOptions options)
    {
        var order = new Order(options);
        WslPart? wsl = null;
        if (options.Distros is { } distros)
        {
            wsl = WslPart.Of(rows, distros);
            rows = wsl?.Windows ?? rows.Where(row => row.Key.System.Length == 0).ToList();
        }

        if (!string.IsNullOrWhiteSpace(options.Filter))
        {
            var words = Words(options.Filter);
            return Flat(All().Where(row => Matches(row, words)), order, wsl);
        }

        return options.View switch
        {
            ProcessView.Tree => Tree(rows, options, order, 0, wsl),
            ProcessView.Apps => Apps(rows, options, order, 0, wsl),
            _ => Flat(All(), order, wsl),
        };

        IEnumerable<ProcessRow> All() => wsl is null ? rows : rows.Concat(wsl.Guests);
    }

    /// <summary>Whether a key is of the process that its system cannot do without: PID 4 of Windows, and else PID 1.</summary>
    /// <param name="windows">The system smgr runs on is Windows. A distro is a Linux.</param>
    public static bool IsSpared(ProcessKey key, bool windows) => key.Pid == (windows && key.System.Length == 0 ? 4 : 1);

    /// <summary>
    /// The live processes of the keys and all below them, by their true parents as the tree has them: parents before children,
    /// each once. The process a system cannot do without, see <see cref="IsSpared"/>, is never among them, and a key of it stands
    /// for nothing. The process of <paramref name="except"/> is not reached from above: it and what is below it are left out, but for
    /// what the keys themselves lead to. The process of <paramref name="never"/> is left out however it is reached.
    /// </summary>
    public static IReadOnlyList<ProcessRow> Descendants(IReadOnlyList<ProcessRow> rows, IReadOnlyCollection<ProcessKey> keys, bool windows = false,
        ProcessKey? except = null, ProcessKey? never = null)
    {
        var parents = Parents(rows);
        var children = new List<int>?[rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            if (parents[i] >= 0)
                (children[parents[i]] ??= []).Add(i);
        }

        var chosen = keys.Where(key => key != never).ToHashSet();
        var included = new bool[rows.Count];
        var pending = new Queue<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (chosen.Contains(rows[i].Key) && !rows[i].Ended && !IsSpared(rows[i].Key, windows))
                pending.Enqueue(i);
        }

        while (pending.TryDequeue(out int row))
        {
            if (included[row] || rows[row].Key == except || rows[row].Key == never)
                continue;
            included[row] = true;
            foreach (int child in children[row] ?? [])
                pending.Enqueue(child);
        }

        // From those whose parent is not included, so that a chosen child of a chosen process does not come first.
        var order = new List<int>(Enumerable.Range(0, rows.Count).Where(i => included[i] && (parents[i] < 0 || !included[parents[i]])));
        for (int i = 0; i < order.Count; i++)
            order.AddRange((children[order[i]] ?? []).Where(child => included[child]));
        return [.. order.Select(i => rows[i]).Where(row => !row.Ended && !IsSpared(row.Key, windows))];
    }

    /// <summary>
    /// Whether every word of the filter is in the title, name, command line, program, user, service or distro, ignoring case, or is
    /// the PID.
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
                  || Has(info.User, word) || Has(info.Service, word) || Has(info.Key.System, word)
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
        public LineKind Kind;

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
                Kind = Kind,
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
                // The apps of a distro are two lines below that of WSL.
                if (lines[i].Depth == 0 || lines[i] is { Depth: 2, Kind: LineKind.Process, Process.Key.System.Length: > 0 })
                    positions.TryAdd(lines[i].Process.Key, i);
            }

            return positions;
        }

        /// <param name="top">The siblings are apps or processes on their own, in the Apps view.</param>
        public void Sort(List<Item> siblings, bool top)
        {
            if (options.Sort == ProcessSort.Command)
            {
                foreach (var item in siblings)
                    item.Command ??= CommandText(item.Row.Info);
            }

            siblings.Sort((a, b) =>
            {
                int left = Position(a, top), right = Position(b, top);
                return left != right ? left.CompareTo(right) : Compare(a, b);
            });
        }

        private int Position(Item item, bool top)
        {
            if (top && _top is not null)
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

    private static List<ProcessLine> Flat(IEnumerable<ProcessRow> rows, Order order, WslPart? wsl)
    {
        var items = rows.Select(Item.Own).ToList();
        foreach (var item in items)
        {
            if (item.Row.Key == wsl?.Key)
                item.Kind = LineKind.Wsl;
        }

        order.Sort(items, top: false);
        return items.ConvertAll(item => Plain(item, 0));
    }

    private static ProcessLine Plain(Item item, int depth) => item.Line(depth, isApp: false, children: 0, expanded: null);

    // The index of each row's parent, or -1. There are no cycles in the result. The process of "apart" has no parent and no child.
    private static int[] Parents(IReadOnlyList<ProcessRow> rows, ProcessKey? apart = null)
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

            parents[i] = info.Key == apart || (parent >= 0 && rows[parent].Key == apart) ? -1 : parent;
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

    private static List<ProcessLine> Tree(IReadOnlyList<ProcessRow> rows, ProcessListOptions options, Order order, int top, WslPart? wsl)
    {
        var parents = Parents(rows, wsl?.Key);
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
        Push(roots, top);
        while (pending.TryPop(out var next))
        {
            var (item, index, depth) = next;
            var row = item.Row;
            if (row.Key == wsl?.Key)
            {
                wsl.Add(lines, item, options, order);
                continue;
            }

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

            order.Sort(items, top: false);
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

    private static List<ProcessLine> Apps(IReadOnlyList<ProcessRow> rows, ProcessListOptions options, Order order, int depth, WslPart? wsl)
    {
        var parents = Parents(rows, wsl?.Key);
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

        order.Sort(items, top: true);
        var lines = new List<ProcessLine>(rows.Count);
        foreach (var item in items)
        {
            if (item.Row.Key == wsl?.Key)
            {
                wsl.Add(lines, item, options, order);
                continue;
            }

            if (!membersOf.TryGetValue(item, out var app))
            {
                lines.Add(Plain(item, depth));
                continue;
            }

            var (top, members) = app;
            bool expanded = options.Toggled.Contains(item.Row.Key);
            int others = members.Count(member => member != top && !rows[member].Ended);
            lines.Add(item.Line(depth, isApp: true, others, expanded) with { Ports = Ports(rows, members), UsersDiffer = UsersDiffer(rows, members, top) });
            if (!expanded)
                continue;

            var own = members.ConvertAll(member => Item.Own(rows[member]));
            order.Sort(own, top: false);
            foreach (var process in own)
                lines.Add(Plain(process, depth + 1));
        }

        return lines;
    }

    // What of the rows is of WSL, when there is a virtual machine.
    private sealed class WslPart
    {
        /// <summary>The key of the virtual machine's process.</summary>
        public required ProcessKey Key;

        /// <summary>The rows of Windows, with that of the virtual machine as the line of WSL shows it.</summary>
        public required IReadOnlyList<ProcessRow> Windows;

        /// <summary>The rows of the distros that are read.</summary>
        public required IReadOnlyList<ProcessRow> Guests;

        public required IReadOnlyList<WslDistro> Distros;
        public required ProcessRow Machine;

        public static WslPart? Of(IReadOnlyList<ProcessRow> rows, IReadOnlyList<WslDistro> distros)
        {
            var windows = rows.Where(row => row.Key.System.Length == 0).ToList();
            var live = windows.Where(row => !row.Ended).Select(row => row.Info).ToList();
            if (WslRules.VirtualMachine(live, distros.Count > 0) is not { } vm)
                return null;

            var read = distros.Where(distro => distro.State == WslState.Current).Select(distro => distro.Name).ToHashSet();
            var guests = rows.Where(row => read.Contains(row.Key.System)).ToList();
            var alive = guests.Where(row => !row.Ended).ToList();
            int at = windows.FindIndex(row => row.Key == vm.Key && !row.Ended);
            var machine = windows[at];
            // All of its working set is free once WSL is shut down, and Windows counts no disk use of it.
            windows[at] = machine with
            {
                Title = WslTitle,
                Info = machine.Info with { Memory = machine.Info.Resident ?? machine.Info.Memory },
                DiskRate = alive.Aggregate((double?)null, (sum, row) => Sum(sum, row.DiskRate)),
                ReadRate = alive.Aggregate((double?)null, (sum, row) => Sum(sum, row.ReadRate)),
                WriteRate = alive.Aggregate((double?)null, (sum, row) => Sum(sum, row.WriteRate)),
            };
            return new() { Key = vm.Key, Windows = windows, Guests = guests, Distros = distros, Machine = machine };
        }

        // The line of WSL, and when it is expanded the distros with theirs, and the cache.
        public void Add(List<ProcessLine> lines, Item item, ProcessListOptions options, Order order)
        {
            item.Kind = LineKind.Wsl;
            if (Distros.Count == 0)
            {
                lines.Add(Plain(item, 0));
                return;
            }

            bool expanded = options.Toggled.Contains(Key);
            var line = item.Line(0, isApp: false, Guests.Count(row => !row.Ended), expanded);
            lines.Add(expanded ? line : line with { Ports = Ports(Guests, [.. Enumerable.Range(0, Guests.Count)]) });
            if (!expanded)
                return;

            var bySystem = Guests.ToLookup(row => row.Key.System);
            var distros = new Dictionary<Item, WslDistro>(Distros.Count);
            foreach (var distro in Distros)
            {
                var total = new Total();
                foreach (var row in bySystem[distro.Name])
                    total.Add(row);
                var entry = Item.Of(StandIn(DistroKey(distro.Name), distro.Name, total.Memory, total.Resident), total);
                entry.Kind = LineKind.Distro;
                distros[entry] = distro;
            }

            var sorted = distros.Keys.ToList();
            order.Sort(sorted, top: false);
            foreach (var entry in sorted)
            {
                var distro = distros[entry];
                var own = bySystem[distro.Name].ToList();
                bool? open = own.Count == 0 ? null : !options.Toggled.Contains(entry.Row.Key);
                lines.Add(entry.Line(1, isApp: false, own.Count(row => !row.Ended), open) with
                {
                    Distro = distro,
                    Ports = open == false ? Ports(own, [.. Enumerable.Range(0, own.Count)]) : [],
                });
                if (open == true)
                    lines.AddRange(options.View == ProcessView.Tree ? Tree(own, options, order, 2, null) : Apps(own, options, order, 2, null));
            }

            AddCache(lines);
        }

        // Only when all distros are read is the rest known to be no process's.
        private void AddCache(List<ProcessLine> lines)
        {
            if (Machine.Info.Resident is not { } resident || Distros.Any(distro => distro.State != WslState.Current))
                return;

            var alive = Guests.Where(row => !row.Ended).ToList();
            long left = resident - alive.Sum(row => row.Info.Memory);
            if (left <= 0)
                return;

            var total = new Total { Cpu = Math.Max(0, Machine.CpuShare - alive.Sum(row => row.CpuShare)), Memory = left, Resident = left };
            var entry = Item.Of(StandIn(CacheKey, CacheTitle, left, left), total);
            entry.Kind = LineKind.Cache;
            lines.Add(Plain(entry, 1));
        }

        private static ProcessRow StandIn(ProcessKey key, string title, long memory, long? resident) =>
            new(new ProcessInfo { Key = key, ParentPid = 0, Name = title, Cpu = TimeSpan.Zero, Memory = memory, Resident = resident },
                title, 0, null, Ended: false);
    }
}
