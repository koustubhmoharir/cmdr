using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using Processes.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// Ending and elevation as on Windows, on any system: the source, the ender and the administrator process are stand-ins.
public partial class ProcessesTabTests
{
    private sealed class LearningSource : ILearningSource
    {
        private int _reads;
        public volatile ProcessInfo[] Processes = [];
        public readonly ConcurrentDictionary<ProcessKey, LearnedProcess> Learned = new();
        public volatile ProcessDetails Details = new(null, null) { FilesUnsupported = true };

        public ProcessSnapshot Read(bool everything, CancellationToken ct) => new(TimeSpan.FromSeconds(Interlocked.Increment(ref _reads)),
            [.. Processes.Select(info => Learned.TryGetValue(info.Key, out var more) ? more.Fill(info) : info)], 4, 1L << 30, 4L << 30);

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => Details;

        public void Learn(IReadOnlyList<LearnedProcess> learned)
        {
            foreach (var process in learned) Learned[process.Key] = process;
        }
    }

    private sealed class WindowEnder(LearningSource source) : IWindowProcessEnder
    {
        public readonly ConcurrentQueue<(int[] Pids, bool Force)> Requests = new();
        public HashSet<int> Windowed = [];
        public Dictionary<int, EndOutcome> Outcomes = [];
        public string? Error;

        public IReadOnlySet<ProcessKey> WithWindow(IReadOnlyCollection<ProcessKey> keys) =>
            keys.Where(key => Windowed.Contains(key.Pid)).ToHashSet();

        public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
        {
            Requests.Enqueue((keys.Select(key => key.Pid).ToArray(), force));
            if (Error != null) throw new IOException(Error);
            var results = keys.Select(key => new EndResult(key,
                Outcomes.TryGetValue(key.Pid, out var outcome) ? outcome
                : force || Windowed.Contains(key.Pid) ? EndOutcome.Signalled : EndOutcome.NoWindow, "")).ToList();
            var gone = results.Where(result => result.Outcome == EndOutcome.Signalled).Select(result => result.Key).ToHashSet();
            source.Processes = source.Processes.Where(info => !gone.Contains(info.Key)).ToArray();
            return Task.FromResult<IReadOnlyList<EndResult>>(results);
        }
    }

    private sealed class AdminRig
    {
        public AdminRig() => Ender = new(Source);

        public readonly LearningSource Source = new();
        public readonly WindowEnder Ender;
        public readonly Clock Clock = new();
        public readonly ConcurrentQueue<(string Verb, int[] Pids)> Requests = new();
        public Func<string, IReadOnlyList<ProcessKey>, byte[]> Answer = (_, _) => throw new ElevationCancelledException();
        public SudoMode Sudo = SudoMode.Ask;
        public FakeShell? Shell;
    }

    private static ProcessInfo Win(int pid, int parent, string name, string? user = @"CORP\joe", bool withheld = false) => new()
    {
        Key = new ProcessKey("", pid, pid),
        ParentPid = parent,
        Name = name + ".exe",
        CommandLine = withheld ? null : name,
        Arguments = withheld ? null : [name],
        Program = withheld ? null : @"C:\Apps\" + name + ".exe",
        User = withheld ? null : user,
        Cpu = TimeSpan.Zero,
        Memory = 1024 * 1024,
    };

    // A server with a worker and a helper, and two processes on their own.
    private static ProcessInfo[] WindowsFamily() =>
    [
        Win(4, 0, "System", "NT AUTHORITY\\SYSTEM"),
        Win(1822, 812, "server"),
        Win(1823, 1822, "worker"),
        Win(1824, 1823, "helper", @"corp\JOE"),
        Win(2000, 700, "postgres", @"NT AUTHORITY\SYSTEM"),
        Win(3000, 700, "redis"),
    ];

    private static void Administering(AdminRig rig, Func<IApplication, SmgrWindow, IEnumerable<bool>> steps)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 60);
        using var workspace = new SmgrWindow(app, null)
        {
            ProcessSource = rig.Source,
            ProcessEnder = rig.Ender,
            ProcessClock = rig.Clock,
            ProcessesOnWindows = true,
            ProcessUser = @"CORP\joe",
            DesktopShell = rig.Shell,
            Sudo = rig.Sudo,
            ProcessAdministrator = (verb, keys, _) =>
            {
                rig.Requests.Enqueue((verb, keys.Select(key => key.Pid).ToArray()));
                return Task.Run(() => rig.Answer(verb, keys));
            },
        };
        UiScenario.Run(app, workspace, () => Opened(app, workspace, steps));
    }

    [Fact]
    public void APoliteEndOfWhatHasNoWindowAsksToForce()
    {
        var rig = new AdminRig();
        rig.Source.Processes = WindowsFamily();
        rig.Ender.Windowed = [1823];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End server (PID 1822) and the 2 processes it started?",
                "It has no window that could be asked to close, so it is forced to end.", "They get no chance to save their work.",
                "Force all 3", "Only this one", "Cancel")) yield return tick;
            Assert.False(Shows(app, "Owner:"));
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 3 processes")) yield return tick;
            var request = Assert.Single(rig.Ender.Requests);
            Assert.True(request.Force);
            Assert.Equal([1822, 1823, 1824], request.Pids);

            Press(app, Key.Esc);
            Mark(app, "redis");
            Mark(app, "postgres");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End 2 processes?", "They have no window that could be asked to close, so they are forced",
                @"Owner: NT AUTHORITY\SYSTEM", "Force", "Cancel")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
        }
    }

    [Fact]
    public void ForWhatStartsAllProgramsOnlyItselfIsTheFirstChoice()
    {
        var rig = new AdminRig();
        rig.Source.Processes = [.. WindowsFamily(), Win(812, 1, "explorer")];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "explorer");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End explorer (PID 812) and the 3 processes it started?", "Only this one", "Force all 4"))
                yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 1 process")) yield return tick;
            Assert.Equal([812], Assert.Single(rig.Ender.Requests).Pids);
        }
    }

    [Fact]
    public void APoliteEndSaysWhichAreNotAsked()
    {
        var rig = new AdminRig();
        rig.Source.Processes = WindowsFamily();
        rig.Ender.Windowed = [3000];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Mark(app, "redis");
            Mark(app, "postgres");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End 2 processes?",
                "1 of them has no window and is not asked. Shift+Del forces it to end.", "End", "Cancel")) yield return tick;
            Assert.False(Shows(app, "Force"));
            Assert.False(Shows(app, "no chance"));
            foreach (var tick in Dismiss(app, workspace)) yield return tick;

            Mark(app, "helper");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "2 of them have no window and are not asked. Shift+Del forces them to end."))
                yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "1 ended, 2 without a window")) yield return tick;
            Assert.False(Assert.Single(rig.Ender.Requests).Force);

            // Shift+Del says nothing of windows.
            foreach (var tick in UiScenario.Until(() => !List(workspace).Rows.Any(row => row.Key.Pid == 3000 && !row.Ended), "the read"))
                yield return tick;
            Press(app, Key.Delete.WithShift);
            foreach (var tick in Question(app, workspace, "Force to end 2 processes?")) yield return tick;
            Assert.False(Shows(app, "window"));
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
        }
    }

    [Fact]
    public void WindowsItselfCannotBeEnded()
    {
        var rig = new AdminRig();
        rig.Source.Processes = WindowsFamily();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "System.exe");
            Press(app, Key.Delete);
            foreach (var tick in Sees(app, "Windows itself cannot be ended.")) yield return tick;
            Assert.False(Asks(workspace));
            Assert.Empty(rig.Ender.Requests);
        }
    }

    [Fact]
    public void WhatWasStartedWithoutAWindowIsRemindedOfAndTheCountsSayWhatBecameOfAll()
    {
        var rig = new AdminRig { Sudo = SudoMode.Off };
        rig.Source.Processes = [.. WindowsFamily(), Win(1825, 1822, "extra"), Win(1826, 1822, "locked")];
        rig.Ender.Windowed = [1822];
        rig.Ender.Outcomes = new() { [1825] = EndOutcome.Protected, [1826] = EndOutcome.Denied };
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 5")) yield return tick;
            Assert.False(Shows(app, "not asked"));
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "1 ended, 1 refused, 1 protected by Windows, 2 without a window")) yield return tick;
            Assert.Empty(rig.Requests);
            rig.Clock.Advance(3);
            foreach (var tick in Sees(app, "2 processes are still running. ⇧Del forces them to end.")) yield return tick;
        }
    }

    [Theory]
    [InlineData(false, "Ended 3 processes")]
    [InlineData(true, "1 ended, 2 refused · Administrator request cancelled.")]
    public void OneQuestionAsksForAnAdministratorForAllThatWereRefused(bool cancelled, string status)
    {
        var rig = new AdminRig();
        rig.Source.Processes = WindowsFamily();
        rig.Ender.Outcomes = new() { [1823] = EndOutcome.Denied, [1824] = EndOutcome.Denied };
        if (!cancelled)
            rig.Answer = (_, keys) => ElevatedFormat.Write([.. keys.Select(key => new EndResult(key, EndOutcome.Signalled, ""))]);
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete.WithShift);
            foreach (var tick in Question(app, workspace, "Force all 3")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "End 2 processes as administrator?")) yield return tick;
            Assert.Empty(rig.Requests);
            Press(app, (Key)'o');
            foreach (var tick in Sees(app, status)) yield return tick;
            var request = Assert.Single(rig.Requests);
            Assert.Equal("force", request.Verb);
            Assert.Equal([1823, 1824], request.Pids);
        }
    }

    private static byte[] Learned(IReadOnlyList<ProcessKey> keys) => ElevatedFormat.Write(
        [.. keys.Select(key => new LearnedProcess(key, $"secret.exe --pid {key.Pid}", @"NT AUTHORITY\SYSTEM", @"C:\Secret\secret.exe", @"C:\Secret\here"))]);

    [Theory]
    [InlineData("Ask")]
    [InlineData("Off")]
    public void DetailsShowsAllAsAdministratorAndKeepsItForTheRow(string mode)
    {
        var rig = new AdminRig { Sudo = Enum.Parse<SudoMode>(mode) };
        rig.Source.Processes = [Win(700, 4, "secret", withheld: true)];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Show all as administrator")) yield return tick;
            if (mode == "Off")
            {
                Assert.True(Shows(app, "UAC is off"));
                Press(app, Key.Tab, Key.Enter);
                for (int i = 0; i < 10; i++) yield return true;
                Assert.Empty(rig.Requests);
                yield break;
            }

            // Cancelled at the prompt: it is said, and the button stays.
            Press(app, Key.Tab, Key.Enter);
            foreach (var tick in Sees(app, "Administrator request cancelled.")) yield return tick;
            Assert.False(Shows(app, "Cannot show all"));
            Assert.True(Shows(app, "Show all as administrator"));

            rig.Answer = (_, keys) => Learned(keys);
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, @"C:\Secret\here")) yield return tick;
            Assert.True(Shows(app, "secret.exe --pid 700"));
            Assert.False(Shows(app, "Show all as administrator"));
            Assert.All(rig.Requests, request => Assert.Equal("read", request.Verb));
            Assert.Equal(700, Assert.Single(rig.Source.Learned).Key.Pid);
            Press(app, Key.Esc);
            foreach (var tick in UiScenario.Until(() => !Asks(workspace))) yield return tick;
            foreach (var tick in UiScenario.Until(() => List(workspace).Selected?.Info.CommandLine == "secret.exe --pid 700", "the row"))
                yield return tick;
        }
    }

    [Fact]
    public void WhatIsFilledInIsCountedAndThenNotOfferedAgain()
    {
        var rig = new AdminRig();
        rig.Source.Processes = [Win(700, 4, "secret", withheld: true), Win(701, 4, "closed", withheld: true), Win(702, 4, "open")];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Command(app, "Fill in withheld details");
            foreach (var tick in Sees(app, "Administrator request cancelled.")) yield return tick;

            rig.Answer = (_, keys) => Learned([.. keys.Where(key => key.Pid != 701)]);
            Command(app, "Fill in withheld details");
            foreach (var tick in Sees(app, "Filled in 1 of 2 processes.")) yield return tick;
            Assert.Equal("read-all", rig.Requests.Last().Verb);
            Assert.Equal([700, 701, 702], rig.Requests.Last().Pids.Order());
            foreach (var tick in UiScenario.Until(() => List(workspace).Rows.Single(row => row.Key.Pid == 700).Info.Program != null)) yield return tick;
            Assert.Equal(@"C:\Apps\open.exe", List(workspace).Rows.Single(row => row.Key.Pid == 702).Info.Program);

            rig.Source.Processes = [Win(702, 4, "open")];
            foreach (var tick in UiScenario.Until(() => List(workspace).Rows.All(row => row.Ended || row.Key.Pid == 702), "the read"))
                yield return tick;
            var rows = new List<string>();
            ReadMenu(app, rows);
            Press(app, Key.P.WithCtrl);
            yield return true;
            Assert.Contains(rows, row => row.StartsWith("UAC mode", StringComparison.Ordinal));
            Assert.DoesNotContain(rows, row => row.StartsWith("Fill in", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void WithUacOffNothingIsFilledInUntilItIsSetOtherwise()
    {
        var rig = new AdminRig { Sudo = SudoMode.Off };
        rig.Source.Processes = [Win(700, 4, "secret", withheld: true)];
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Command(app, "Fill in withheld details");
            foreach (var tick in Sees(app, "UAC is off. Change the UAC setting first.")) yield return tick;
            Assert.Empty(rig.Requests);

            Command(app, "UAC mode");
            foreach (var tick in Question(app, workspace, "Ask before requesting administrator access")) yield return tick;
            // Auto is the button after the default.
            Press(app, Key.Tab, Key.Enter);
            foreach (var tick in UiScenario.Until(() => !Asks(workspace))) yield return tick;
            Assert.Equal(SudoMode.Auto, workspace.Sudo);
        }
    }

    // The elevated copy and the pipe it answers on.

    private static string PipeName() => "smgr-" + Guid.NewGuid().ToString("N");

    private static readonly ProcessKey[] TwoKeys = [new("", 10, 133000000000000000), new("", 11, 5)];

    [Theory]
    [InlineData("smgr.exe")]
    [InlineData("dotnet.exe")]
    public void TheCopyIsStartedElevatedAndReadsItsArgumentsBack(string exe)
    {
        string host = Path.GetFullPath(exe), pipe = PipeName();
        string? dll = exe == "dotnet.exe" ? Path.GetFullPath("test folder/smgr.dll") : null;

        var command = ProcessElevation.Command(host, dll, "force", pipe, 77, TwoKeys);

        Assert.Equal((host, "runas", true, ProcessWindowStyle.Hidden), (command.FileName, command.Verb, command.UseShellExecute, command.WindowStyle));
        string[] args = [ProcessElevation.Flag, "force", pipe, "77", "10:133000000000000000", "11:5"];
        Assert.Equal(dll == null ? args : [dll, .. args], command.ArgumentList);
        var request = ProcessElevation.Parse(args)!;
        Assert.Equal(("force", pipe, 77), (request.Verb, request.Pipe, request.Server));
        Assert.Equal(TwoKeys, request.Keys);

        var all = ProcessElevation.Command(host, dll, "read-all", pipe, 77, TwoKeys).ArgumentList;
        Assert.Equal([ProcessElevation.Flag, "read-all", pipe, "77"], all.TakeLast(4));
        Assert.NotNull(ProcessElevation.Parse([.. all.TakeLast(4)]));
    }

    [Fact]
    public void TooManyProcessesForOneRequestAreReported()
    {
        string host = Path.GetFullPath("smgr.exe"), pipe = PipeName();
        ProcessKey[] Keys(int count, long created) => [.. Enumerable.Range(1, count).Select(pid => new ProcessKey("", pid, created))];
        foreach (var keys in new[] { Keys(ElevatedFormat.MaxKeys + 1, 1), Keys(1500, 133000000000000000) })
            Assert.Equal("Too many processes for one request.",
                Assert.Throws<InvalidOperationException>(() => ProcessElevation.Command(host, null, "end", pipe, 1, keys)).Message);
        ProcessElevation.Command(host, null, "end", pipe, 1, Keys(1000, 133000000000000000));
        ProcessElevation.Command(host, null, "read-all", pipe, 1, Keys(5000, 1));
    }

    [Fact]
    public void AnythingUnexpectedInTheArgumentsIsRefused()
    {
        string flag = ProcessElevation.Flag, pipe = PipeName();
        string[][] wrong =
        [
            [flag], [flag, "end", pipe, "1"], [flag, "End", pipe, "1", "2:3"], [flag, "kill", pipe, "1", "2:3"],
            [flag, "read-all", pipe, "1", "2:3"], [flag, "read", pipe, "1"],
            [flag, "end", pipe[..^1], "1", "2:3"], [flag, "end", pipe[..^1] + "g", "1", "2:3"], [flag, "end", pipe + "0", "1", "2:3"],
            [flag, "end", "othr-" + pipe[5..], "1", "2:3"], [flag, "end", @"..\smgr" + pipe[7..], "1", "2:3"],
            [flag, "end", pipe, "0", "2:3"], [flag, "end", pipe, "-1", "2:3"], [flag, "end", pipe, " 1", "2:3"],
            [flag, "end", pipe, "1", "2"], [flag, "end", pipe, "1", "2:3:4"], [flag, "end", pipe, "1", "+2:3"], [flag, "end", pipe, "1", "2:x"],
            [flag, "end", pipe, "1", "99999999999:3"], [flag, "end", pipe, "1", "2:3", ""],
            [flag, "end", pipe, "1", .. Enumerable.Repeat("2:3", ElevatedFormat.MaxKeys + 1)],
        ];
        foreach (var args in wrong)
        {
            Assert.Null(ProcessElevation.Parse(args));
            Assert.NotEqual(0, Program.Run(args));
        }
    }

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(20);

    // The copy as a thread of this process, so both ends of the pipe have its PID.
    private static (int, Task<int>) Copy(string pipe, int expected, Func<byte[]> work) => (Environment.ProcessId, Task.Run(() =>
        ProcessElevation.Serve(new("read", pipe, expected, []), _ => Environment.ProcessId, _ => work())));

    [Fact]
    public async Task TheAnswerComesOverThePipe()
    {
        string pipe = PipeName();
        // More than a pipe holds at once.
        var answer = ElevatedFormat.Write([.. Enumerable.Range(1, 100).Select(i => new LearnedProcess(new("", i, i), new string('x', 30000), null, null, null))]);

        var received = await ProcessElevation.ReceiveAsync(pipe, () => Copy(pipe, Environment.ProcessId, () => answer),
            _ => Environment.ProcessId, Generous, default);

        Assert.Equal(answer, received);
    }

    [Fact]
    public async Task NothingIsDoneForAPipeOfAnotherProcess()
    {
        string pipe = PipeName();
        bool worked = false;
        Task<int>? exit = null;

        var error = await Assert.ThrowsAsync<IOException>(() => ProcessElevation.ReceiveAsync(pipe, () =>
        {
            var copy = Copy(pipe, Environment.ProcessId + 1, () => { worked = true; return []; });
            exit = copy.Item2;
            return copy;
        }, _ => Environment.ProcessId, Generous, default));

        Assert.Contains("administrator process", error.Message);
        Assert.Equal(3, await exit!);
        Assert.False(worked);
    }

    [Fact]
    public async Task AnAnswerFromAnotherProcessIsRefused()
    {
        string pipe = PipeName();
        var error = await Assert.ThrowsAsync<IOException>(() => ProcessElevation.ReceiveAsync(pipe,
            () => Copy(pipe, Environment.ProcessId, () => ElevatedFormat.Write(Array.Empty<EndResult>())),
            _ => Environment.ProcessId + 1, Generous, default));
        Assert.StartsWith("Another process answered", error.Message);
    }

    [Fact]
    public async Task ACopyThatEndsOrStaysSilentIsAnError()
    {
        var ended = await Assert.ThrowsAsync<IOException>(() => ProcessElevation.ReceiveAsync(PipeName(),
            () => (1, Task.FromResult(87)), _ => 1, Generous, default));
        Assert.Equal("The administrator process ended with code 87 before it answered.", ended.Message);

        var silent = await Assert.ThrowsAsync<IOException>(() => ProcessElevation.ReceiveAsync(PipeName(),
            () => (1, new TaskCompletionSource<int>().Task), _ => 1, TimeSpan.FromMilliseconds(200), default));
        Assert.StartsWith("The administrator process did not answer", silent.Message);
    }

    [Fact]
    public async Task GivingUpWhileTheCopyStartsClosesThePipe()
    {
        string pipe = PipeName();
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProcessElevation.ReceiveAsync(pipe, () =>
        {
            cancel.Cancel();
            using var late = new NamedPipeClientStream(".", pipe, PipeDirection.InOut);
            Assert.ThrowsAny<Exception>(() => late.Connect(200));
            return (1, Task.FromResult(0));
        }, _ => 1, Generous, cancel.Token));
    }

    // Two real processes without elevation, on Windows only: the copy of smgr reads a child that this test starts.
    [Fact]
    public async Task ARealCopyReadsAStartedProcessOverThePipe()
    {
        if (!OperatingSystem.IsWindows()) return;
        string system = Environment.SystemDirectory, pipe = PipeName();
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"), ["/c", "pause"])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        try
        {
            ProcessKey[] keys = [new("", child.Id, child.StartTime.ToUniversalTime().ToFileTimeUtc())];
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { Path.Combine(AppContext.BaseDirectory, "smgr.dll"), ProcessElevation.Flag, "read", pipe,
                Environment.ProcessId.ToString(), $"{keys[0].Pid}:{keys[0].Started}" }) start.ArgumentList.Add(argument);

            var answer = await ProcessElevation.ReceiveAsync(pipe, () =>
            {
                var copy = Process.Start(start)!;
                return (copy.Id, copy.WaitForExitAsync().ContinueWith(_ => copy.ExitCode));
            }, WindowsPipes.ClientProcessId, Generous, default);

            var read = Assert.Single(ElevatedFormat.ReadProcesses(answer, keys));
            Assert.Contains("pause", read.CommandLine);
            Assert.EndsWith("cmd.exe", read.Program, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(Environment.UserName, read.User, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            child.Kill();
            child.WaitForExit();
        }
    }
}
