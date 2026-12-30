using System.Collections.Concurrent;
using System.Diagnostics;
using Processes.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

// Nothing here ends a process or starts sudo: the source, the ender and the elevated runner are all stand-ins.
public partial class ProcessesTabTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(double seconds) => Interlocked.Add(ref _ticks, TimeSpan.FromSeconds(seconds).Ticks);
    }

    private sealed class ListSource : IProcessSource
    {
        private int _reads;
        public volatile ProcessInfo[] Processes = [];
        public volatile ProcessDetails? Details;
        public int Reads => Volatile.Read(ref _reads);

        public ProcessSnapshot Read(bool everything, CancellationToken ct) =>
            new(TimeSpan.FromSeconds(Interlocked.Increment(ref _reads)), Processes, 4, 1L << 30, 4L << 30);

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => Details;
    }

    private sealed class FakeEnder(ListSource source) : IProcessEnder
    {
        public readonly ConcurrentQueue<(int[] Pids, bool Force)> Requests = new();
        public readonly ManualResetEventSlim Gate = new(true);
        public HashSet<int> Refused = [];
        /// <summary>Whether what is signalled goes from the list.</summary>
        public volatile bool Ends = true;

        public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
        {
            Requests.Enqueue((keys.Select(key => key.Pid).ToArray(), force));
            if (!Gate.Wait(TimeSpan.FromSeconds(10), ct)) throw new TimeoutException();
            var results = keys.Select(key => Refused.Contains(key.Pid)
                ? new EndResult(key, EndOutcome.Denied, "Not permitted.") : new EndResult(key, EndOutcome.Signalled, "")).ToList();
            if (Ends)
            {
                var gone = results.Where(result => result.Outcome == EndOutcome.Signalled).Select(result => result.Key).ToHashSet();
                source.Processes = source.Processes.Where(info => !gone.Contains(info.Key)).ToArray();
            }

            return Task.FromResult<IReadOnlyList<EndResult>>(results);
        }
    }

    private sealed class Rig
    {
        public Rig() => Ender = new(Source);

        public readonly ListSource Source = new();
        public readonly FakeEnder Ender;
        public readonly Clock Clock = new();
        public readonly ConcurrentQueue<string[]> Elevated = new();
        public readonly List<string[]> Prompts = [];
        public (int Code, string Output, string Error) Answer = (0, "", "");
        public int? PromptCode = 0;
        public SudoMode Sudo = SudoMode.Ask;
    }

    private static ProcessInfo Info(int pid, int parent, string[] arguments, string? user = null) => new()
    {
        Key = new ProcessKey("", pid, pid),
        ParentPid = parent,
        Name = arguments[0],
        Arguments = arguments,
        User = user ?? Environment.UserName,
        Cpu = TimeSpan.Zero,
        Memory = 1024 * 1024,
    };

    // A shell with a server, which has a worker with a helper, and two processes on their own.
    private static ProcessInfo[] Family() =>
    [
        Info(1, 0, ["systemd"], "root"),
        Info(812, 1, ["bash"]),
        Info(1822, 812, ["node", "server.js"]),
        Info(1823, 1822, ["worker"]),
        Info(1824, 1823, ["helper"]),
        Info(2000, 1, ["postgres"], "postgres"),
        Info(3000, 1, ["redis"]),
    ];

    private static void Ending(Rig rig, Func<IApplication, Workspace, IEnumerable<bool>> steps)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            ProcessSource = rig.Source,
            ProcessEnder = rig.Ender,
            ProcessClock = rig.Clock,
            Sudo = rig.Sudo,
            ProcessElevated = (start, _) =>
            {
                rig.Elevated.Enqueue([start.FileName, .. start.ArgumentList]);
                return Task.FromResult(rig.Answer);
            },
            Authenticate = (start, _) =>
            {
                rig.Prompts.Add([start.FileName, .. start.ArgumentList]);
                return rig.PromptCode;
            },
        };
        try { UiScenario.Run(app, workspace, () => Opened(app, workspace, steps)); }
        finally { rig.Ender.Gate.Set(); }
    }

    private static IEnumerable<bool> Opened(IApplication app, Workspace workspace, Func<IApplication, Workspace, IEnumerable<bool>> steps)
    {
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => List(workspace).Selected != null, "the first read")) yield return tick;
        foreach (var tick in steps(app, workspace)) yield return tick;
    }

    private static void Press(IApplication app, params Key[] keys)
    {
        foreach (var key in keys) app.Keyboard.RaiseKeyDownEvent(key);
    }

    // Puts the cursor on the first match of a find, in the list.
    private static void Find(IApplication app, string text)
    {
        foreach (char c in text) app.Keyboard.RaiseKeyDownEvent((Key)c);
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
    }

    private static void Mark(IApplication app, string text)
    {
        Find(app, text);
        Press(app, Key.Space, Key.Esc);
    }

    private static bool Asks(Workspace workspace) => DialogScope.Of(List(workspace))?.HasOpenDialog == true;

    private static IEnumerable<bool> Question(IApplication app, Workspace workspace, params string[] texts)
    {
        foreach (var tick in UiScenario.Until(() => Asks(workspace), "the question")) yield return tick;
        yield return true;
        foreach (string text in texts)
            Assert.True(Shows(app, text), $"Missing: {text}\n{string.Join('\n', Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)))}");
    }

    private static IEnumerable<bool> Dismiss(IApplication app, Workspace workspace)
    {
        Press(app, Key.Esc);
        foreach (var tick in UiScenario.Until(() => !Asks(workspace), "the question to close")) yield return tick;
    }

    private static IEnumerable<bool> Sees(IApplication app, string text) => UiScenario.Until(() => Shows(app, text), text);

    [Fact]
    public void TheQuestionNamesTheProcessAndWhatItStarted()
    {
        var rig = new Rig();
        rig.Source.Processes = Family();
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "helper");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End helper (PID 1824)?", "Cancel")) yield return tick;
            Assert.False(Shows(app, "Owner:"));
            Assert.False(Shows(app, "Termex"));
            foreach (var tick in Dismiss(app, workspace)) yield return tick;

            Press(app, Key.Esc);
            Find(app, "worker");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End worker (PID 1823) and the process it started?", "End all 2",
                "Only this one", "Cancel")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;

            Press(app, Key.Esc);
            Find(app, "server");
            Press(app, Key.Delete.WithShift);
            foreach (var tick in Question(app, workspace, "Force to end node server.js (PID 1822) and the 2 processes it started?",
                "They get no chance to save their work.", "Force all 3", "Only this one", "Cancel")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;

            Press(app, Key.Esc);
            Find(app, "postgres");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End postgres (PID 2000)?", "Owner: postgres")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
            Assert.Empty(rig.Ender.Requests);
        }
    }

    [Fact]
    public void SeveralAreListedAndTheFirstProcessOfTheSystemIsLeftOut()
    {
        var rig = new Rig();
        rig.Source.Processes = [.. Family(), .. Enumerable.Range(1, 8).Select(i => Info(4000 + i, 1, [$"job{i}x"]))];
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "systemd");
            Press(app, Key.Delete);
            foreach (var tick in Sees(app, "The first process of the system cannot be ended here.")) yield return tick;
            Assert.False(Asks(workspace));

            Press(app, Key.Space, Key.Esc);
            Mark(app, "server");
            Mark(app, "redis");
            Mark(app, "postgres");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End 3 processes and the 2 they started?", "node server.js (PID 1822)",
                "redis (PID 3000)", "postgres (PID 2000)", "Owner: postgres", "End all 5", "Only the 3 chosen", "Cancel")) yield return tick;
            Assert.False(Shows(app, "and 1 more"));
            Press(app, (Key)'o');
            foreach (var tick in UiScenario.Until(() => !rig.Ender.Requests.IsEmpty, "the request")) yield return tick;
            Assert.Equal([1822, 2000, 3000], rig.Ender.Requests.Single().Pids.Order());
            foreach (var tick in Sees(app, "Ended 3 processes")) yield return tick;
            // The message comes before the read that drops their marks.
            foreach (var tick in UiScenario.Until(() => List(workspace).Rows.Any(row => row.Key.Pid == 3000 && row.Ended), "the read")) yield return tick;

            for (int i = 1; i <= 8; i++) Mark(app, $"job{i}x");
            Mark(app, "worker");
            Mark(app, "helper");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End 10 processes?", "job1x (PID 4001)", "and 2 more", "End", "Cancel"))
                yield return tick;
            Assert.False(Shows(app, "Only the"));
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
        }
    }

    [Fact]
    public void TermexAndWhatItRunsInAreEndedLast()
    {
        var rig = new Rig();
        rig.Source.Processes = [Info(Environment.ProcessId, 812, ["termex"]), .. Family()];
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "bash");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 5")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in UiScenario.Until(() => !rig.Ender.Requests.IsEmpty, "the request")) yield return tick;
            Assert.Equal([1822, 1823, 1824, 812, Environment.ProcessId], Assert.Single(rig.Ender.Requests).Pids);
        }
    }

    [Fact]
    public void TermexWarnsWhenItRunsInsideWhatIsEnded()
    {
        var rig = new Rig();
        rig.Source.Processes = [.. Family(), Info(Environment.ProcessId, 812, ["termex"])];
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "bash");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "Termex runs inside bash (PID 812) and ends with it.")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
            Press(app, Key.Esc);
            Find(app, "termex");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, $"Termex itself (PID {Environment.ProcessId}) is among them and ends."))
                yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
        }
    }

    [Fact]
    public void OnlyTheProcessesOfTheQuestionAreEnded()
    {
        var rig = new Rig();
        rig.Source.Processes = Family();
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 3")) yield return tick;
            // A child that appears during the question.
            rig.Source.Processes = [.. rig.Source.Processes, Info(5000, 1822, ["late"])];
            int reads = rig.Source.Reads;
            foreach (var tick in UiScenario.Until(() => rig.Source.Reads > reads + 1, "another read")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 3 processes")) yield return tick;
            var request = Assert.Single(rig.Ender.Requests);
            Assert.Equal([1822, 1823, 1824], request.Pids);
            Assert.False(request.Force);
            Assert.Empty(rig.Elevated);
        }
    }

    [Theory]
    [InlineData("Ask")]
    [InlineData("Auto")]
    [InlineData("Off")]
    public void OneQuestionAsksForSudoForAllThatWereRefused(string mode)
    {
        var rig = new Rig { Sudo = Enum.Parse<SudoMode>(mode), Answer = (0, "1823 ended\n1824 ended\n", "") };
        rig.Source.Processes = Family();
        rig.Ender.Refused = [1823, 1824];
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 3")) yield return tick;
            Press(app, Key.Enter);
            if (mode == "Ask")
            {
                foreach (var tick in UiScenario.Until(() => !rig.Ender.Requests.IsEmpty)) yield return tick;
                foreach (var tick in Sees(app, "End 2 processes using sudo?")) yield return tick;
                Assert.Empty(rig.Elevated);
                Press(app, (Key)'o');
            }

            foreach (var tick in Sees(app, mode == "Off" ? "1 ended, 2 refused" : "Ended 3 processes")) yield return tick;
            Assert.False(Asks(workspace));
            Assert.Empty(rig.Prompts);
            if (mode == "Off") Assert.Empty(rig.Elevated);
            else
            {
                var command = Assert.Single(rig.Elevated);
                Assert.Equal(["/usr/bin/sudo", "-n", "/bin/sh", "-c"], command[..4]);
                Assert.Equal(["cmdr-end", "TERM", "1823:1823", "1824:1824"], command[5..]);
            }
        }
    }

    [Theory]
    [InlineData(0, "Ended 3 processes")]
    [InlineData(1, "Ended 1 process · Sudo was cancelled, or not all were ended (exit 1).")]
    [InlineData(null, "1 ended, 2 refused · Authentication unavailable.")]
    public void SudoGetsTheTerminalWhenItNeedsAPassword(int? code, string status)
    {
        var rig = new Rig { Sudo = SudoMode.Auto, Answer = (1, "", "sudo: a password is required\n"), PromptCode = code };
        rig.Source.Processes = Family();
        rig.Ender.Refused = [1823, 1824];
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete.WithShift);
            foreach (var tick in Question(app, workspace, "Force all 3")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, status)) yield return tick;
            Assert.Single(rig.Elevated);
            var prompt = Assert.Single(rig.Prompts);
            Assert.Equal(["/usr/bin/sudo", "/bin/sh", "-c"], prompt[..3]);
            Assert.Equal(["cmdr-end", "quiet", "KILL", "1823:1823", "1824:1824"], prompt[4..]);
        }
    }

    [Fact]
    public void WhatStillRunsAfterAWhileIsOfferedToBeForced()
    {
        var rig = new Rig();
        rig.Source.Processes = Family();
        rig.Ender.Ends = false;
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "server");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 3")) yield return tick;
            Press(app, (Key)'o');
            foreach (var tick in Sees(app, "Ended 1 process")) yield return tick;
            // A key clears the message of the end, and the wait goes on.
            Press(app, Key.CursorDown);
            for (int i = 0; i < 20; i++) yield return true;
            Assert.False(Shows(app, "still running"));
            rig.Clock.Advance(3);
            foreach (var tick in Sees(app, "node server.js is still running. ⇧Del forces it to end.")) yield return tick;

            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 3")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 3 processes")) yield return tick;
            rig.Clock.Advance(3);
            foreach (var tick in Sees(app, "3 processes are still running. ⇧Del forces them to end.")) yield return tick;

            // Another question about them is something else done about them.
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End all 3")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in Sees(app, "Ended 3 processes")) yield return tick;
            Press(app, Key.Delete.WithShift);
            foreach (var tick in Question(app, workspace, "Force all 3")) yield return tick;
            foreach (var tick in Dismiss(app, workspace)) yield return tick;
            rig.Clock.Advance(3);
            int reads = rig.Source.Reads;
            for (int i = 0; i < 40; i++) yield return true;
            Assert.False(Shows(app, "still running"));
        }
    }

    [Fact]
    public void ThereIsOneRequestAtATime()
    {
        var rig = new Rig();
        rig.Source.Processes = Family();
        rig.Ender.Gate.Reset();
        Ending(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace)
        {
            Find(app, "redis");
            Press(app, Key.Delete);
            foreach (var tick in Question(app, workspace, "End redis (PID 3000)?")) yield return tick;
            Press(app, Key.Enter);
            foreach (var tick in UiScenario.Until(() => !rig.Ender.Requests.IsEmpty)) yield return tick;
            Press(app, Key.Delete);
            foreach (var tick in Sees(app, "Wait for the current process request to finish.")) yield return tick;
            Assert.False(Asks(workspace));
            rig.Ender.Gate.Set();
            foreach (var tick in Sees(app, "Ended 1 process")) yield return tick;
            Assert.Single(rig.Ender.Requests);
        }
    }
}
