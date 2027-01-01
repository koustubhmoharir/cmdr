using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Xunit.Abstractions;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessesWslTests(ITestOutputHelper output)
{
    private static readonly ProcessKey Machine = new("", 101, 101);
    private const string Ended = "is not ended like a process. Shut it down from the F10 menu.";

    private static ProcessSnapshot Windows(double at, double busy = 0) => Snapshot(at,
        Process(4, "System", parent: 0, memory: Mega, user: null),
        Process(100, "vmwp.exe", parent: 0, memory: 30 * Mega),
        Process(101, "vmmemWSL", parent: 100, cpu: busy, memory: 900 * Mega, user: null) with { Resident = 5000 * Mega, Commit = 8000 * Mega },
        Process(200, "code.exe", parent: 0, memory: 400 * Mega) with { Resident = 500 * Mega });

    private static ProcessInfo In(string distro, int pid, string name, int parent = 1, double cpu = 0, long memory = 10, string? program = null,
        string[]? arguments = null, int[]? ports = null, long? disk = 0) =>
        Process(pid, name, parent, cpu, memory * Mega, arguments, disk, ports, program, user: "root") with
        {
            Key = new ProcessKey(distro, pid, pid),
            Resident = memory * Mega,
        };

    private static WslDistro Fedora(double at = 1, double busy = 0, bool server = true) => new("fedora", WslState.Current, Snapshot(at,
    [
        In("fedora", 1, "init", parent: 0, memory: 4, program: "/init"),
        .. server
            ? new[] { In("fedora", 100, "node", cpu: busy, memory: 600, program: "/usr/bin/node", arguments: ["node", "server.js"], ports: [3000]),
                In("fedora", 101, "worker", parent: 100, memory: 100, program: "/usr/bin/worker") }
            : [],
    ]));

    private static WslDistro Docker(double at = 1) => new("docker", WslState.Current, Snapshot(at,
        In("docker", 1, "init", parent: 0, memory: 5, program: "/init"), In("docker", 100, "dockerd", memory: 200, program: "/dockerd")));

    private static WslDistro Not(string name, WslState state) =>
        new(name, state, Error: state == WslState.Failed ? "wsl.exe said: no such thing" : null);

    private static void Run(Action<IApplication, ProcessesView, FakeClock> test, int width = 100, int height = 20) =>
        Screen.Run(width, height, test, windows: true);

    private static void Press(IApplication app, params Key[] keys)
    {
        foreach (var key in keys) app.Keyboard.RaiseKeyDownEvent(key);
    }

    private static string Shown(ProcessesView view) =>
        string.Join(",", view.Lines.Select(line => new string('.', line.Depth) + line.Process.Title));

    private static void GoTo(IApplication app, ProcessesView view, string title, string system = "")
    {
        Press(app, Key.Home);
        for (int i = 0; i < view.Lines.Count; i++)
        {
            if (view.Selected!.Title == title && view.Selected.Key.System == system) return;
            Press(app, Key.CursorDown);
        }

        Assert.Fail($"No line {title} {system} in {Shown(view)}");
    }

    // The row of the screen that shows the line.
    private static string Row(IApplication app, ProcessesView view, string title, string system = "")
    {
        int index = view.Lines.ToList().FindIndex(line => line.Process.Title == title && line.Process.Key.System == system);
        Assert.True(index >= 0, $"No line {title} {system}");
        return Screen.Row(app, (view.FindVisible ? 3 : 2) + index);
    }

    private static string Whole(IApplication app) => string.Join('\n', Enumerable.Range(0, app.Screen.Height).Select(row => Screen.Row(app, row)));

    // Expands WSL from its line, where the cursor starts.
    private static void Open(IApplication app, ProcessesView view)
    {
        GoTo(app, view, "WSL");
        Press(app, Key.CursorRight);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(60)]
    public void TheScreenShowsWslWithItsDistrosAndCache(int width) => Run((app, view, clock) =>
    {
        view.Update(Windows(1), [Fedora(1), Docker(1)]);
        clock.Advance(10);
        view.Update(Windows(2, busy: 1), [Fedora(2, busy: 0.5), Docker(2)]);
        Open(app, view);

        string screen = Whole(app);
        output.WriteLine($"--- {width} columns ---\n{screen}");
        Assert.Equal("WSL,.fedora,..node server.js,..init,.docker,..dockerd,..init,.Linux cache and system,code.exe,vmwp.exe,System",
            Shown(view));
        Assert.Contains("▾ WSL", Row(app, view, "WSL"));
        Assert.Contains("▾ fedora", Row(app, view, "fedora", "fedora"));
        Assert.Contains("▸ node", Row(app, view, "node server.js", "fedora"));
        Assert.DoesNotContain("[fedora]", screen);
        // The cache has no PID and no command, and the values that are of no process are unknown.
        Assert.Contains("Linux cache and sys", Row(app, view, "Linux cache and system"));
        Assert.Contains("4.0 GB", Row(app, view, "Linux cache and system"));
        Assert.Contains("9 processes · 8 apps", screen);
    }, width);

    [Fact]
    public void WslStartsCollapsedAndAProcessOfADistroIsNamedInFlatAndFind() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);
        Assert.Contains("▸ WSL (6)", Row(app, view, "WSL"));
        Assert.Contains(":3000", Row(app, view, "WSL"));
        Assert.DoesNotContain("fedora", Whole(app));

        view.SetView(ProcessView.Flat);
        Assert.Contains("node server.js [fedora] :3000", Row(app, view, "node server.js", "fedora"));
        Assert.DoesNotContain("[", Row(app, view, "code.exe"));
        Assert.DoesNotContain("[", Row(app, view, "WSL"));

        view.SetView(ProcessView.Tree);
        Screen.Type(view, app, "fedora");
        Assert.Contains("node server.js [fedora] :3000", Row(app, view, "node server.js", "fedora"));
        Assert.Contains("3 matches · 0.0% · 704 MB", Whole(app));
    });

    [Fact]
    public void TheSumsOfTheMatchesCountADistrosProcessOnlyOnceWithWsl() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);
        // Every name has an s or is in a distro of one: WSL, System and the servers.
        Screen.Type(view, app, "s");

        var lines = view.Lines;
        Assert.Contains(lines, line => line.Kind == LineKind.Wsl);
        Assert.Contains(lines, line => line.Process.Key.System == "fedora");
        long expected = lines.Where(line => line.Process.Key.System.Length == 0).Sum(line => line.Memory);
        Assert.Contains($"{lines.Count} matches · 0.0% · {(expected / (1024.0 * Mega)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} GB",
            Whole(app));
    });

    [Fact]
    public void ANarrowNameGivesWayToTheDistroBehindIt() => Run((app, view, _) =>
    {
        var long_ = new WslDistro("fedora", WslState.Current, Snapshot(1,
            In("fedora", 100, "a-program-with-a-very-long-name-indeed", parent: 0, ports: [3000])));
        view.Update(Windows(1), [long_, Not("docker", WslState.Failed)]);
        view.SetView(ProcessView.Flat);
        Assert.Contains("… [fedora] :3000", Row(app, view, "a-program-with-a-very-long-name-indeed", "fedora"));

        view.SetView(ProcessView.Apps);
        Open(app, view);
        // What a distro's line says is cut, and not its name.
        Assert.Contains("docker · cannot", Row(app, view, "docker", "docker"));
        Assert.DoesNotContain("such thing", Row(app, view, "docker", "docker"));
    }, width: 60);

    [Theory]
    [InlineData(WslState.Reading, "fedora · reading…")]
    [InlineData(WslState.Idle, "fedora · idle, not read")]
    [InlineData(WslState.Failed, "fedora · cannot be read · wsl.exe said")]
    public void ADistroThatIsNotReadSaysWhyAndHasNoValues(WslState state, string expected) => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Not("fedora", state)]);
        Open(app, view);

        string row = Row(app, view, "fedora", "fedora");
        Assert.Contains(expected, row);
        Assert.DoesNotContain("0.0", row);
        Assert.DoesNotContain("▾", row);
        Assert.Contains("—", row);
        Assert.Equal("WSL,.fedora,code.exe,vmwp.exe,System", Shown(view));
    }, width: 140);

    [Fact]
    public void WithoutAWslListTheProcessOfTheMachineIsShownAsItIs() => Run((app, view, _) =>
    {
        view.Update(Windows(1));
        Assert.Contains("vmwp.exe", Shown(view));
        Assert.DoesNotContain("WSL", Shown(view).Replace("vmmemWSL", ""));
        Assert.Null(view.VirtualMachine);
    });

    [Fact]
    public void AltZeroExpandsAllAndCollapsesAll() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);
        string collapsed = Shown(view);
        const string all = "WSL,.fedora,..node server.js,...node server.js,...worker,..init,.docker,..dockerd,..init,"
            + ".Linux cache and system,code.exe,vmwp.exe,System";

        Press(app, Key.D0.WithAlt);
        Assert.Equal(all.Split(',').Order(), Shown(view).Split(',').Order());
        GoTo(app, view, "worker", "fedora");
        Press(app, Key.D0.WithAlt);
        Assert.Equal(collapsed, Shown(view));
        Assert.Equal("WSL", view.Selected!.Title);
        // The distros were collapsed with the rest.
        Press(app, Key.CursorRight);
        Assert.Equal("WSL,.fedora,.docker,.Linux cache and system,code.exe,vmwp.exe,System", Shown(view));

        view.SetView(ProcessView.Tree);
        Press(app, Key.D0.WithAlt);
        Assert.Equal("WSL,.fedora,..init,...node server.js,....worker,.docker,..init,...dockerd,.Linux cache and system,code.exe,vmwp.exe,System",
            Shown(view));
        Press(app, Key.D0.WithAlt);
        Assert.Equal("WSL,code.exe,vmwp.exe,System", Shown(view));
    });

    [Fact]
    public void LeftAndRightGoThroughWslAndDistros() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);
        Open(app, view);
        Press(app, Key.CursorRight, Key.CursorRight);
        Assert.Equal("node server.js", view.Selected!.Title);
        Press(app, Key.CursorLeft);
        Assert.Equal("fedora", view.Selected!.Title);
        Press(app, Key.CursorLeft, Key.CursorLeft);
        Assert.Equal("WSL", view.Selected!.Title);
        Press(app, Key.CursorLeft);
        Assert.Equal("WSL,code.exe,vmwp.exe,System", Shown(view));
    });

    [Fact]
    public void ClearingAFindExpandsWhatHidesTheProcess() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);
        Screen.Type(view, app, "worker");
        Press(app, Key.Enter, Key.Esc);

        Assert.Equal("worker", view.Selected!.Title);
        Assert.Contains("...worker", Shown(view));
    });

    [Theory]
    [InlineData(WslState.Reading)]
    [InlineData(WslState.Failed)]
    public void CursorMarkAndExpansionWaitForADistroThatIsNotRead(WslState state) => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);
        Open(app, view);
        GoTo(app, view, "node server.js", "fedora");
        Press(app, Key.CursorRight);
        GoTo(app, view, "worker", "fedora");
        Press(app, Key.Space, Key.CursorUp);
        var worker = view.Selected!.Key;
        Assert.Equal("worker", view.Selected.Title);

        view.UpdateDistros([Not("fedora", state)]);
        Assert.Equal("fedora", view.Selected!.Title);
        Assert.Equal([worker], view.Marked);
        view.Update(Windows(2), [Not("fedora", state)]);

        view.UpdateDistros([Fedora(3)]);
        Assert.Equal(worker, view.Selected!.Key);
        Assert.Equal([worker], view.Marked);
        Assert.Contains("...worker", Shown(view));

        // Read again without them, they are gone.
        view.UpdateDistros([Not("fedora", state)]);
        view.UpdateDistros([Fedora(4, server: false)]);
        Assert.Empty(view.Marked);
        Assert.Equal("WSL,.fedora,..init,.Linux cache and system,code.exe,vmwp.exe,System", Shown(view));
    });

    [Fact]
    public void ADistroThatIsGoneTakesItsMarksWithIt() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);
        Open(app, view);
        GoTo(app, view, "dockerd", "docker");
        Press(app, Key.Space);
        view.UpdateDistros([Fedora(), Not("docker", WslState.Reading)]);
        Assert.Single(view.Marked);

        view.UpdateDistros([Fedora()]);

        Assert.Empty(view.Marked);
    });

    [Fact]
    public void ADistroThatWasNotReadStartsItsFiguresAnew() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(1)]);
        view.UpdateDistros([Fedora(2, busy: 2)]);
        Open(app, view);
        double Share() => view.Lines.Single(line => line.Kind == LineKind.Distro).CpuShare;
        Assert.Equal(50, Share());

        view.UpdateDistros([Not("fedora", WslState.Failed)]);
        view.UpdateDistros([Fedora(40, busy: 30)]);

        Assert.Equal(0, Share());
    });

    [Fact]
    public void SpaceAndDelEndNothingOnWslADistroAndTheCache() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);
        var requests = new List<string>();
        view.EndRequested += (chosen, _) => requests.Add(string.Join(",", chosen.Select(row => row.Title)));
        Open(app, view);
        foreach (var (title, system, name) in new[] { ("WSL", "", "WSL"), ("fedora", "fedora", "fedora"), ("Linux cache and system", "", "WSL") })
        {
            foreach (var key in new[] { Key.Space, Key.Delete, Key.Delete.WithShift })
            {
                GoTo(app, view, title, system);
                Press(app, key);
                Assert.Contains($"{name} {Ended}", Screen.Row(app, 18));
                Assert.Equal(title, view.Selected!.Title);
            }
        }

        Assert.Empty(requests);
        Assert.Empty(view.Marked);

        // Marked processes elsewhere are what Del acts on.
        GoTo(app, view, "code.exe");
        Press(app, Key.Space);
        GoTo(app, view, "WSL");
        Press(app, Key.Delete);
        Assert.Equal(["code.exe"], requests);
    });

    [Fact]
    public void DelDoesNotEndAnotherProcessWhileTheMarkedOnesAreNotRead() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);
        var requests = 0;
        view.EndRequested += (_, _) => requests++;
        Open(app, view);
        GoTo(app, view, "init", "fedora");
        Press(app, Key.Space);
        view.UpdateDistros([Not("fedora", WslState.Failed)]);
        GoTo(app, view, "code.exe");

        Press(app, Key.Delete);

        Assert.Equal(0, requests);
        Assert.Contains("The marked processes are in a distro that is not read", Screen.Row(app, 18));
    });

    private static List<string> Menu(ProcessesView view) => view.ItemCommands().Select(command => command.Name).ToList();

    [Fact]
    public void TheItemMenuIsThatOfTheKindOfTheLine() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Not("docker", WslState.Idle)]);
        var shutDown = new List<string?>();
        view.ShutDownRequested += shutDown.Add;
        Open(app, view);

        GoTo(app, view, "WSL");
        var menu = Menu(view);
        Assert.Equal("Details", menu[0]);
        Assert.Contains("Collapse", menu);
        Assert.Contains("Copy PID", menu);
        Assert.DoesNotContain("End…", menu);
        Assert.DoesNotContain("Force to end…", menu);
        Assert.DoesNotContain("Mark", menu);
        view.ItemCommands().Single(command => command.Name == "Shut down WSL…").Execute!();

        GoTo(app, view, "fedora", "fedora");
        Assert.Equal(["Details", "Collapse", "Shut down fedora…"], Menu(view));
        view.ItemCommands().Single(command => command.Name == "Shut down fedora…").Execute!();

        GoTo(app, view, "docker", "docker");
        Assert.Equal(["Details", "Shut down docker…"], Menu(view));

        GoTo(app, view, "node server.js", "fedora");
        Assert.Contains("End…", Menu(view));
        Assert.DoesNotContain(Menu(view), name => name.StartsWith("Shut down", StringComparison.Ordinal));

        view.UpdateDistros([Fedora(), Docker()]);
        GoTo(app, view, "Linux cache and system");
        Assert.Equal(["Details", "Shut down WSL…"], Menu(view));
        Assert.Equal([null, "fedora"], shutDown);
        // The palette has the same commands.
        Assert.Equal(Menu(view), view.Commands().Where(command => command.Section == "Item").Select(command => command.Name));
    });

    [Fact]
    public void F10AndTheRightClickOpenTheMenuOfADistro() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);
        Open(app, view);
        GoTo(app, view, "fedora", "fedora");
        int menus = 0;
        Screen.OnMenu(app, _ => { menus++; Assert.Contains("Shut down fedora…", Whole(app)); app.Keyboard.RaiseKeyDownEvent(Key.Esc); });
        Press(app, Key.F10);
        Screen.OnMenu(app, _ => { menus++; Assert.Contains("Shut down fedora…", Whole(app)); app.Keyboard.RaiseKeyDownEvent(Key.Esc); });
        Screen.Click(view, 5, 3, MouseFlags.RightButtonClicked);
        Assert.Equal(2, menus);
    });

    [Fact]
    public void EnterShowsTheFiguresOfWhatIsNoProcess() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Not("docker", WslState.Failed)]);
        var shown = new List<(string Title, string Text)>();
        var details = new List<string>();
        view.TextRequested += (title, text) => shown.Add((title, text.Text));
        view.DetailsRequested += row => details.Add(row.Title);
        Open(app, view);

        GoTo(app, view, "fedora", "fedora");
        Press(app, Key.Enter);
        Assert.Equal("fedora", shown[^1].Title);
        Assert.Matches(@"Processes +3\n", shown[^1].Text);
        Assert.Contains("Memory total", shown[^1].Text);

        GoTo(app, view, "docker", "docker");
        Press(app, Key.Enter);
        Assert.Equal("State  cannot be read\n\nwsl.exe said: no such thing\n\nF5 tries again.", shown[^1].Text);

        view.UpdateDistros([Fedora()]);
        GoTo(app, view, "Linux cache and system");
        Press(app, Key.Enter);
        Assert.Equal("""
            Working set of WSL                        4.9 GB
            Private memory of the distros' processes  704 MB
            Linux cache and system                    4.2 GB
            """.ReplaceLineEndings("\n"), shown[^1].Text);

        GoTo(app, view, "WSL");
        Press(app, Key.Enter);
        Assert.Equal(["WSL"], details);
        Assert.Equal(3, shown.Count);
    });

    [Fact]
    public void TheDetailsOfWslAreThoseOfTheMachineWithALineForEachDistro() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Not("docker", WslState.Idle)]);

        string text = view.DetailsText(Machine, new ProcessDetails(null, null) { FilesUnsupported = true })!.Text;

        // Windows' own figures, the private working set among them.
        Assert.Matches(@"Private +900 MB\n", text);
        Assert.Matches(@"Working set +4\.9 GB\n", text);
        Assert.EndsWith("Distro          fedora · 3 processes\nDistro          docker · idle, not read", text);
        Assert.DoesNotContain("Distro", view.DetailsText(new ProcessKey("", 200, 200), new ProcessDetails(null, null))!.Text);
    });

    [Fact]
    public void AProcessOfADistroHasLinuxDetailsAndItsOwnHistory() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora()]);

        string text = view.DetailsText(new ProcessKey("fedora", 101, 101), new ProcessDetails("/srv", ["/dev/null"]))!.Text;

        Assert.Contains("Resident", text);
        Assert.DoesNotContain("Working set", text);
        Assert.Contains("node server.js", text);
        Assert.Contains("CPU history", text);
    });

    [Theory]
    [InlineData("/usr/bin/tool", "/usr/bin", @"\\wsl.localhost\fedora\usr\bin")]
    [InlineData("/tool", "/", @"\\wsl.localhost\fedora\")]
    public void TheFolderOfADistrosProgramIsCopiedAsInLinuxAndOpenedThroughTheShare(string program, string folder, string share) =>
        Run((app, view, _) =>
        {
            view.Update(Windows(1), [new("fedora", WslState.Current, Snapshot(1, In("fedora", 7, "tool", parent: 0, program: program)))]);
            view.SetView(ProcessView.Flat);
            var opened = new List<string>();
            view.FolderRequested += opened.Add;
            GoTo(app, view, "tool", "fedora");

            view.ItemCommands().Single(command => command.Name == "Open program folder").Execute!();
            view.ItemCommands().Single(command => command.Name == "Copy program folder").Execute!();

            Assert.Equal([share], opened);
            Assert.Contains($"Copied {folder} ", Screen.Row(app, 18));
            view.ItemCommands().Single(command => command.Name == "Copy program path").Execute!();
            Assert.Contains($"Copied {program}", Screen.Row(app, 18));
        });

    [Fact]
    public void TheSystemDetailsAndTheTopLineStayThoseOfWindows() => Run((app, view, _) =>
    {
        view.Update(Windows(1), [Fedora(), Docker()]);

        Assert.Matches(@"Processes +4\n", view.SystemDetails()!.Text);
    });
}
