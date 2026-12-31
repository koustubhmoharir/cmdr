using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Processes.Core;
using Processes.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// The WSL distros of the tab. Nothing runs wsl.exe or ends a process: the reader, the enders and wsl.exe are stand-ins, and the
// shell that stands in for a distro only prints answers.
public partial class ProcessesTabTests
{
    private sealed class FakeWsl : IWslProcesses
    {
        private readonly object _lock = new();
        private IReadOnlyList<WslDistro> _latest = [];
        private long _now = 100;
        private int _latestReads, _nowReads, _pauses;

        public readonly ConcurrentQueue<(bool Everything, bool VmPresent)> Polls = new();
        public readonly ConcurrentQueue<ProcessKey> Details = new();
        public volatile bool Disposed, Broken;

        public IReadOnlyList<WslDistro> Latest
        {
            get
            {
                Interlocked.Increment(ref _latestReads);
                lock (_lock) return _latest;
            }
        }

        public int LatestReads => Volatile.Read(ref _latestReads);
        public int NowReads => Volatile.Read(ref _nowReads);
        public int Pauses => Volatile.Read(ref _pauses);

        public event Action? Changed;
        public Action? Handler => Changed;

        /// <summary>The seconds of the clock of the distros' reads.</summary>
        public void SetNow(long seconds) => Interlocked.Exchange(ref _now, seconds);

        public TimeSpan Now
        {
            get
            {
                Interlocked.Increment(ref _nowReads);
                return TimeSpan.FromSeconds(Interlocked.Read(ref _now));
            }
        }

        public void Set(params WslDistro[] distros)
        {
            lock (_lock) _latest = distros;
        }

        public void Publish(params WslDistro[] distros)
        {
            Set(distros);
            Changed?.Invoke();
        }

        public void Poll(bool everything, bool vmPresent) => Polls.Enqueue((everything, vmPresent));
        public void Pause() => Interlocked.Increment(ref _pauses);
        public void Dispose() => Disposed = true;

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct)
        {
            Details.Enqueue(key);
            return Broken ? throw new IOException("the distro is stuck") : new ProcessDetails(null, null);
        }
    }

    private sealed class FakeHost(string script) : IWslHost
    {
        public readonly ConcurrentQueue<string> Calls = new();
        public readonly ConcurrentQueue<(string Distro, string[] Arguments)> Shells = new();
        public volatile TaskCompletionSource? Gate;
        public volatile string? Fails;

        /// <summary>A command was started that quitting would kill.</summary>
        public volatile bool Cancellable;

        public async Task<WslOutput> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct)
        {
            if (ct.CanBeCanceled) Cancellable = true;
            Calls.Enqueue(string.Join(' ', arguments));
            if (Gate is { } gate) await gate.Task.WaitAsync(ct);
            return Fails is { } why ? new WslOutput(1, Encoding.UTF8.GetBytes(why), []) : new WslOutput(0, [], []);
        }

        public ProcessStartInfo Start(IReadOnlyList<string> arguments)
        {
            string[] rest = [.. arguments.Skip(9)];
            Shells.Enqueue((arguments[1], rest));
            var start = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (string argument in (string[])[script, .. rest]) start.ArgumentList.Add(argument);
            return start;
        }
    }

    // Only the first has a window.
    private sealed class WslWindowEnder : IWindowProcessEnder
    {
        public readonly ConcurrentQueue<int[]> Asked = new(), Requests = new();
        public readonly HashSet<int> Refused = [];

        public IReadOnlySet<ProcessKey> WithWindow(IReadOnlyCollection<ProcessKey> keys)
        {
            Asked.Enqueue([.. keys.Select(key => key.Pid).Order()]);
            return keys.Where(key => key.Pid == 200).ToHashSet();
        }

        public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
        {
            Assert.All(keys, key => Assert.Equal("", key.System));
            Requests.Enqueue([.. keys.Select(key => key.Pid).Order()]);
            return Task.FromResult<IReadOnlyList<EndResult>>([.. keys.Select(key => new EndResult(key,
                Refused.Contains(key.Pid) ? EndOutcome.Denied : !force && key.Pid != 200 ? EndOutcome.NoWindow : EndOutcome.Signalled, ""))]);
        }
    }

    private sealed class WslRig
    {
        public readonly ListSource Source = new();
        public readonly FakeWsl Wsl = new();
        public readonly WslWindowEnder Ender = new();
        public readonly Clock Clock = new();
        public readonly ConcurrentQueue<int[]> Administrator = new();
        public FakeHost Host = null!;
        public SudoMode Sudo = SudoMode.Ask;
    }

    private static ProcessInfo Guest(string distro, int pid, int parent, string name) => new()
    {
        Key = new ProcessKey(distro, pid, pid), ParentPid = parent, Name = name, Arguments = [name], User = "root",
        Cpu = TimeSpan.Zero, Memory = 1024 * 1024, Resident = 2 * 1024 * 1024,
    };

    private static ProcessSnapshot GuestRead(double at, params ProcessInfo[] processes) =>
        new(TimeSpan.FromSeconds(at), processes, 4, 1L << 30, 2L << 30);

    private static WslDistro Fedora(double at = 1) => new("fedora", WslState.Current, GuestRead(at,
        Guest("fedora", 1, 0, "init"), Guest("fedora", 100, 1, "server"), Guest("fedora", 101, 100, "worker")));

    private static WslDistro Docker() => new("docker", WslState.Current, GuestRead(1,
        Guest("docker", 1, 0, "init"), Guest("docker", 100, 1, "dockerd")));

    private static ProcessInfo[] WslFamily() =>
    [
        Info(100, 0, ["vmwp"], "me"),
        Info(101, 100, ["vmmemWSL"], "me") with { Resident = 500L << 20 },
        Info(200, 0, ["code"], "me"),
        Info(300, 0, ["agent"], "me"),
    ];

    private static void WslTest(Func<IApplication, SmgrWindow, WslRig, IEnumerable<bool>> steps, Action<WslRig>? arrange = null)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("processes-wsl-");
        try
        {
            string script = Path.Combine(folder.FullName, "end.sh");
            // Answers for the processes, after the script on its input. PID 101 is refused when there is a file that says so.
            File.WriteAllText(script, $$"""
                cat >/dev/null
                shift
                for process; do
                  pid=${process%%:*}
                  if [ "$pid" = 101 ] && [ -f '{{folder.FullName}}/refuse' ]; then echo "$pid denied"; else echo "$pid ended"; fi
                done

                """.ReplaceLineEndings("\n"));
            var rig = new WslRig();
            rig.Host = new FakeHost(script);
            rig.Source.Processes = WslFamily();
            rig.Wsl.Set(Fedora(), Docker());
            arrange?.Invoke(rig);
            using var app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(108, 30);
            using (var workspace = new SmgrWindow(app, null)
            {
                Elevated = false,
                ProcessesOnWindows = true,
                ProcessSource = rig.Source,
                ProcessEnder = rig.Ender,
                ProcessClock = rig.Clock,
                ProcessUser = "me",
                ServiceManager = new QuietServices(),
                Sudo = rig.Sudo,
                Wsl = new Wsl(rig.Host),
                WslProcesses = rig.Wsl,
                ProcessAdministrator = (_, keys, _) =>
                {
                    rig.Administrator.Enqueue([.. keys.Select(key => key.Pid)]);
                    return Task.FromException<byte[]>(new IOException("refused again"));
                },
            })
            {
                UiScenario.Run(app, workspace, () => Ready(app, workspace, rig, steps));
            }

            Assert.True(rig.Wsl.Disposed);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static IEnumerable<bool> Ready(IApplication app, SmgrWindow workspace, WslRig rig,
        Func<IApplication, SmgrWindow, WslRig, IEnumerable<bool>> steps)
    {
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => List(workspace).Rows.Count > 0, "the first read")) yield return tick;
        foreach (var tick in steps(app, workspace, rig)) yield return tick;
    }

    // Puts the cursor on a line, from the top down.
    private static void GoTo(IApplication app, SmgrWindow workspace, string title, string system = "")
    {
        var list = List(workspace);
        Press(app, Key.Home);
        // More than there are lines.
        for (int i = 0; i < 40; i++)
        {
            if (list.Selected is { } row && row.Title == title && row.Key.System == system) return;
            Press(app, Key.CursorDown);
        }

        Assert.Fail($"No line {title} {system}\n{Text(app)}");
    }

    private static string Text(IApplication app) =>
        string.Join('\n', Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));

    // WSL is expanded, so that the distros and their apps are there, and then the servers with their workers.
    private static void OpenWsl(IApplication app, SmgrWindow workspace)
    {
        GoTo(app, workspace, "WSL");
        Press(app, Key.CursorRight);
        GoTo(app, workspace, "server", "fedora");
        Press(app, Key.CursorRight);
    }

    [Fact]
    public void EachGoodReadPollsTheDistrosWithWhetherThereIsAMachine() => WslTest(PollSteps);

    private static IEnumerable<bool> PollSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        Assert.Equal((false, true), rig.Wsl.Polls.First());
        Assert.True(Shows(app, "WSL (6)"));
        Press(app, Key.F5);
        foreach (var tick in UiScenario.Until(() => rig.Wsl.Polls.Contains((true, true)), "F5")) yield return tick;

        // A distro that fails is no stale list.
        rig.Wsl.Publish(new WslDistro("fedora", WslState.Failed, Error: "no answer"), Docker());
        foreach (var tick in UiScenario.Until(() => Shows(app, "WSL (3)"), "the update")) yield return tick;
        Assert.False(Shows(app, "stale"));

        rig.Source.Processes = [.. WslFamily().Where(process => process.Name != "vmmemWSL")];
        foreach (var tick in UiScenario.Until(() => rig.Wsl.Polls.Any(poll => !poll.VmPresent), "no machine")) yield return tick;
        yield return true;
        Assert.False(Shows(app, "WSL"));
    }

    [Fact]
    public void HidingPausesAndAnUpdateOfAHiddenOrClosedTabDoesNothing() => WslTest(HideSteps);

    private static IEnumerable<bool> HideSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        var session = Assert.IsType<ProcessesSession>(workspace.Active);
        var list = List(workspace);
        Assert.Equal(0, rig.Wsl.Pauses);
        workspace.OpenServices();
        yield return true;
        Assert.Equal(1, rig.Wsl.Pauses);
        int rows = list.Rows.Count, reads = rig.Wsl.LatestReads;
        rig.Wsl.Publish();
        for (int i = 0; i < 10; i++) yield return true;
        Assert.Equal((rows, reads), (list.Rows.Count, rig.Wsl.LatestReads));

        // An event that is under way when the tab is closed arrives after it.
        var handler = rig.Wsl.Handler!;
        session.Dispose();
        Assert.True(rig.Wsl.Disposed);
        Assert.Null(rig.Wsl.Handler);
        handler();
        for (int i = 0; i < 10; i++) yield return true;
        Assert.Equal(reads, rig.Wsl.LatestReads);
    }

    private sealed class GatedSource : IProcessSource
    {
        public readonly ManualResetEventSlim Gate = new(true);
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);

        public ProcessSnapshot Read(bool everything, CancellationToken ct)
        {
            Interlocked.Increment(ref _reads);
            Gate.Wait(TimeSpan.FromSeconds(10), ct);
            return new(TimeSpan.FromSeconds(Reads), WslFamily(), 4, 1L << 30, 4L << 30);
        }

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => null;
    }

    [Fact]
    public void ManyChangesAreOneUpdate()
    {
        if (!OperatingSystem.IsLinux()) return;
        var source = new GatedSource();
        var wsl = new FakeWsl();
        wsl.Set(Fedora());
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        using var workspace = new SmgrWindow(app, null) { Elevated = false, ProcessSource = source, WslProcesses = wsl, ProcessesOnWindows = true };
        try { UiScenario.Run(app, workspace, Steps); }
        finally { source.Gate.Set(); }

        IEnumerable<bool> Steps()
        {
            workspace.OpenProcesses();
            foreach (var tick in UiScenario.Until(() => List(workspace).Rows.Count > 0, "the first read")) yield return tick;
            // No read ends from now on, so only the changes look at the distros.
            source.Gate.Reset();
            foreach (var tick in UiScenario.Until(() => source.Reads >= 2, "the held read")) yield return tick;
            int reads = wsl.LatestReads;
            var raising = new Thread(() =>
            {
                for (int i = 0; i < 100; i++) wsl.Publish(Fedora(2), Docker());
            });
            raising.Start();
            raising.Join();
            foreach (var tick in UiScenario.Until(() => List(workspace).Rows.Any(row => row.Key.System == "docker"), "the update"))
                yield return tick;
            for (int i = 0; i < 10; i++) yield return true;
            Assert.Equal(reads + 1, wsl.LatestReads);
        }
    }

    [Fact]
    public void OneQuestionEndsProcessesOfWindowsAndOfADistro() => WslTest(MixedSteps);

    private static IEnumerable<bool> MixedSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        OpenWsl(app, workspace);
        foreach (string name in (string[])["code", "agent"])
        {
            GoTo(app, workspace, name);
            Press(app, Key.Space);
        }

        GoTo(app, workspace, "server", "fedora");
        Press(app, Key.Space, Key.Delete);
        foreach (var tick in Question(app, workspace, "End 3 processes and the process they started?", "server (PID 100 in fedora)",
            "code (PID 200)", "Owner: root in fedora", "1 of them has no window and is not asked.", "End all 4")) yield return tick;
        // Only those of Windows are asked for windows.
        Assert.Equal([200, 300], Assert.Single(rig.Ender.Asked));
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "3 ended, 1 without a window")) yield return tick;
        Assert.Equal([200, 300], Assert.Single(rig.Ender.Requests));
        var shell = Assert.Single(rig.Host.Shells);
        Assert.Equal("fedora", shell.Distro);
        Assert.Equal(["TERM", "100:100", "101:101"], shell.Arguments);
    }

    [Fact]
    public void AQuestionForADistrosProcessNamesTheDistroAndAsksNothingAboutWindows() => WslTest(OneSteps);

    private static IEnumerable<bool> OneSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        OpenWsl(app, workspace);
        GoTo(app, workspace, "worker", "fedora");
        Press(app, Key.Delete);
        foreach (var tick in Question(app, workspace, "End worker (PID 101 in fedora)?", "Owner: root in fedora", "End")) yield return tick;
        Assert.False(Shows(app, "window"));
        Assert.Empty(rig.Ender.Asked);
        foreach (var tick in Dismiss(app, workspace)) yield return tick;

        GoTo(app, workspace, "init", "fedora");
        Press(app, Key.Delete);
        foreach (var tick in Sees(app, "The first process of a distro cannot be ended here.")) yield return tick;

        // What started the virtual machine does not take it along.
        GoTo(app, workspace, "vmwp");
        Press(app, Key.Delete);
        foreach (var tick in Question(app, workspace, "End vmwp (PID 100)?", "It has no window that could be asked to close")) yield return tick;
        Assert.False(Shows(app, "started"));
        foreach (var tick in Dismiss(app, workspace)) yield return tick;
        Assert.Empty(rig.Host.Shells);
    }

    [Fact]
    public void OnlyRefusedProcessesOfWindowsLeadToTheAdministrator() => WslTest(DeniedSteps, rig =>
    {
        rig.Sudo = SudoMode.Auto;
        rig.Ender.Refused.Add(200);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(ScriptOf(rig))!, "refuse"), "");
    });

    private static string ScriptOf(WslRig rig)
    {
        var start = rig.Host.Start(["-d", "fedora", "-u", "root", "--cd", "/", "--exec", "/bin/sh", "-s"]);
        rig.Host.Shells.Clear();
        return start.ArgumentList[0];
    }

    private static IEnumerable<bool> DeniedSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        OpenWsl(app, workspace);
        GoTo(app, workspace, "code");
        Press(app, Key.Space);
        GoTo(app, workspace, "worker", "fedora");
        Press(app, Key.Space, Key.Delete);
        foreach (var tick in Question(app, workspace, "End 2 processes?")) yield return tick;
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "0 ended, 2 refused · refused again")) yield return tick;
        Assert.Equal([200], Assert.Single(rig.Administrator));
    }

    [Fact]
    public void ADistrosProcessIsRemindedOfOnlyByAReadThatStartedAfterTheWait() => WslTest(ReminderSteps);

    private static IEnumerable<bool> ReminderSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        OpenWsl(app, workspace);
        GoTo(app, workspace, "code");
        Press(app, Key.Space);
        GoTo(app, workspace, "worker", "fedora");
        Press(app, Key.Space, Key.Delete);
        foreach (var tick in Question(app, workspace, "End 2 processes?")) yield return tick;
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "Ended 2 processes")) yield return tick;
        Assert.Equal(0, rig.Wsl.NowReads);
        rig.Clock.Advance(3);
        foreach (var tick in UiScenario.Until(() => rig.Wsl.NowReads == 1, "the end of the wait")) yield return tick;
        // The process of Windows is judged by the next read of Windows.
        foreach (var tick in Sees(app, "code is still running.")) yield return tick;

        rig.Wsl.Publish(Fedora(99), Docker());
        for (int i = 0; i < 10; i++) yield return true;
        Assert.True(Shows(app, "code is still running."));
        Assert.False(Shows(app, "2 processes are still running."));

        rig.Wsl.Publish(Fedora(101), Docker());
        foreach (var tick in Sees(app, "2 processes are still running.")) yield return tick;
        Assert.Equal(1, rig.Wsl.NowReads);
    }

    [Theory]
    [InlineData(WslState.Idle)]
    [InlineData(WslState.Current)]
    public void ADistroThatIsIdleOrEndedItIsNotRemindedOf(WslState state) => WslTest((app, workspace, rig) => SilentSteps(app, workspace, rig, state));

    private static IEnumerable<bool> SilentSteps(IApplication app, SmgrWindow workspace, WslRig rig, WslState state)
    {
        OpenWsl(app, workspace);
        GoTo(app, workspace, "worker", "fedora");
        Press(app, Key.Delete);
        foreach (var tick in Question(app, workspace, "End worker (PID 101 in fedora)?")) yield return tick;
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "Ended 1 process")) yield return tick;
        rig.Clock.Advance(3);
        foreach (var tick in UiScenario.Until(() => rig.Wsl.NowReads == 1, "the end of the wait")) yield return tick;

        rig.Wsl.Publish(state == WslState.Idle ? new WslDistro("fedora", state)
            : new("fedora", state, GuestRead(101, Guest("fedora", 1, 0, "init"))), Docker());
        for (int i = 0; i < 10; i++) yield return true;
        rig.Wsl.Publish(Fedora(102), Docker());
        for (int i = 0; i < 10; i++) yield return true;
        Assert.False(Shows(app, "still running"));
    }

    [Fact]
    public void TheDetailsOfADistrosProcessComeFromItsReaderWithoutMoreRights() => WslTest(GuestDetailsSteps);

    private static IEnumerable<bool> GuestDetailsSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        var list = List(workspace);
        OpenWsl(app, workspace);
        GoTo(app, workspace, "worker", "fedora");
        Press(app, Key.Enter);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the details")) yield return tick;
        yield return true;
        Assert.Equal(new ProcessKey("fedora", 101, 101), Assert.Single(rig.Wsl.Details));
        // Folder and files are withheld, and there is nothing to read them with.
        Assert.True(Shows(app, "withheld"));
        Assert.False(Shows(app, "Show all"));
        foreach (var tick in Dismiss(app, workspace)) yield return tick;

        rig.Wsl.Broken = true;
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "Cannot read the details · the distro is stuck")) yield return tick;

        // The line of a distro has the figures of its system.
        GoTo(app, workspace, "fedora", "fedora");
        Press(app, Key.Enter);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the figures")) yield return tick;
        yield return true;
        Assert.True(Shows(app, "Memory total"));
        foreach (var tick in Dismiss(app, workspace)) yield return tick;
    }

    private static IEnumerable<bool> ShutDown(IApplication app, SmgrWindow workspace, string line, string system, string what,
        params string[] question)
    {
        GoTo(app, workspace, line, system);
        Choose(app, $"Shut down {what}");
        Press(app, Key.F10);
        foreach (var tick in Question(app, workspace, question)) yield return tick;
    }

    [Fact]
    public void ADistroAndWslAreShutDownAfterAQuestion() => WslTest(ShutDownSteps);

    private static IEnumerable<bool> ShutDownSteps(IApplication app, SmgrWindow workspace, WslRig rig)
    {
        OpenWsl(app, workspace);
        foreach (var tick in ShutDown(app, workspace, "fedora", "fedora", "fedora", "Shut down fedora?",
            "All that runs in it ends, and gets no chance to save.", "Shut down", "Cancel")) yield return tick;
        foreach (var tick in Dismiss(app, workspace)) yield return tick;
        Assert.Empty(rig.Host.Calls);

        rig.Host.Gate = new();
        foreach (var tick in ShutDown(app, workspace, "fedora", "fedora", "fedora", "Shut down fedora?")) yield return tick;
        int pauses = rig.Wsl.Pauses;
        // The button of what was asked for is the default one.
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "Shutting down fedora…")) yield return tick;
        foreach (var tick in UiScenario.Until(() => rig.Host.Calls.Count == 1, "wsl.exe")) yield return tick;
        Assert.Equal("--terminate fedora", rig.Host.Calls.Single());

        // One request at a time.
        GoTo(app, workspace, "WSL");
        Choose(app, "Shut down WSL");
        Press(app, Key.F10);
        foreach (var tick in Sees(app, "Wait for the current process request to finish.")) yield return tick;
        Assert.False(Asks(workspace));

        // No distro is read meanwhile, as that could start it again.
        Assert.Equal(pauses + 1, rig.Wsl.Pauses);
        rig.Wsl.Polls.Clear();
        for (int i = 0; i < 2; i++)
        {
            rig.Source.Processes = [.. WslFamily(), Info(900 + i, 0, [$"later{i}"], "me")];
            Press(app, Key.F5);
            foreach (var tick in Sees(app, $"later{i}")) yield return tick;
        }

        Assert.Empty(rig.Wsl.Polls);
        rig.Host.Gate.SetResult();
        foreach (var tick in Sees(app, "fedora was shut down.")) yield return tick;
        foreach (var tick in UiScenario.Until(() => rig.Wsl.Polls.Contains((true, true)), "a read of everything")) yield return tick;

        rig.Host.Gate = null;
        rig.Host.Fails = "no such thing";
        foreach (var tick in ShutDown(app, workspace, "WSL", "", "WSL", "Shut down WSL?", "All running distros end: fedora, docker.",
            "Nothing in them gets a chance to save.")) yield return tick;
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "Cannot shut down WSL · no such thing")) yield return tick;
        Assert.Equal(["--terminate fedora", "--shutdown"], rig.Host.Calls);
        Assert.False(rig.Host.Cancellable);
    }
}
