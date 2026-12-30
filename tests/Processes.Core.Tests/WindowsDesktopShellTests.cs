using System.Runtime.CompilerServices;

namespace Processes.Core.Tests;

public sealed class WindowsDesktopShellTests
{
    private const int AccessDenied = 5, InvalidParameter = 87;
    private const int Old = 10, New = 20;

    // The shell and the calls about it. Time passes only by Pause.
    private sealed class Fake : IWindowsShellSystem, IShellProcess
    {
        public readonly List<string> Calls = [];
        public bool Elevated { get; set; }
        public int? Shell = Old;
        public int? Taskbar = Old;
        public long? Created = 100;
        public bool HasEnded, EndsAtTerminate;
        public int OpenError, TokenError, TerminateError, StartError;
        public bool EndsInTime = true;
        /// <summary>How long after the end Windows starts the shell again by itself, and how long the one started here takes.</summary>
        public TimeSpan? ByItself;
        public TimeSpan? AfterStart = TimeSpan.Zero;
        public Action? Terminating, Terminated, TakingToken;
        public TimeSpan Passed;
        public int Opened, Closed, TokensClosed;
        public IDisposable? Token, StartedWith;
        private TimeSpan? _back;

        public int? ShellPid() => Shell;

        public int? TaskbarPid() => _back is { } back && Passed >= back ? New : Taskbar;

        public IShellProcess? Open(int pid, out int error)
        {
            Calls.Add($"open {pid}");
            error = OpenError;
            if (error != 0)
                return null;
            Opened++;
            return this;
        }

        public int StartExplorer(IDisposable? token)
        {
            Calls.Add(token == null ? "start" : "start with token");
            Assert.Equal(0, TokensClosed);
            StartedWith = token;
            if (StartError == 0 && AfterStart is { } after)
                _back = Passed + after;
            return StartError;
        }

        public Task Pause(TimeSpan time)
        {
            Passed += time;
            return Task.CompletedTask;
        }

        public void Dispose() => Closed++;

        public long? CreateTime() => Created;

        public bool Ended() => HasEnded;

        public IDisposable? UserToken(out int error)
        {
            Calls.Add("token");
            TakingToken?.Invoke();
            error = TokenError;
            return error == 0 ? Token = new Handle(this) : null;
        }

        public int Terminate()
        {
            Calls.Add("terminate");
            Terminating?.Invoke();
            if (EndsAtTerminate) HasEnded = true;
            if (TerminateError != 0)
                return TerminateError;
            Taskbar = null;
            if (ByItself is { } after)
                _back = Passed + after;
            Terminated?.Invoke();
            return 0;
        }

        public bool WaitForEnd(TimeSpan time)
        {
            Calls.Add($"wait {time.TotalSeconds}");
            return EndsInTime;
        }

        private sealed class Handle(Fake fake) : IDisposable
        {
            public void Dispose() => fake.TokensClosed++;
        }
    }

    private readonly Fake _fake = new();

    private ShellRestart Restart(CancellationToken ct = default, long started = 100)
    {
        var result = new WindowsDesktopShell(_fake).RestartAsync(new("", Old, started), ct).GetAwaiter().GetResult();
        Assert.Equal(_fake.Opened, _fake.Closed);
        Assert.Equal(_fake.Token == null ? 0 : 1, _fake.TokensClosed);
        return result;
    }

    [Fact]
    public void The_shell_is_the_one_that_the_system_names()
    {
        Assert.Equal(Old, new WindowsDesktopShell(_fake).Pid());
        _fake.Shell = null;
        Assert.Null(new WindowsDesktopShell(_fake).Pid());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void When_Windows_starts_it_again_nothing_is_started(int seconds)
    {
        _fake.Elevated = true;
        _fake.ByItself = TimeSpan.FromSeconds(seconds);

        Assert.Equal(new(ShellOutcome.Restarted, ""), Restart());
        Assert.Equal(["open 10", "token", "terminate", "wait 5"], _fake.Calls);
        Assert.Equal(TimeSpan.FromSeconds(seconds), _fake.Passed);
    }

    [Fact]
    public void Elevated_it_is_started_with_the_token_taken_before_the_end()
    {
        _fake.Elevated = true;

        Assert.Equal(ShellOutcome.Restarted, Restart().Outcome);
        Assert.Equal(["open 10", "token", "terminate", "wait 5", "start with token"], _fake.Calls);
        Assert.Same(_fake.Token, _fake.StartedWith);
        Assert.Equal(TimeSpan.FromSeconds(3), _fake.Passed);
    }

    [Fact]
    public void Not_elevated_it_is_started_without_a_token()
    {
        _fake.TokenError = AccessDenied;

        Assert.Equal(ShellOutcome.Restarted, Restart().Outcome);
        Assert.Equal(["open 10", "terminate", "wait 5", "start"], _fake.Calls);
    }

    [Fact]
    public void Without_the_token_nothing_is_ended()
    {
        _fake.Elevated = true;
        _fake.TokenError = AccessDenied;

        var result = Restart();

        Assert.Equal(ShellOutcome.Failed, result.Outcome);
        Assert.StartsWith("Explorer could not be started again with the user's normal rights, so it was not ended", result.Message);
        Assert.Equal(["open 10", "token"], _fake.Calls);
    }

    [Fact]
    public void Another_creation_time_and_an_ended_one_change_nothing()
    {
        Assert.Equal(ShellOutcome.Gone, Restart(started: 101).Outcome);
        _fake.HasEnded = true;
        Assert.Equal(ShellOutcome.Gone, Restart().Outcome);
        Assert.Equal(["open 10", "open 10"], _fake.Calls);
    }

    [Fact]
    public void Without_a_creation_time_nothing_is_ended()
    {
        _fake.Created = null;
        Assert.Equal(ShellOutcome.Failed, Restart().Outcome);
        Assert.Equal(["open 10"], _fake.Calls);
    }

    [Theory]
    [InlineData(New)]
    [InlineData(null)]
    public void What_no_longer_owns_the_shell_is_left_alone(int? owner)
    {
        _fake.Elevated = true;
        _fake.Shell = owner;

        Assert.Equal(new(ShellOutcome.Failed, "That Explorer no longer runs the desktop."), Restart());
        Assert.Equal(["open 10"], _fake.Calls);
    }

    [Theory]
    [InlineData(AccessDenied, 0, ShellOutcome.Denied)]
    [InlineData(InvalidParameter, 0, ShellOutcome.Gone)]
    [InlineData(31, 0, ShellOutcome.Failed)]
    [InlineData(0, AccessDenied, ShellOutcome.Denied)]
    [InlineData(0, 31, ShellOutcome.Failed)]
    public void What_Windows_refuses_is_not_started(int open, int terminate, ShellOutcome outcome)
    {
        _fake.OpenError = open;
        _fake.TerminateError = terminate;

        var result = Restart();

        Assert.Equal(outcome, result.Outcome);
        if (outcome == ShellOutcome.Denied) Assert.Equal("Not permitted.", result.Message);
        Assert.DoesNotContain("start", _fake.Calls);
    }

    [Fact]
    public void What_ends_by_itself_before_it_is_ended_is_gone()
    {
        _fake.TerminateError = AccessDenied;
        _fake.EndsAtTerminate = true;

        Assert.Equal(ShellOutcome.Gone, Restart().Outcome);
    }

    [Fact]
    public void One_that_does_not_end_in_time_is_reported()
    {
        _fake.EndsInTime = false;

        var result = Restart();

        Assert.Equal(ShellOutcome.NotBack, result.Outcome);
        Assert.StartsWith("Explorer has not ended yet.", result.Message);
        Assert.Contains("Ctrl+Shift+Esc", result.Message);
        Assert.DoesNotContain("start", _fake.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(AccessDenied)]
    public void One_that_does_not_come_back_says_how_to_start_it(int startError)
    {
        _fake.StartError = startError;
        _fake.AfterStart = null;

        var result = Restart();

        Assert.Equal(ShellOutcome.NotBack, result.Outcome);
        Assert.StartsWith("Explorer is not running. To start it, press Ctrl+Shift+Esc, then Run new task, explorer.", result.Message);
        Assert.Equal(TimeSpan.FromSeconds(startError == 0 ? 8 : 3), _fake.Passed);
    }

    [Fact]
    public void The_one_started_is_given_five_seconds()
    {
        _fake.AfterStart = TimeSpan.FromSeconds(5);
        Assert.Equal(ShellOutcome.Restarted, Restart().Outcome);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancelled_before_the_end_nothing_is_ended(bool whileTakingTheToken)
    {
        using var cancel = new CancellationTokenSource();
        _fake.Elevated = true;
        if (whileTakingTheToken) _fake.TakingToken = cancel.Cancel;
        else cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => Restart(cancel.Token));
        Assert.DoesNotContain("terminate", _fake.Calls);
        Assert.Equal(_fake.Opened, _fake.Closed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancelled_from_the_end_on_it_is_still_restarted(bool afterIt)
    {
        using var cancel = new CancellationTokenSource();
        if (afterIt) _fake.Terminated = cancel.Cancel;
        else _fake.Terminating = cancel.Cancel;

        Assert.Equal(ShellOutcome.Restarted, Restart(cancel.Token).Outcome);
        Assert.Contains("start", _fake.Calls);
    }

    [Fact]
    public void The_structures_of_CreateProcess_have_the_size_of_64_bit_Windows()
    {
        if (nint.Size != 8)
            return;
        Assert.Equal(104, Unsafe.SizeOf<WindowsShellSystem.StartupInfo>());
        Assert.Equal(24, Unsafe.SizeOf<WindowsShellSystem.ProcessInformation>());
    }
}
