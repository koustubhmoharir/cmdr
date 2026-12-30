using System.Diagnostics;
using Xunit.Abstractions;

namespace Processes.Core.Tests;

public sealed class WindowsProcessEnderTests(ITestOutputHelper output)
{
    private const int AccessDenied = 5, InvalidParameter = 87, InvalidWindow = 1400;

    private sealed class Fake
    {
        public long? Created = 100;
        public bool? Critical = false;
        public bool Ended;
        /// <summary>It ends between the check and the call that ends it.</summary>
        public bool EndsAtTerminate;
        public int OpenError, TerminateError, CloseError;
    }

    private sealed class FakeSystem : IWindowsEndSystem
    {
        public readonly Dictionary<int, Fake> Processes = [];
        public readonly List<(nint Window, int Pid)> Found = [];
        public readonly List<string> Calls = [];
        public int Opened, Closed, Enumerations;

        public IEndableProcess? Open(int pid, out int error)
        {
            Calls.Add($"open {pid}");
            var fake = Processes.GetValueOrDefault(pid);
            error = fake?.OpenError ?? InvalidParameter;
            if (error != 0)
                return null;
            Opened++;
            return new Handle(this, pid, fake!);
        }

        public IReadOnlyList<(nint Window, int Pid)> Windows()
        {
            Enumerations++;
            return Found;
        }

        public int Close(nint window)
        {
            Calls.Add($"close {window}");
            int pid = Found.Single(found => found.Window == window).Pid;
            // The handle is still held.
            Assert.Equal(Closed + 1, Opened);
            return Processes[pid].CloseError;
        }

        private sealed class Handle(FakeSystem system, int pid, Fake fake) : IEndableProcess
        {
            public void Dispose() => system.Closed++;
            public long? CreateTime() => fake.Created;
            public bool Ended() => fake.Ended;
            public bool? Critical() => fake.Critical;

            public int Terminate()
            {
                system.Calls.Add($"terminate {pid}");
                if (fake.EndsAtTerminate) fake.Ended = true;
                return fake.TerminateError;
            }
        }
    }

    private readonly FakeSystem _system = new();

    private static ProcessKey Key(int pid, long started = 100) => new("", pid, started);

    private IReadOnlyList<EndResult> End(bool force, params ProcessKey[] keys)
    {
        var results = new WindowsProcessEnder(_system).EndAsync(keys, force, default).GetAwaiter().GetResult();
        Assert.Equal(_system.Opened, _system.Closed);
        Assert.Equal(keys, results.Select(result => result.Key));
        return results;
    }

    private EndOutcome One(Fake fake, bool force = true)
    {
        _system.Processes[10] = fake;
        return End(force, Key(10)).Single().Outcome;
    }

    [Fact]
    public void Force_terminates_through_one_handle()
    {
        Assert.Equal(EndOutcome.Signalled, One(new()));
        Assert.Equal(["open 10", "terminate 10"], _system.Calls);
        Assert.Equal(1, _system.Opened);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_critical_process_and_one_that_does_not_say_are_left_alone(bool force)
    {
        _system.Found.Add((1, 10));
        _system.Found.Add((2, 11));
        _system.Processes[10] = new() { Critical = true };
        _system.Processes[11] = new() { Critical = null };

        var results = End(force, Key(10), Key(11));

        Assert.All(results, result => Assert.Equal((EndOutcome.Protected, "Windows depends on it."), (result.Outcome, result.Message)));
        Assert.Equal(["open 10", "open 11"], _system.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_idle_process_and_System_are_not_even_opened(bool force)
    {
        Assert.All(End(force, Key(0), Key(4), new("distro", 10, 100)), result => Assert.Equal(EndOutcome.Failed, result.Outcome));
        Assert.Empty(_system.Calls);
    }

    [Fact]
    public void Another_start_time_no_process_and_an_exited_one_are_gone()
    {
        _system.Processes[10] = new() { Created = 101 };
        _system.Processes[11] = new() { Ended = true };
        _system.Found.Add((1, 10));

        Assert.All(End(false, Key(10), Key(11), Key(12)), result => Assert.Equal(EndOutcome.Gone, result.Outcome));
        Assert.DoesNotContain(_system.Calls, call => call.StartsWith("close", StringComparison.Ordinal));
        Assert.All(End(true, Key(10), Key(11)), result => Assert.Equal(EndOutcome.Gone, result.Outcome));
        Assert.DoesNotContain(_system.Calls, call => call.StartsWith("terminate", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(AccessDenied, 0, false, EndOutcome.Denied)]
    [InlineData(31, 0, false, EndOutcome.Failed)]
    [InlineData(0, AccessDenied, false, EndOutcome.Denied)]
    [InlineData(0, 31, false, EndOutcome.Failed)]
    [InlineData(0, AccessDenied, true, EndOutcome.Gone)]
    public void The_errors_of_Windows_have_their_outcomes(int open, int terminate, bool endsMeanwhile, EndOutcome outcome) =>
        Assert.Equal(outcome, One(new() { OpenError = open, TerminateError = terminate, EndsAtTerminate = endsMeanwhile }));

    [Fact]
    public void Without_a_start_time_nothing_is_ended()
    {
        Assert.Equal(EndOutcome.Failed, One(new() { Created = null }));
        Assert.Equal(["open 10"], _system.Calls);
    }

    [Fact]
    public void Politely_only_the_windows_of_the_process_are_closed_and_nothing_is_terminated()
    {
        _system.Found.AddRange([(1, 10), (2, 11), (3, 10)]);
        _system.Processes[10] = new();

        Assert.Equal(EndOutcome.Signalled, End(false, Key(10)).Single().Outcome);
        Assert.Equal(["open 10", "close 1", "close 3"], _system.Calls);
    }

    [Fact]
    public void Without_a_window_nothing_is_sent()
    {
        _system.Found.Add((2, 11));

        Assert.Equal(EndOutcome.NoWindow, One(new(), force: false));
        Assert.Equal(["open 10"], _system.Calls);
    }

    [Theory]
    [InlineData(AccessDenied, EndOutcome.Denied)]
    [InlineData(InvalidWindow, EndOutcome.NoWindow)]
    [InlineData(31, EndOutcome.Failed)]
    public void A_refused_message_has_its_outcome(int error, EndOutcome outcome)
    {
        _system.Found.Add((1, 10));
        Assert.Equal(outcome, One(new() { CloseError = error }, force: false));
    }

    [Fact]
    public void Which_have_a_window_is_one_enumeration()
    {
        _system.Found.AddRange([(1, 10), (2, 12), (3, 10)]);

        var windowed = new WindowsProcessEnder(_system).WithWindow([Key(10), Key(11), Key(12)]);

        Assert.Equal([10, 12], windowed.Select(key => key.Pid).Order());
        Assert.Equal(1, _system.Enumerations);
        Assert.Empty(_system.Calls);
    }

    // The rest is against the real Windows, and returns at once elsewhere. Only processes that the test starts are ever ended.

    private static Process Waiting() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ["/c", "pause"])
    {
        UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
    })!;

    private static void WithChild(Action<Process, ProcessKey> act)
    {
        using var child = Waiting();
        try
        {
            act(child, new ProcessKey("", child.Id, child.StartTime.ToUniversalTime().ToFileTimeUtc()));
        }
        finally
        {
            child.Kill();
            child.WaitForExit();
        }
    }

    private static EndResult Real(ProcessKey key, bool force) =>
        new WindowsProcessEnder().EndAsync([key], force, default).GetAwaiter().GetResult().Single();

    [Fact]
    public void A_started_child_is_ended_by_force()
    {
        if (!OperatingSystem.IsWindows())
            return;
        WithChild((child, key) =>
        {
            Assert.Equal(EndOutcome.Signalled, Real(key, force: true).Outcome);
            Assert.True(child.WaitForExit(5000));
            Assert.Equal(1, child.ExitCode);
            Assert.Equal(EndOutcome.Gone, Real(key, force: true).Outcome);
        });
    }

    [Fact]
    public void A_child_with_another_start_time_is_left_running()
    {
        if (!OperatingSystem.IsWindows())
            return;
        WithChild((child, key) =>
        {
            Assert.Equal(EndOutcome.Gone, Real(key with { Started = key.Started + 1 }, force: true).Outcome);
            Assert.False(child.WaitForExit(200));
        });
    }

    [Fact]
    public void A_child_without_a_window_is_not_asked()
    {
        if (!OperatingSystem.IsWindows())
            return;
        WithChild((child, key) =>
        {
            Assert.Empty(new WindowsProcessEnder().WithWindow([key]));
            Assert.Equal(EndOutcome.NoWindow, Real(key, force: false).Outcome);
            Assert.False(child.WaitForExit(200));
        });
    }

    /// <summary>The real system, without the right to end anything, that fails the test when a process would be ended.</summary>
    private sealed class NeverEnds : IWindowsEndSystem
    {
        private readonly WindowsEndSystem _real = new(WindowsEndSystem.QueryLimitedInformation);
        public int Attempts;

        public IEndableProcess? Open(int pid, out int error) =>
            _real.Open(pid, out error) is { } process ? new Handle(this, process) : null;

        public IReadOnlyList<(nint Window, int Pid)> Windows() => _real.Windows();

        public int Close(nint window)
        {
            Attempts++;
            Assert.Fail("A window would have been closed.");
            return 0;
        }

        private sealed class Handle(NeverEnds system, IEndableProcess process) : IEndableProcess
        {
            public void Dispose() => process.Dispose();
            public long? CreateTime() => process.CreateTime();
            public bool Ended() => process.Ended();
            public bool? Critical() => process.Critical();

            public int Terminate()
            {
                system.Attempts++;
                Assert.Fail("A process would have been terminated.");
                return 0;
            }
        }
    }

    [Fact]
    public void This_process_is_not_critical()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var process = new WindowsEndSystem(WindowsEndSystem.QueryLimitedInformation).Open(Environment.ProcessId, out _)!;
        Assert.False(process.Critical());
    }

    private static EndResult Forced(IWindowsEndSystem system, ProcessKey key) =>
        new WindowsProcessEnder(system).EndAsync([key], true, default).GetAwaiter().GetResult().Single();

    // Without elevation Windows may let none of them be opened, and then this checks nothing: the output says so.
    [Fact]
    public void A_critical_process_of_Windows_is_refused_without_an_attempt_to_end_it()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var system = new NeverEnds();
        int checked_ = 0;
        foreach (var candidate in new[] { "csrss", "wininit", "smss", "services" }.SelectMany(Process.GetProcessesByName))
        {
            using (candidate)
            {
                using var process = system.Open(candidate.Id, out _);
                if (process?.CreateTime() is not { } created || process.Critical() != true)
                    continue;
                var result = Forced(system, new("", candidate.Id, created));
                Assert.Equal(EndOutcome.Protected, result.Outcome);
                checked_++;
            }
        }

        output.WriteLine(checked_ == 0 ? "No critical process could be opened: nothing was checked." : $"{checked_} critical processes were refused.");
        Assert.Equal(0, system.Attempts);
    }
}
