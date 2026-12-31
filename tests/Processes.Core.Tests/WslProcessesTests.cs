namespace Processes.Core.Tests;

// The distros are stand-ins that answer what a test says, or a /bin/sh of this system.
public sealed class WslProcessesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsl-processes-").FullName;
    private readonly FakeWslHost _host = new();
    private readonly FakeClock _clock = new();
    private readonly Dictionary<string, StandInDistro> _distros = [];
    private readonly WslProcesses _wsl;
    private int _changes;

    public WslProcessesTests()
    {
        _wsl = new WslProcesses(new Wsl(_host)) { Clock = _clock, Timeout = TimeSpan.FromSeconds(15), GreetingTimeout = TimeSpan.FromSeconds(15) };
        _wsl.Changed += () => Interlocked.Increment(ref _changes);
        _host.Distro = (name, _) => _distros[name].Start();
    }

    public void Dispose()
    {
        _wsl.Dispose();
        _wsl.Settle().Wait(TimeSpan.FromSeconds(30));
        foreach (var distro in _distros.Values)
            Wait.Gone(distro.Pids);
        Directory.Delete(_folder, recursive: true);
    }

    private int Changes => Volatile.Read(ref _changes);

    // A running distro. With no names it runs a shell, so that it is in use.
    private StandInDistro Add(string name, params string[] processes)
    {
        var distro = _distros[name] = new StandInDistro(_folder, name);
        distro.Runs(processes.Length > 0 ? processes : ["init", "bash"]);
        _host.Running = [.. _host.Running, name];
        return distro;
    }

    private WslDistro Of(string name) => Assert.Single(_wsl.Latest, distro => distro.Name == name);

    // For a wait, which can be before the distro is listed.
    private WslState? State(string name) => _wsl.Latest.FirstOrDefault(distro => distro.Name == name)?.State;

    // Polls at a time and waits for all that it started.
    private void Poll(double at, bool everything = false)
    {
        _clock.Seconds = at;
        _wsl.Poll(everything, vmPresent: true);
        Assert.True(_wsl.Settle().Wait(TimeSpan.FromSeconds(30)), "The work does not end.");
    }

    [Fact]
    public void WithoutAVirtualMachineNothingIsCalled()
    {
        Add("fedora");
        _wsl.Poll(false, vmPresent: false);
        _wsl.Poll(true, vmPresent: false);
        Assert.True(_wsl.Settle().IsCompleted);

        Assert.Empty(_host.Calls);
        Assert.Empty(_host.Shells);
        Assert.Empty(_wsl.Latest);
        Assert.Equal(0, Changes);
    }

    [Fact]
    public void TheTimeNowIsThatOfWhenTheReadsOfTheDistrosStarted()
    {
        if (!OperatingSystem.IsLinux()) return;
        Add("fedora");
        Poll(0);
        var before = Of("fedora").Snapshot!;

        _clock.Seconds = 5;
        var now = _wsl.Now;
        Poll(8);

        Assert.True(before.At < now);
        Assert.Equal(3, (Of("fedora").Snapshot!.At - now).TotalSeconds, 3);
    }

    [Fact]
    public void TheFirstPollListsAndReadsEachDistro()
    {
        if (!OperatingSystem.IsLinux()) return;
        Add("fedora");
        Add("debian", "init", "bash", "node");

        Poll(0);

        Assert.Equal(["fedora", "debian"], _wsl.Latest.Select(distro => distro.Name));
        Assert.All(_wsl.Latest, distro => Assert.Equal(WslState.Current, distro.State));
        Assert.Equal(["fedora", "fedora"], Of("fedora").Snapshot!.Processes.Select(p => p.Key.System));
        Assert.Equal(["init", "bash", "node"], Of("debian").Snapshot!.Processes.Select(p => p.Name));
        // The list, and each read.
        Assert.Equal(3, Changes);
    }

    [Fact]
    public void DistrosAreListedEvery10SecondsAndReadAtEveryPollByOneReader()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        var first = Of("fedora").Snapshot;

        Poll(2);
        Poll(9);
        Assert.Equal((1, 3, 1), (_host.Lists, distro.Asked("fast"), distro.Asked("slow")));
        Assert.NotSame(first, Of("fedora").Snapshot);

        Poll(10);
        Assert.Equal((2, 4, 2), (_host.Lists, distro.Asked("fast"), distro.Asked("slow")));

        Poll(11, everything: true);
        Assert.Equal((3, 5, 3), (_host.Lists, distro.Asked("fast"), distro.Asked("slow")));
        Assert.Single(distro.Pids);
    }

    [Fact]
    public void ASlowDistroHoldsUpNoOtherAndHasOneReadAtATime()
    {
        if (!OperatingSystem.IsLinux()) return;
        var quick = Add("quick");
        var slow = Add("slow");
        slow.Put("hold-fast");

        _wsl.Poll(false, vmPresent: true);
        Wait.Until(() => State("quick") == WslState.Current && slow.Asked("fast") == 1, "the quick one is not read");
        for (int i = 2; i <= 4; i++)
        {
            // A new read starts only once the one before is over, which its snapshot tells.
            var before = Of("quick").Snapshot;
            _wsl.Poll(false, vmPresent: true);
            Wait.Until(() => Of("quick").Snapshot != before, "the quick one is not read again");
        }

        Assert.Equal(4, quick.Asked("fast"));
        Assert.Equal((WslState.Reading, null), (Of("slow").State, Of("slow").Snapshot));
        Assert.Equal(1, slow.Asked("fast"));
        slow.Remove("hold-fast");
        Wait.Until(() => State("slow") == WslState.Current, "the slow one is not read");
        Assert.Single(slow.Pids);
    }

    [Fact]
    public void AFailedDistroIsTriedAgainAfter30SecondsOrWithEverything()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        distro.Put("fail", "cannot mount");
        Poll(0);
        var failed = Of("fedora");
        Assert.Equal((WslState.Failed, null), (failed.State, failed.Snapshot));
        Assert.Contains("cannot mount", failed.Error);
        Wait.Gone(distro.Pids);

        Poll(2);
        Poll(20);
        Poll(29);
        Assert.Single(distro.Pids);
        Poll(30);
        Assert.Equal(2, distro.Pids.Length);

        // F5 lists anew first, so that a distro that has stopped is not started.
        int lists = _host.Lists;
        Poll(31, everything: true);
        Assert.Equal((lists + 1, 3), (_host.Lists, distro.Pids.Length));

        distro.Remove("fail");
        Poll(32, everything: true);
        Assert.Equal((WslState.Current, null), (Of("fedora").State, Of("fedora").Error));
    }

    [Fact]
    public void ADistroWithOnlyItsOwnProcessesIsIdleAndReadAgainAfter60Seconds()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora", "init", "cron");

        Poll(0);
        Assert.Equal((WslState.Idle, null, null), (Of("fedora").State, Of("fedora").Snapshot, Of("fedora").Error));
        Wait.Gone(distro.Pids);

        foreach (double at in (double[])[2, 12, 40, 59])
            Poll(at);
        Assert.Single(distro.Pids);

        // A read that finds it idle again changes nothing.
        int changes = Changes;
        Poll(60);
        Poll(62);
        Assert.Equal((2, WslState.Idle, changes), (distro.Pids.Length, Of("fedora").State, Changes));
        Wait.Gone(distro.Pids);

        distro.Runs("init", "bash");
        Poll(63, everything: true);
        Assert.Equal((3, WslState.Current), (distro.Pids.Length, Of("fedora").State));
    }

    [Fact]
    public void ADistroThatWasStoppedIsNotStartedAgain()
    {
        if (!OperatingSystem.IsLinux()) return;
        var idle = Add("idle", "init");
        var failed = Add("failed");
        failed.Put("fail");
        Poll(0);
        Poll(25);

        _host.Running = [];
        // The list at 25 still has them, but the one of F5 does not.
        Poll(26, everything: true);
        Poll(120);

        Assert.Empty(_wsl.Latest);
        Assert.Single(idle.Pids);
        Assert.Single(failed.Pids);
    }

    [Fact]
    public void ADistroThatGoesTakesItsReaderWithIt()
    {
        if (!OperatingSystem.IsLinux()) return;
        var stays = Add("stays");
        var goes = Add("goes");
        goes.Put("stall-fast");
        _wsl.Poll(false, vmPresent: true);
        Wait.Until(() => goes.Asked("fast") == 1 && State("stays") == WslState.Current, "not read");

        _host.Running = ["stays"];
        Poll(10);

        Assert.Equal(["stays"], _wsl.Latest.Select(distro => distro.Name));
        Wait.Gone(goes.Pids);
        Assert.Single(stays.Pids);
    }

    [Fact]
    public void WithoutTheVirtualMachineAllIsDropped()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        int changes = Changes;

        _wsl.Poll(false, vmPresent: false);

        Assert.Empty(_wsl.Latest);
        Assert.Equal(changes + 1, Changes);
        Wait.Gone(distro.Pids);
        Assert.Equal(1, _host.Lists);
    }

    [Fact]
    public void ListsThatFailKeepTheDistros()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        _host.Broken = true;

        Poll(10);

        Assert.Equal(WslState.Current, Of("fedora").State);
        Assert.Equal(2, distro.Asked("fast"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PauseAndDisposeDuringAReadEndAllReadersAndRaiseNothingLater(bool dispose)
    {
        if (!OperatingSystem.IsLinux()) return;
        var read = Add("read");
        var busy = Add("busy");
        var idle = Add("idle", "init");
        busy.Put("stall-fast");
        _wsl.Poll(false, vmPresent: true);
        Wait.Until(() => State("read") == WslState.Current && State("idle") == WslState.Idle && busy.Asked("fast") == 1, "not read");

        if (dispose) _wsl.Dispose();
        else _wsl.Pause();
        int changes = Changes;

        await _wsl.Settle().WaitAsync(TimeSpan.FromSeconds(10));
        foreach (var distro in (StandInDistro[])[read, busy, idle])
            Wait.Gone(distro.Pids);
        Assert.Equal(changes, Changes);

        if (dispose)
        {
            Assert.Empty(_wsl.Latest);
            _wsl.Poll(true, vmPresent: true);
            Assert.Equal(1, _host.Lists);
            Assert.Throws<ObjectDisposedException>(() => _wsl.ReadDetails(new("read", 1, 1), default));
            return;
        }

        Assert.All(_wsl.Latest, distro => Assert.Equal((WslState.Reading, null, null), (distro.State, distro.Snapshot, distro.Error)));
        Assert.Equal(["read", "busy", "idle"], _wsl.Latest.Select(distro => distro.Name));
        Assert.Throws<ProcessReaderException>(() => _wsl.ReadDetails(new("read", 1, 1), default));

        // The next poll starts again, after a new list.
        busy.Remove("stall-fast");
        Poll(1);
        Assert.Equal((2, 2), (_host.Lists, read.Pids.Length));
        Assert.Equal(WslState.Current, Of("busy").State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PauseAndDisposeDuringAListStartNoReader(bool dispose)
    {
        Add("fedora");
        var gate = _host.Gate = new();
        _wsl.Poll(false, vmPresent: true);
        Wait.Until(() => _host.Lists == 1, "no list");

        if (dispose) _wsl.Dispose();
        else _wsl.Pause();
        gate.SetResult();

        await _wsl.Settle().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_host.Shells);
        Assert.Empty(_wsl.Latest);
        Assert.Equal(0, Changes);
    }

    [Fact]
    public async Task PauseWaitsForAHandlerThatRuns()
    {
        Add("fedora");
        _host.Distro = (_, _) => FakeWslHost.Command(Path.Combine(_folder, "nothing"), []);
        using var entered = new ManualResetEventSlim();
        using var leave = new ManualResetEventSlim();
        _wsl.Changed += () =>
        {
            entered.Set();
            leave.Wait(TimeSpan.FromSeconds(20));
        };
        _wsl.Poll(false, vmPresent: true);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(20)));

        var pause = Task.Run(_wsl.Pause);
        Assert.NotSame(pause, await Task.WhenAny(pause, Task.Delay(200)));
        leave.Set();
        await pause.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void DetailsAreReadThroughTheDistrosReader()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);

        Assert.Equal("/srv", _wsl.ReadDetails(new("fedora", 1, 1), default)!.Folder);
        Assert.Null(_wsl.ReadDetails(new("fedora", 1, 2), default));
        Assert.Null(_wsl.ReadDetails(new("gone", 1, 1), default));
        Assert.Null(_wsl.ReadDetails(new("", 1, 1), default));
        Poll(2);
        Assert.Single(distro.Pids);
    }

    [Fact]
    public void ForAnIdleDistroDetailsStartAReaderThatEndsAfterwards()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora", "init");
        Poll(0);
        Wait.Gone(distro.Pids);

        Assert.Equal("/srv", _wsl.ReadDetails(new("fedora", 1, 1), default)!.Folder);

        Assert.Equal(2, distro.Pids.Length);
        Wait.Gone(distro.Pids);
        Assert.Equal(WslState.Idle, Of("fedora").State);
    }

    [Fact]
    public async Task CancellingDetailsKeepsTheReaderThatPollingUses()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        distro.Put("hold-details");
        using var cancel = new CancellationTokenSource();
        var details = Task.Run(() => _wsl.ReadDetails(new("fedora", 1, 1), cancel.Token));
        Wait.Until(() => distro.Asked("details") == 1, "no request");

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => details);
        distro.Remove("hold-details");
        Poll(2);

        Assert.Equal((WslState.Current, 2), (Of("fedora").State, distro.Asked("fast")));
        Assert.Single(distro.Pids);
    }

    [Fact]
    public async Task AReadThatFindsADistroIdleLeavesDetailsTheirReader()
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        distro.Put("hold-details");
        var details = Task.Run(() => _wsl.ReadDetails(new("fedora", 1, 1), default));
        Wait.Until(() => distro.Asked("details") == 1, "no request");
        distro.Runs("init");
        // The read waits for the reader, which answers the details first.
        _clock.Seconds = 2;
        _wsl.Poll(false, vmPresent: true);

        distro.Remove("hold-details");

        Assert.Equal("/srv", (await details)!.Folder);
        Wait.Until(() => State("fedora") == WslState.Idle, "not idle");
        Wait.Gone(distro.Pids);
        Assert.Single(distro.Pids);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DroppingADistroEndsDetailsThatAreUnderWay(bool dispose)
    {
        if (!OperatingSystem.IsLinux()) return;
        var distro = Add("fedora");
        Poll(0);
        distro.Put("stall-details");
        var details = Task.Run(() => _wsl.ReadDetails(new("fedora", 1, 1), default));
        Wait.Until(() => distro.Asked("details") == 1, "no request");

        if (dispose) _wsl.Dispose();
        else _wsl.Pause();

        await Assert.ThrowsAnyAsync<IOException>(() => details);
        Wait.Gone(distro.Pids);
    }

    [Fact]
    public void ARealShellAsADistroIsReadWithItsNameAndEndsWithPause()
    {
        if (!OperatingSystem.IsLinux()) return;
        string pids = Path.Combine(_folder, "real");
        _host.Running = ["local"];
        _host.Distro = (_, _) => FakeWslHost.Command("/bin/sh", ["-c", "echo $$ >> \"$0\"; exec /bin/sh -s", pids]);

        Poll(0, everything: true);

        var processes = Of("local").Snapshot!.Processes;
        Assert.Contains(processes, p => p.Key.Pid == Environment.ProcessId && p.Key.System == "local");
        int shell = int.Parse(File.ReadAllText(pids));
        Assert.DoesNotContain(processes, p => p.Key.Pid == shell);
        _wsl.Pause();
        Wait.Gone(shell);
    }
}
