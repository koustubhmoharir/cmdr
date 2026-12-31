namespace Processes.Core.Tests;

public class ProcessListWslTests
{
    private const long Mega = 1024 * 1024;

    private static ProcessRow Row(int pid, string title, int parent = 0, long memory = 1, double cpu = 0, double? disk = 0,
        long? resident = null, int[]? ports = null, string system = "", bool ended = false, string? user = null)
    {
        var info = Make.Info(pid, parent, name: title, memory: memory * Mega, system: system, ports: ports, user: user) with
        {
            Resident = resident * Mega,
            Threads = 2,
        };
        return new ProcessRow(info, title, cpu, disk, ended) { ReadRate = disk, WriteRate = 0 };
    }

    // The virtual machine is below vmwp.exe, as on Windows.
    private static List<ProcessRow> Windows(long working = 5000, double cpu = 20, string machine = "vmmemWSL") =>
    [
        Row(100, "vmwp.exe", memory: 30),
        Row(101, machine, parent: 100, memory: 900, cpu: cpu, disk: 0, resident: working),
        Row(4, "System", memory: 1),
        Row(200, "code.exe", memory: 400, cpu: 1, resident: 500),
    ];

    // The same PIDs as each other and as processes of Windows.
    private static List<ProcessRow> Fedora() =>
    [
        Row(1, "init", memory: 10, system: "fedora", resident: 10),
        Row(100, "server", parent: 1, memory: 600, cpu: 5, disk: 3, resident: 700, ports: [3000], system: "fedora"),
        Row(101, "worker", parent: 100, memory: 100, cpu: 1, disk: 1, resident: 100, system: "fedora"),
        Row(200, "single", parent: 1, memory: 50, resident: 60, system: "fedora"),
    ];

    private static List<ProcessRow> Docker() =>
    [
        Row(1, "init", memory: 5, system: "docker", resident: 5),
        Row(100, "dockerd", parent: 1, memory: 200, cpu: 2, disk: 10, resident: 250, system: "docker"),
    ];

    private static WslDistro Read(string name) => new(name, WslState.Current, Make.Snapshot(1));

    private static readonly WslDistro[] Both = [Read("fedora"), Read("docker")];

    private static List<ProcessRow> All() => [.. Windows(), .. Fedora(), .. Docker()];

    private static IReadOnlyList<ProcessLine> Build(IReadOnlyList<ProcessRow> rows, IReadOnlyList<WslDistro>? distros,
        ProcessView view = ProcessView.Apps, ProcessSort sort = ProcessSort.Memory, bool descending = true, string filter = "",
        ProcessKey[]? toggled = null, IReadOnlyList<ProcessLine>? keep = null) =>
        ProcessList.Build(rows, new(view, sort, descending, filter, (toggled ?? []).ToHashSet(), keep) { Distros = distros });

    private static ProcessKey Machine => new("", 101, 101);

    private static string Shown(IEnumerable<ProcessLine> lines) =>
        string.Join(",", lines.Select(line => new string('.', line.Depth) + line.Process.Title));

    private static ProcessLine Line(IEnumerable<ProcessLine> lines, string title, string system = "") =>
        lines.Single(line => line.Process.Title == title && line.Process.Key.System == system);

    [Fact]
    public void InAppsWslIsOneCollapsedLineAtTheTopOutOfItsParent()
    {
        var lines = Build(All(), Both);

        Assert.Equal("WSL,code.exe,vmwp.exe,System", Shown(lines));
        var wsl = lines[0];
        Assert.Equal((LineKind.Wsl, Machine, false, (bool?)false), (wsl.Kind, wsl.Process.Key, wsl.IsApp, wsl.Expanded));
        // Its private memory is its working set, and its disk use that of the distros. The rest is of Windows.
        Assert.Equal((5000 * Mega, 5000 * Mega, 20.0, 2), (wsl.Memory, wsl.Resident!.Value, wsl.CpuShare, wsl.Threads));
        Assert.Equal((14.0, 14.0, 0.0), (wsl.DiskRate!.Value, wsl.ReadRate!.Value, wsl.WriteRate!.Value));
        Assert.Equal(6, wsl.Children);
        Assert.Equal([3000], wsl.Ports);
        Assert.Equal(30 * Mega, Line(lines, "vmwp.exe").Memory);
    }

    [Fact]
    public void ExpandedItHasTheDistrosSortedWithTheirAppsAndTheCacheLast()
    {
        var lines = Build(All(), Both, toggled: [Machine]);

        Assert.Equal("WSL,.fedora,..server,..single,..init,.docker,..dockerd,..init,.Linux cache and system,code.exe,vmwp.exe,System",
            Shown(lines));
        var fedora = Line(lines, "fedora", "fedora");
        Assert.Equal((LineKind.Distro, ProcessList.DistroKey("fedora"), (bool?)true), (fedora.Kind, fedora.Process.Key, fedora.Expanded));
        Assert.Equal((760 * Mega, 870 * Mega, 6.0, 4.0, 4), (fedora.Memory, fedora.Resident!.Value, fedora.CpuShare, fedora.DiskRate!.Value,
            fedora.Children));
        Assert.Equal("fedora", fedora.Distro!.Name);
        Assert.Empty(fedora.Ports);
        var server = Line(lines, "server", "fedora");
        Assert.Equal((true, 700 * Mega, 1), (server.IsApp, server.Memory, server.Children));

        // The working set and the CPU of the virtual machine less the private memory and CPU of the distros.
        var cache = lines.Single(line => line.Kind == LineKind.Cache);
        Assert.Equal((ProcessList.CacheKey, 1, 12.0, (5000 - 965) * Mega), (cache.Process.Key, cache.Depth, cache.CpuShare, cache.Memory));
        Assert.Equal((4035 * Mega, (bool?)null), (cache.Resident!.Value, cache.Expanded));
        Assert.Equal((null, null, null, null), (cache.Commit, cache.Swap, cache.DiskRate, cache.Handles));

        // By name the distros are sorted as siblings are, and the cache stays last.
        var named = Build(All(), Both, sort: ProcessSort.Name, descending: false, toggled: [Machine]);
        Assert.Equal([".docker", ".fedora", ".Linux cache and system"],
            named.Where(line => line.Depth == 1).Select(line => "." + line.Process.Title));
    }

    [Fact]
    public void ADistroAndItsAppsKeepWhatIsToggled()
    {
        var lines = Build(All(), Both, toggled: [Machine, ProcessList.DistroKey("docker"), new ProcessKey("fedora", 100, 100)]);

        Assert.Equal("WSL,.fedora,..server,...server,...worker,..single,..init,.docker,.Linux cache and system,code.exe,vmwp.exe,System",
            Shown(lines));
        var docker = Line(lines, "docker", "docker");
        Assert.Equal(((bool?)false, 2), (docker.Expanded, docker.Children));
        // The app of the same PID in Windows is not expanded by that of the distro.
        Assert.DoesNotContain(lines, line => line.Depth == 1 && line.Process.Key.System.Length == 0 && line.Kind == LineKind.Process);
    }

    [Fact]
    public void InTheTreeWslIsCollapsedAndWhatIsBelowADistroIsExpanded()
    {
        var lines = Build(All(), Both, ProcessView.Tree);

        Assert.Equal("WSL,code.exe,vmwp.exe,System", Shown(lines));
        Assert.Equal((bool?)false, lines[0].Expanded);
        Assert.Equal([3000], lines[0].Ports);
        // Its totals are not in those of its parent, which has no children left.
        var parent = Line(lines, "vmwp.exe");
        Assert.Equal((30 * Mega, 0, (bool?)null), (parent.Memory, parent.Children, parent.Expanded));

        var open = Build(All(), Both, ProcessView.Tree, toggled: [Machine]);
        Assert.Equal("WSL,.fedora,..init,...server,....worker,...single,.docker,..init,...dockerd,.Linux cache and system,"
            + "code.exe,vmwp.exe,System", Shown(open));

        var shut = Build(All(), Both, ProcessView.Tree, toggled: [Machine, ProcessList.DistroKey("fedora"), new ProcessKey("docker", 1, 1)]);
        Assert.Equal("WSL,.fedora,.docker,..init,.Linux cache and system,code.exe,vmwp.exe,System", Shown(shut));
        Assert.Equal([3000], Line(shut, "fedora", "fedora").Ports);
        Assert.Equal(205 * Mega, Line(shut, "init", "docker").Memory);
    }

    [Fact]
    public void InFlatThereAreNoLinesOfDistrosAndCacheAndWslIsOneProcess()
    {
        var lines = Build(All(), Both, ProcessView.Flat);

        Assert.Equal(10, lines.Count);
        Assert.All(lines, line => Assert.Equal((0, (bool?)null), (line.Depth, line.Expanded)));
        var wsl = Assert.Single(lines, line => line.Kind == LineKind.Wsl);
        Assert.Equal(("WSL", 5000 * Mega, 14.0), (wsl.Process.Title, wsl.Memory, wsl.DiskRate!.Value));
        Assert.DoesNotContain(lines, line => line.Kind is LineKind.Distro or LineKind.Cache);
        Assert.Equal("WSL", lines[0].Process.Title);
    }

    [Theory]
    [InlineData(ProcessView.Apps)]
    [InlineData(ProcessView.Tree)]
    [InlineData(ProcessView.Flat)]
    public void FindMatchesTheDistroAndBothNamesOfWsl(ProcessView view)
    {
        string Found(string filter) => Shown(Build(All(), Both, view, ProcessSort.Name, false, filter));

        Assert.Equal("dockerd,init", Found("docker"));
        Assert.Equal("server,single,worker,init".Split(',').Order(), Found("fedora").Split(',').Order());
        Assert.Equal("WSL", Found("wsl"));
        Assert.Equal("WSL", Found("vmmem"));
        Assert.Equal("server", Found(":3000 fedora"));
        Assert.Equal("", Found("cache"));
        Assert.Equal(LineKind.Wsl, Assert.Single(Build(All(), Both, view, filter: "vmmem")).Kind);
    }

    [Theory]
    [InlineData(WslState.Reading)]
    [InlineData(WslState.Idle)]
    [InlineData(WslState.Failed)]
    public void ADistroThatIsNotReadHasNothingBelowItAndThereIsNoCache(WslState state)
    {
        WslDistro[] distros = [Read("fedora"), new("docker", state, Error: state == WslState.Failed ? "no shell" : null)];

        // Rows that are left of it are not shown.
        var lines = Build(All(), distros, toggled: [Machine]);

        Assert.Equal("WSL,.fedora,..server,..single,..init,.docker,code.exe,vmwp.exe,System", Shown(lines));
        var docker = Line(lines, "docker", "docker");
        Assert.Equal(((bool?)null, state), (docker.Expanded, docker.Distro!.State));
        Assert.Equal((null, null, null), (docker.Resident, docker.Commit, docker.DiskRate));
        Assert.Equal(4.0, lines[0].DiskRate);
        Assert.Empty(Build(All(), distros, filter: "docker"));
    }

    [Fact]
    public void WithNoDistroReadTheDiskUseOfWslIsUnknown()
    {
        var lines = Build(All(), [new("fedora", WslState.Reading)]);

        Assert.Null(lines[0].DiskRate);
        Assert.Null(lines[0].ReadRate);
    }

    [Fact]
    public void TheCacheIsThereOnlyWhenMemoryIsLeftAndItsCpuIsNeverBelowZero()
    {
        ProcessLine? Cache(long working, double cpu, IEnumerable<ProcessRow>? more = null) =>
            Build([.. Windows(working, cpu), .. Fedora(), .. Docker(), .. more ?? []], Both, toggled: [Machine])
                .SingleOrDefault(line => line.Kind == LineKind.Cache);

        Assert.Null(Cache(965, 20));
        Assert.Null(Cache(100, 20));
        Assert.Equal((Mega, 0.0), (Cache(966, 3)!.Memory, Cache(966, 3)!.CpuShare));
        // An ended process counts in nothing.
        var ended = Row(300, "gone", memory: 500, cpu: 50, system: "fedora", ended: true);
        Assert.Equal((35 * Mega, 12.0), (Cache(1000, 20, [ended])!.Memory, Cache(1000, 20, [ended])!.CpuShare));
    }

    [Fact]
    public void AVirtualMachineWithoutDistrosIsWslWithNothingBelow()
    {
        var lines = Build(Windows(), [], toggled: [Machine]);

        Assert.Equal("WSL,code.exe,vmwp.exe,System", Shown(lines));
        Assert.Equal((LineKind.Wsl, (bool?)null, (double?)null), (lines[0].Kind, lines[0].Expanded, lines[0].DiskRate));
    }

    [Theory]
    [InlineData(ProcessView.Apps)]
    [InlineData(ProcessView.Tree)]
    [InlineData(ProcessView.Flat)]
    public void WithoutAVirtualMachineNothingOfWslIsInTheList(ProcessView view)
    {
        foreach (string filter in (string[])["", "e"])
        {
            var rows = Windows(machine: "other.exe");
            var plain = Build(rows, null, view, filter: filter);
            var with = Build([.. rows, .. Fedora()], Both, view, filter: filter);

            Assert.Equal(Shown(plain), Shown(with));
            Assert.All(with, line => Assert.Equal((LineKind.Process, ""), (line.Kind, line.Process.Key.System)));
            Assert.Equal(plain.Select(line => (line.Memory, line.Children)), with.Select(line => (line.Memory, line.Children)));
        }
    }

    [Fact]
    public void ASingleVmmemIsTheMachineOnlyWhileDistrosRun()
    {
        Assert.Equal(LineKind.Wsl, Build(Windows(machine: "vmmem"), Both)[0].Kind);
        Assert.DoesNotContain(Build(Windows(machine: "vmmem"), []), line => line.Kind == LineKind.Wsl);
        Assert.DoesNotContain(Build([.. Windows(machine: "vmmem"), Row(300, "vmmem")], Both), line => line.Kind == LineKind.Wsl);
    }

    [Fact]
    public void WithoutDistrosAProcessCalledVmmemIsAProcessLikeAnyOther()
    {
        var lines = Build(Windows(), null);

        Assert.Equal("vmwp.exe,code.exe,System", Shown(lines));
        Assert.Equal((930 * Mega, LineKind.Process), (lines[0].Memory, lines[0].Kind));
    }

    [Theory]
    [InlineData(ProcessView.Apps)]
    [InlineData(ProcessView.Tree)]
    public void TheOrderIsKeptWithTheLinesThatAreNoProcesses(ProcessView view)
    {
        ProcessKey[] toggled = [Machine];
        var before = Build(All(), Both, view, toggled: toggled);

        // Everything that sorts turns around: docker, code.exe and single are now the largest.
        List<ProcessRow> rows = [.. All().Select(row => row.Title is "dockerd" or "code.exe" or "single"
            ? row with { Info = row.Info with { Memory = 90000 * Mega } } : row)];
        Assert.NotEqual(Shown(before), Shown(Build(rows, Both, view, toggled: toggled)));
        var cache = Shown(Build(rows, Both, view, toggled: toggled, keep: before));
        Assert.Equal(Shown(before).Replace(",.Linux cache and system", ""), cache.Replace(",.Linux cache and system", ""));
    }

    [Fact]
    public void AnAppOfADistroKeepsItsPlaceWhenItBecomesOne()
    {
        var before = Build(All(), Both, toggled: [Machine]);
        // single, the second of fedora, gets a child.
        var rows = All();
        rows.Add(Row(201, "child", parent: 200, memory: 1, system: "fedora"));

        var after = Build(rows, Both, toggled: [Machine], keep: before);

        Assert.Equal(["server", "single", "init"],
            after.Where(line => line.Depth == 2 && line.Process.Key.System == "fedora").Select(line => line.Process.Title));
        Assert.True(Line(after.Where(line => line.Depth == 2), "single", "fedora").IsApp);
    }

    [Fact]
    public void DescendantsSpareTheFirstProcessOfEachSystemByItsNumber()
    {
        List<ProcessRow> rows =
        [
            Row(4, "System"), Row(1, "one"), Row(2, "four", parent: 4),
            Row(1, "init", system: "fedora"), Row(4, "kworker", parent: 1, system: "fedora"),
        ];
        string Targets(bool windows, params ProcessKey[] keys) =>
            string.Join(",", ProcessList.Descendants(rows, keys, windows).Select(row => row.Title));
        ProcessKey[] all = [.. rows.Select(row => row.Key)];

        Assert.Equal("one,four,kworker", Targets(true, all));
        // Without Windows, the system smgr runs on spares PID 1 too.
        Assert.Equal("System,four,kworker", Targets(false, all));
    }

    [Fact]
    public void TheSamePidOfSeveralSystemsIsSeveralProcesses()
    {
        var rows = All();

        var targets = ProcessList.Descendants(rows, [new ProcessKey("fedora", 100, 100)], windows: true);

        Assert.Equal(["fedora 100", "fedora 101"], targets.Select(row => $"{row.Key.System} {row.Key.Pid}"));
        Assert.Equal(["docker 100"],
            ProcessList.Descendants(rows, [new ProcessKey("docker", 100, 100)], windows: true).Select(row => $"{row.Key.System} {row.Key.Pid}"));
    }

    [Fact]
    public void TheVirtualMachineIsNeverATarget()
    {
        var rows = Windows();

        Assert.Equal(["vmwp.exe"],
            ProcessList.Descendants(rows, [new ProcessKey("", 100, 100)], windows: true, never: Machine).Select(row => row.Title));
        Assert.Empty(ProcessList.Descendants(rows, [Machine], windows: true, never: Machine));
    }
}
