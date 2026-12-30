namespace Processes.Core.Tests;

public class ProcessListTests
{
    private static IReadOnlyList<ProcessLine> Build(IEnumerable<ProcessRow> rows, ProcessView view = ProcessView.Flat, ProcessSort sort = ProcessSort.Pid,
        bool descending = false, string filter = "", int[]? toggled = null, IReadOnlyList<ProcessLine>? keep = null)
    {
        var list = rows.ToList();
        var keys = list.Where(r => toggled?.Contains(r.Key.Pid) == true).Select(r => r.Key).ToHashSet();
        return ProcessList.Build(list, new ProcessListOptions(view, sort, descending, filter, keys, keep));
    }

    // "pid" or "pid*" for an app line, after one dot for each level.
    private static string Shape(IReadOnlyList<ProcessLine> lines) =>
        string.Join(" ", lines.Select(l => new string('.', l.Depth) + l.Process.Key.Pid + (l.IsApp ? "*" : "")));

    [Fact]
    public void A_read_is_filled_with_what_only_another_read_was_given()
    {
        var root = Make.Info(5, name: "node") with { Program = null, Disk = null, Ports = [80], User = "me" };
        var own = root with { Program = "/bin/node", Disk = 7, Ports = [], User = "other" };
        ProcessSnapshot Of(params ProcessInfo[] infos) => new(TimeSpan.FromSeconds(1), infos, 1, 1, 2);
        var other = Make.Info(6, name: "gone") with { Program = null };
        var filled = Of(root, other).FilledFrom(Of(own, Make.Info(9, name: "new")));
        Assert.Equal(2, filled.Processes.Count);
        Assert.Equal(("/bin/node", 7L, "me", 80), (filled.Processes[0].Program, filled.Processes[0].Disk, filled.Processes[0].User, filled.Processes[0].Ports[0]));
        Assert.Null(filled.Processes[1].Program);
        Assert.Equal(new ProcessDetails("/a", null), new ProcessDetails(null, null).FilledFrom(new("/a", null)));
    }

    [Fact]
    public void Flat_has_a_line_for_each_process()
    {
        var lines = Build([Make.Row(11, parent: 10), Make.Row(10)]);

        Assert.Equal("10 11", Shape(lines));
        Assert.All(lines, l => Assert.Equal((0, false, (bool?)null, 0), (l.Depth, l.IsApp, l.Expanded, l.Children)));
    }

    [Fact]
    public void The_tree_has_true_parents_expanded_with_own_values_and_the_number_of_descendants()
    {
        var lines = Build([Make.Row(10, memory: 1), Make.Row(11, 10, memory: 2), Make.Row(12, 11, memory: 4)], ProcessView.Tree);

        Assert.Equal("10 .11 ..12", Shape(lines));
        Assert.Equal([1, 2, 4], lines.Select(l => l.Memory));
        Assert.Equal([2, 1, 0], lines.Select(l => l.Children));
        Assert.Equal([true, true, null], lines.Select(l => l.Expanded));
    }

    [Fact]
    public void A_collapsed_line_has_the_totals_without_ended_processes()
    {
        var rows = new[]
        {
            Make.Row(10, cpu: 1, memory: 1, disk: null), Make.Row(11, 10, cpu: 2, memory: 2, disk: 5),
            Make.Row(12, 11, cpu: 4, memory: 4, disk: null), Make.Row(13, 10, cpu: 8, memory: 8, disk: 9, ended: true),
        };

        var line = Assert.Single(Build(rows, ProcessView.Tree, toggled: [10]));

        Assert.Equal((false, 2, 3d, 7L, 5d), (line.Expanded, line.Children, line.CpuShare - 4, line.Memory, line.DiskRate));
    }

    [Theory]
    [InlineData(ProcessView.Tree)]
    [InlineData(ProcessView.Apps)]
    public void A_line_for_several_has_the_totals_of_cpu_time_threads_and_handles(ProcessView view)
    {
        ProcessRow Row(int pid, int parent, int threads, int? handles, string? user, bool ended = false) =>
            new(Make.Info(pid, parent, user: user, cpu: threads) with { Threads = threads, Handles = handles }, "p" + pid, 0, 0, ended);
        var rows = new[] { Row(10, 0, 1, null, "me"), Row(11, 10, 2, 5, "me"), Row(12, 11, 4, 7, "me"), Row(13, 10, 8, 100, "other", ended: true) };

        // Apps are collapsed by default, and a tree line when it is toggled.
        var line = Build(rows, view, toggled: view == ProcessView.Tree ? [10] : [])[0];

        Assert.Equal((TimeSpan.FromSeconds(7), 7, 12, false), (line.CpuTime, line.Threads, line.Handles, line.UsersDiffer));
        rows[2] = Row(12, 11, 4, null, null);
        line = Build(rows, view, toggled: view == ProcessView.Tree ? [10] : [])[0];
        Assert.Equal((5, true), (line.Handles, line.UsersDiffer));
        rows = [Row(10, 0, 1, null, "me"), Row(11, 10, 1, null, "me")];
        Assert.Null(Build(rows, view, toggled: view == ProcessView.Tree ? [10] : [])[0].Handles);
    }

    [Theory]
    [InlineData(ProcessSort.CpuTime)]
    [InlineData(ProcessSort.Threads)]
    [InlineData(ProcessSort.Handles)]
    public void Lines_are_sorted_by_their_totals(ProcessSort sort)
    {
        ProcessRow Row(int pid, int parent, int value) =>
            new(Make.Info(pid, parent, cpu: value) with { Threads = value, Handles = value }, "p" + pid, 0, 0, false);

        var lines = Build([Row(10, 0, 5), Row(11, 0, 3), Row(12, 11, 4)], ProcessView.Tree, sort, descending: true, toggled: [11]);

        Assert.Equal([11, 10], lines.Select(line => line.Process.Key.Pid));
    }

    [Fact]
    public void A_total_disk_rate_is_null_only_when_all_are()
    {
        var line = Assert.Single(Build([Make.Row(10, disk: null), Make.Row(11, 10, disk: null)], ProcessView.Tree, toggled: [10]));

        Assert.Null(line.DiskRate);
    }

    [Fact]
    public void Tree_siblings_are_sorted_by_their_subtree_also_when_expanded()
    {
        var rows = new[] { Make.Row(10, memory: 5), Make.Row(11, memory: 1), Make.Row(12, 11, memory: 10) };

        Assert.Equal("11 .12 10", Shape(Build(rows, ProcessView.Tree, ProcessSort.Memory, descending: true)));
    }

    [Theory]
    [InlineData(20, 10, "10 11")]
    [InlineData(10, 10, "11 .10")]
    [InlineData(5, 10, "11 .10")]
    public void A_parent_must_have_started_no_later_than_the_child(long parentStarted, long childStarted, string shape)
    {
        var rows = new[] { Make.Row(11, started: parentStarted), Make.Row(10, 11, started: childStarted) };

        Assert.Equal(shape, Shape(Build(rows, ProcessView.Tree)));
    }

    [Fact]
    public void A_reused_pid_gives_the_child_to_the_owner_that_was_there_when_it_started()
    {
        var rows = new[] { Make.Row(11, started: 1, ended: true, title: "old"), Make.Row(11, started: 30, title: "new"), Make.Row(12, 11, started: 2) };

        var lines = Build(rows, ProcessView.Tree);

        Assert.Equal("new old p12", string.Join(" ", lines.Select(l => l.Process.Title)));
        Assert.Equal(1, lines[2].Depth);
    }

    [Fact]
    public void A_parent_of_another_system_does_not_count()
    {
        var rows = new[] { Make.Row(11), Make.Row(12, 11, system: "fedora") };

        Assert.Equal("11 12", Shape(Build(rows, ProcessView.Tree)));
    }

    [Theory]
    [InlineData(ProcessView.Tree)]
    [InlineData(ProcessView.Apps)]
    public void A_cycle_loses_no_process(ProcessView view)
    {
        var rows = new[]
        {
            Make.Row(10, 12, started: 1), Make.Row(11, 10, started: 1), Make.Row(12, 11, started: 1), Make.Row(13, 12, started: 1),
            Make.Row(14, 14, started: 1),
        };

        var lines = Build(rows, view, toggled: view == ProcessView.Apps ? [10] : null);

        Assert.Equal([10, 11, 12, 13, 14], lines.Where(l => !l.IsApp).Select(l => l.Process.Key.Pid).Order());
    }

    private static ProcessRow[] Apps() =>
    [
        Make.Row(1, name: "systemd"),
        Make.Row(10, 1, name: "bash", memory: 1),
        Make.Row(20, 10, name: "code", memory: 100, cpu: 1),
        Make.Row(21, 20, name: "code", memory: 30, cpu: 2),
        Make.Row(22, 21, name: "bash", memory: 5, args: ["bash", "x.sh"]),
        Make.Row(23, 21, name: "bash", memory: 3),
        Make.Row(24, 23, name: "vim", memory: 2),
    ];

    [Fact]
    public void An_app_is_the_highest_ancestor_below_a_launcher_and_launchers_are_apps_of_their_own()
    {
        var lines = Build(Apps(), ProcessView.Apps);

        Assert.Equal("1 10 20* 23 24", Shape(lines));
        var app = lines[2];
        Assert.Equal((2, false, 3d, 135L), (app.Children, app.Expanded, app.CpuShare, app.Memory));
        Assert.All(lines.Where(l => !l.IsApp), l => Assert.Null(l.Expanded));
    }

    [Fact]
    public void An_expanded_app_has_all_its_processes_below_it_in_the_chosen_sort()
    {
        var lines = Build(Apps(), ProcessView.Apps, ProcessSort.Memory, toggled: [20]);

        Assert.Equal("1 10 24 23 20* .22 .21 .20", Shape(lines));
    }

    [Fact]
    public void Ended_processes_are_not_counted_in_an_app()
    {
        var rows = new[] { Make.Row(20, memory: 2), Make.Row(21, 20, memory: 4), Make.Row(22, 20, memory: 8, ended: true) };

        var line = Assert.Single(Build(rows, ProcessView.Apps));

        Assert.Equal((true, 1, 6L), (line.IsApp, line.Children, line.Memory));
    }

    [Theory]
    [InlineData(ProcessView.Apps)]
    [InlineData(ProcessView.Tree)]
    [InlineData(ProcessView.Flat)]
    public void With_a_filter_the_list_is_flat_in_all_views(ProcessView view)
    {
        var lines = Build(Apps(), view, filter: "code", toggled: [20]);

        Assert.Equal("20 21", Shape(lines));
        Assert.All(lines, l => Assert.Equal((false, (bool?)null, 0), (l.IsApp, l.Expanded, l.Children)));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("SERVER.JS", true)]
    [InlineData("MainTh", true)]
    [InlineData("--port 3000", true)]
    [InlineData("usr/bin", true)]
    [InlineData("joe", true)]
    [InlineData("web", true)]
    [InlineData("4321", true)]
    [InlineData("432", false)]
    [InlineData("joe web :30", true)]
    [InlineData("joe nothing", false)]
    [InlineData(":3001", true)]
    [InlineData(":8", true)]
    [InlineData(":000", false)]
    [InlineData(":4321", false)]
    [InlineData(":", true)]
    [InlineData("title:80", false)]
    [InlineData(":x", false)]
    public void A_filter_matches_every_word_in_one_of_the_details(string filter, bool expected)
    {
        var info = Make.Info(4321, name: "MainThread", args: ["node", "server.js", "--port", "3000"], program: "/usr/bin/node", user: "joe",
            service: "web", ports: [3001, 8080]);

        Assert.Equal(expected, ProcessList.Matches(new ProcessRow(info, "title", 0, 0, false), filter));
    }

    [Fact]
    public void A_colon_alone_matches_no_process_without_ports() => Assert.False(ProcessList.Matches(Make.Row(1, title: "a:b"), ":"));

    [Theory]
    [InlineData(ProcessSort.Cpu, false, "2 3 1 4")]
    [InlineData(ProcessSort.Cpu, true, "4 1 2 3")]
    [InlineData(ProcessSort.Memory, false, "1 3 4 2")]
    [InlineData(ProcessSort.Memory, true, "2 3 4 1")]
    [InlineData(ProcessSort.Disk, false, "2 1 4 3")]
    [InlineData(ProcessSort.Disk, true, "4 1 2 3")]
    [InlineData(ProcessSort.Name, false, "2 1 3 4")]
    [InlineData(ProcessSort.Name, true, "4 1 3 2")]
    [InlineData(ProcessSort.Pid, false, "1 2 3 4")]
    [InlineData(ProcessSort.Pid, true, "4 3 2 1")]
    [InlineData(ProcessSort.Command, false, "4 1 2 3")]
    [InlineData(ProcessSort.Command, true, "2 1 4 3")]
    public void The_chosen_value_is_reversed_and_ties_are_not(ProcessSort sort, bool descending, string expected)
    {
        var rows = new[]
        {
            Make.Row(1, title: "B", cpu: 1.04, memory: 1, disk: 5, args: ["m"]),
            Make.Row(2, title: "a", cpu: 0.5, memory: 9, disk: 1, args: ["z"]),
            Make.Row(3, title: "b", cpu: 0.5, memory: 5, disk: null),
            Make.Row(4, title: "c", cpu: 2, memory: 5, disk: 7, args: ["a", "b"]),
        };

        // Cpu 1.04 rounds to 1.0, and equal shares put the larger memory first in both directions.
        Assert.Equal(expected, Shape(Build(rows, sort: sort, descending: descending)));
    }

    [Fact]
    public void Shares_that_round_to_the_same_decimal_are_sorted_by_memory()
    {
        var rows = new[] { Make.Row(1, cpu: 1.04, memory: 1), Make.Row(2, cpu: 0.96, memory: 2) };

        Assert.Equal("2 1", Shape(Build(rows, sort: ProcessSort.Cpu, descending: true)));
    }

    [Fact]
    public void Kept_order_holds_and_new_lines_come_after_it_in_the_normal_order()
    {
        var before = Build([Make.Row(1, memory: 1), Make.Row(2, memory: 2)], sort: ProcessSort.Memory);

        var lines = Build([Make.Row(1, memory: 9), Make.Row(2, memory: 2), Make.Row(3, memory: 5), Make.Row(4, memory: 3)],
            sort: ProcessSort.Memory, keep: before);

        Assert.Equal("1 2 4 3", Shape(lines));
    }

    [Fact]
    public void Kept_order_holds_among_tree_siblings()
    {
        var before = Build([Make.Row(1), Make.Row(2, 1), Make.Row(3, 1)], ProcessView.Tree);

        var lines = Build([Make.Row(1), Make.Row(2, 1, memory: 1), Make.Row(3, 1, memory: 9), Make.Row(4, 1, memory: 99)],
            ProcessView.Tree, ProcessSort.Memory, descending: true, keep: before);

        Assert.Equal("1 .2 .3 .4", Shape(lines));
    }

    [Fact]
    public void Kept_order_leaves_the_first_process_of_an_expanded_app_where_it_was_among_the_others()
    {
        ProcessRow[] Rows(long first) => [Make.Row(20, memory: first), Make.Row(21, 20, memory: 5), Make.Row(22, 20, memory: 9), Make.Row(30, memory: 1)];
        var before = Build(Rows(7), ProcessView.Apps, ProcessSort.Memory, descending: true, toggled: [20]);
        Assert.Equal("20* .22 .20 .21 30", Shape(before));

        var lines = Build(Rows(100), ProcessView.Apps, ProcessSort.Memory, descending: true, toggled: [20], keep: before);

        Assert.Equal("20* .22 .20 .21 30", Shape(lines));
    }

    private static ProcessRow Listening(int pid, int parent, bool ended, params int[] ports) =>
        new(Make.Info(pid, parent, ports: ports), "p" + pid, 0, 0, ended);

    private static string PortsOf(IReadOnlyList<ProcessLine> lines) => string.Join(" ", lines.Select(l => string.Join(",", l.Ports)));

    private static ProcessRow[] Servers() =>
        [Listening(20, 0, false, 80), Listening(21, 20, false, 90, 80), Listening(22, 21, false, 22), Listening(23, 20, true, 7)];

    [Fact]
    public void An_app_line_has_the_ports_of_its_live_processes_and_each_process_its_own()
    {
        Assert.Equal("22,80,90", PortsOf(Build(Servers(), ProcessView.Apps)));
        Assert.Equal("22,80,90 80 90,80 22 7", PortsOf(Build(Servers(), ProcessView.Apps, toggled: [20])));
    }

    [Fact]
    public void A_collapsed_tree_line_has_the_ports_of_all_below_it_and_an_expanded_one_its_own()
    {
        Assert.Equal("22,80,90", PortsOf(Build(Servers(), ProcessView.Tree, toggled: [20])));
        Assert.Equal("80 22,80,90 7", PortsOf(Build(Servers(), ProcessView.Tree, toggled: [21])));
        Assert.Equal("80 90,80 22 7", PortsOf(Build(Servers(), ProcessView.Flat)));
    }

    [Fact]
    public void Kept_order_leaves_an_app_in_its_place_when_it_gains_or_loses_a_process()
    {
        ProcessRow[] one = [Make.Row(10, memory: 9), Make.Row(20, memory: 5), Make.Row(30, memory: 1)];
        ProcessRow[] two = [.. one, Make.Row(21, 20, memory: 50)];
        var plain = Build(one, ProcessView.Apps, ProcessSort.Memory, descending: true);

        var grown = Build(two, ProcessView.Apps, ProcessSort.Memory, descending: true, keep: plain);
        var shrunk = Build(one, ProcessView.Apps, ProcessSort.Memory, descending: false, keep: grown);

        Assert.Equal("10 20* 30", Shape(grown));
        Assert.Equal("10 20 30", Shape(shrunk));
    }

    [Fact]
    public void DescendantsAreTheLiveOnesBelowParentsFirstAndEachOnce()
    {
        ProcessRow[] rows =
        [
            Make.Row(5, parent: 20, started: 40),
            Make.Row(10, parent: 1),
            Make.Row(20, parent: 10),
            Make.Row(30, parent: 1),
            Make.Row(40, parent: 10, ended: true),
            // Older than the process that has its parent's PID, so that is not its parent.
            Make.Row(50, parent: 30, started: 2),
            Make.Row(1),
        ];
        string Below(params int[] pids) => string.Join(" ",
            ProcessList.Descendants(rows, [.. pids.Select(pid => rows.Single(row => row.Key.Pid == pid).Key)]).Select(row => row.Key.Pid));

        Assert.Equal("10 20 5", Below(10));
        Assert.Equal("10 20 5", Below(20, 10, 5));
        Assert.Equal("20 30 5", Below(20, 30));
        Assert.Equal("", Below(40));
        Assert.Equal("", Below(1));
        Assert.Equal("30", Below(1, 30));
    }

    [Fact]
    public void OnWindowsItIsPid4ThatIsNeverAmongTheDescendants()
    {
        ProcessRow[] rows = [Make.Row(4, parent: 0), Make.Row(100, parent: 4), Make.Row(1, parent: 0)];
        string Below(params int[] pids) => string.Join(" ",
            ProcessList.Descendants(rows, [.. pids.Select(pid => rows.Single(row => row.Key.Pid == pid).Key)], windows: true)
                .Select(row => row.Key.Pid));

        Assert.Equal("", Below(4));
        Assert.Equal("100 1", Below(4, 100, 1));
    }

    [Theory]
    [InlineData(ProcessSort.Resident)]
    [InlineData(ProcessSort.Commit)]
    [InlineData(ProcessSort.Swap)]
    [InlineData(ProcessSort.Read)]
    [InlineData(ProcessSort.Written)]
    [InlineData(ProcessSort.User)]
    [InlineData(ProcessSort.CpuTime)]
    [InlineData(ProcessSort.Threads)]
    [InlineData(ProcessSort.Handles)]
    [InlineData(ProcessSort.Started)]
    public void The_new_values_are_sorted_both_ways_with_unknown_ones_last(ProcessSort sort)
    {
        ProcessRow With(int pid, int? value)
        {
            var row = Make.Row(pid);
            var info = row.Info with
            {
                Resident = value, Commit = value, Swap = value, Handles = value, User = value?.ToString(),
                StartTime = value is { } s ? DateTimeOffset.FromUnixTimeSeconds(s) : null,
                Cpu = TimeSpan.FromSeconds(value ?? 0), Threads = value ?? 0,
            };
            return row with { Info = info, ReadRate = value, WriteRate = value };
        }

        ProcessRow[] rows = [With(1, 5), With(2, null), With(3, 2), With(4, 8)];
        // Processor time and threads are always known, and here are 0 for the one without a value.
        bool known = sort is ProcessSort.CpuTime or ProcessSort.Threads;

        Assert.Equal(known ? "2 3 1 4" : "3 1 4 2", Shape(Build(rows, sort: sort)));
        Assert.Equal(known ? "4 1 3 2" : "4 1 3 2", Shape(Build(rows, sort: sort, descending: true)));
    }

    [Fact]
    public void Totals_sum_what_is_known_and_are_unknown_when_nothing_is()
    {
        ProcessRow With(int pid, int parent, long? value, bool ended = false)
        {
            var row = Make.Row(pid, parent, ended: ended);
            return row with { Info = row.Info with { Resident = value, Commit = value * 2 }, ReadRate = value, WriteRate = null };
        }

        ProcessRow[] rows = [With(10, 0, null), With(11, 10, 3), With(12, 10, 4), With(13, 10, 100, ended: true)];

        foreach (var view in (ProcessView[])[ProcessView.Tree, ProcessView.Apps])
        {
            var top = Build(rows, view, toggled: view == ProcessView.Tree ? [10] : null)[0];
            Assert.Equal((7L, 14L, null, 7d, null), (top.Resident, top.Commit, top.Swap, top.ReadRate, top.WriteRate));
        }
    }

    [Fact]
    public void Find_looks_in_the_exact_command_line()
    {
        var row = Make.Row(1, args: ["a b"]);
        row = row with { Info = row.Info with { CommandLine = "\"a b\"" } };

        Assert.True(ProcessList.Matches(row, "\"a"));
    }
}
