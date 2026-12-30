using System.Collections.Concurrent;
using Processes.Core;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Smgr.Tests;

// The Explorer of the desktop, which is restarted: the shell is a stand-in, as the rest of Windows is.
public partial class ProcessesTabTests
{
    private sealed class FakeShell(AdminRig rig) : IDesktopShell
    {
        public volatile int Owner = 812;
        public ShellRestart Result = new(ShellOutcome.Restarted, "");
        public TimeSpan Takes;
        public volatile TaskCompletionSource? Hold;
        public volatile bool Done;
        /// <summary>Each restart, with the number of requests to end that came before it.</summary>
        public readonly ConcurrentQueue<(int Pid, int EndsBefore)> Requests = new();

        public int? Pid() => Owner;

        public async Task<ShellRestart> RestartAsync(ProcessKey key, CancellationToken ct)
        {
            Requests.Enqueue((key.Pid, rig.Ender.Requests.Count));
            if (Hold is { } hold) await hold.Task;
            await Task.Delay(Takes, CancellationToken.None);
            if (Result.Outcome == ShellOutcome.Restarted)
            {
                Owner = 8120;
                rig.Source.Processes = [.. rig.Source.Processes.Where(info => info.Key != key), Win(8120, 700, "explorer")];
            }

            Done = true;
            return Result;
        }
    }

    // Explorer of the desktop with a program and its helper, another Explorer, and what started the first one.
    private static AdminRig Desktop()
    {
        var rig = new AdminRig();
        rig.Shell = new(rig);
        rig.Source.Processes =
        [
            Win(4, 0, "System", "NT AUTHORITY\\SYSTEM"),
            Win(700, 4, "updater"),
            Win(701, 700, "agent"),
            Win(812, 700, "explorer"),
            Win(900, 812, "notepad"),
            Win(901, 900, "helper"),
            Win(950, 4, "explorer"),
            Win(3000, 4, "redis"),
        ];
        rig.Ender.Windowed = [700, 701, 812, 900, 901, 950, 3000];
        return rig;
    }

    private static IEnumerable<bool> Listed(SmgrWindow workspace, int pid) =>
        UiScenario.Until(() => List(workspace).Rows.Any(row => row.Key.Pid == pid && !row.Ended), "the read");

    private static IEnumerable<bool> RestartQuestion(IApplication app, SmgrWindow workspace)
    {
        foreach (var tick in Question(app, workspace, "Restart Explorer (PID 812)?", "The desktop and the taskbar go away for a moment",
            "folder windows close.", "Restart", "Cancel")) yield return tick;
        Assert.False(Shows(app, "End all"));
        Assert.False(Shows(app, "started"));
        Assert.False(Shows(app, "Smgr"));
        Assert.False(Shows(app, "no chance"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DelOnTheExplorerOfTheDesktopRestartsIt(bool force)
    {
        var rig = Desktop();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "812");
            var key = force ? Key.Delete.WithShift : Key.Delete;
            Press(app, key);
            foreach (var tick in RestartQuestion(app, workspace)) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
            Assert.Empty(rig.Shell!.Requests);

            Press(app, key);
            foreach (var tick in RestartQuestion(app, workspace)) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Explorer was restarted.")) yield return tick;
            Assert.Equal(812, Assert.Single(rig.Shell.Requests).Pid);
            Assert.Empty(rig.Ender.Requests);
            foreach (var tick in Listed(workspace, 8120)) yield return tick;
        }
    }

    [Fact]
    public void ExplorerChosenWithOthersIsRestartedAfterThem()
    {
        var rig = Desktop();
        rig.Ender.Outcomes = new() { [3000] = EndOutcome.Denied };
        rig.Answer = (_, keys) => ElevatedFormat.Write([.. keys.Select(key => new EndResult(key, EndOutcome.Signalled, ""))]);
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Mark(app, "812");
            Mark(app, "redis");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End redis (PID 3000)?", "Explorer is restarted, not ended.", "End", "Cancel"))
                yield return tick;
            Assert.False(Shows(app, "it started"));
            Press(app, Key.Enter);

            // The restart waits for the elevation too.
            foreach (var tick in Sees(app, "End 1 process as administrator?")) yield return tick;
            Assert.Empty(rig.Shell!.Requests);
            Press(app, (Key)'o');
            foreach (var tick in Sees(app, "Ended 1 process · Explorer was restarted.")) yield return tick;
            Assert.Equal([3000], Assert.Single(rig.Ender.Requests).Pids);
            Assert.Equal((812, 1), Assert.Single(rig.Shell.Requests));
        }
    }

    [Fact]
    public void WhatExplorerStartedAndIsChosenIsCountedWithTheOthers()
    {
        var rig = Desktop();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Mark(app, "812");
            Mark(app, "notepad");
            Mark(app, "redis");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End 2 processes and the process they started?", "Explorer is restarted, not ended.",
                "End all 3", "Only the 2 chosen")) yield return tick;
            Assert.False(Shows(app, "explorer (PID 812)"));
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Explorer was restarted.")) yield return tick;
            Assert.Equal([900, 901, 3000], Assert.Single(rig.Ender.Requests).Pids.Order());
            Assert.Single(rig.Shell!.Requests);
        }
    }

    [Fact]
    public void TheExplorerOfTheDesktopIsNotEndedAsSomethingStarted()
    {
        var rig = Desktop();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "updater");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End updater (PID 700) and the process it started?", "End all 2"))
                yield return tick;
            Assert.False(Shows(app, "Explorer"));
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 2 processes")) yield return tick;
            Assert.Equal([700, 701], Assert.Single(rig.Ender.Requests).Pids);
            Assert.Empty(rig.Shell!.Requests);
        }
    }

    [Fact]
    public void AnotherExplorerIsEndedAsAnyProgram()
    {
        var rig = Desktop();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "950");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End explorer (PID 950)?", "End", "Cancel")) yield return tick;
            Assert.False(Shows(app, "Restart"));
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 1 process")) yield return tick;
            Assert.Equal([950], Assert.Single(rig.Ender.Requests).Pids);
            Assert.Empty(rig.Shell!.Requests);
        }
    }

    [Theory]
    [InlineData(false, "Not permitted.")]
    [InlineData(true, "Ended 1 process · Not permitted.")]
    public void ARefusedRestartIsAnErrorWithoutAQuestion(bool other, string status)
    {
        var rig = Desktop();
        rig.Shell!.Result = new(ShellOutcome.Denied, "Not permitted.");
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            if (other) Mark(app, "redis");
            Mark(app, "812");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, other ? "End redis (PID 3000)?" : "Restart Explorer (PID 812)?")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, status)) yield return tick;
            Assert.False(Asks(workspace));
            Assert.Empty(rig.Requests);
            Assert.Single(rig.Shell.Requests);
        }
    }

    [Fact]
    public void ExplorerIsRestartedAlsoWhenTheOthersCannotBeEnded()
    {
        var rig = Desktop();
        rig.Ender.Error = "no pipe";
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Mark(app, "812");
            Mark(app, "redis");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End redis (PID 3000)?")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Cannot end the processes · no pipe · Explorer was restarted.")) yield return tick;
            Assert.Single(rig.Shell!.Requests);
        }
    }

    [Fact]
    public void TheRequestLastsUntilTheRestartIsOver()
    {
        var rig = Desktop();
        var hold = rig.Shell!.Hold = new();
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "812");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "Restart Explorer")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in UiScenario.Until(() => !rig.Shell.Requests.IsEmpty, "the restart")) yield return tick;
            Press(app, Key.Delete);
            foreach (var tick in Sees(app, "Wait for the current process request to finish.")) yield return tick;
            Assert.False(Asks(workspace));
            hold.SetResult();
            foreach (var tick in Sees(app, "Explorer was restarted.")) yield return tick;
            Assert.Single(rig.Shell.Requests);
        }
    }

    [Fact]
    public void QuittingDuringTheRestartWaitsForIt()
    {
        var rig = Desktop();
        rig.Shell!.Takes = TimeSpan.FromMilliseconds(500);
        Administering(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace)
        {
            Find(app, "812");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "Restart Explorer")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in UiScenario.Until(() => !rig.Shell.Requests.IsEmpty, "the restart")) yield return tick;
            Assert.False(rig.Shell.Done);
            workspace.Quit();
            Assert.True(rig.Shell.Done);
            Assert.True(workspace.StopRequested);
        }
    }

    [Fact]
    public void OnLinuxThereIsNoShellToRestart()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        using var workspace = new SmgrWindow(app, null) { Elevated = false };
        Assert.Null(workspace.DesktopShell);
    }
}
