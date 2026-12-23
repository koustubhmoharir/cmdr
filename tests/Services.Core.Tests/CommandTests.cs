using Services.Core;

public class CommandTests
{
    [Theory]
    [InlineData("--help.service")]
    [InlineData("foo*.service")]
    [InlineData("a@.service")]
    [InlineData("foo.service;id")]
    public void RejectsInvalidUnits(string unit) => Assert.Throws<ArgumentException>(() => LinuxCommands.Journal(ServiceScope.System, unit, false));

    [Fact]
    public void JournalUsesArgumentsAndNoninteractiveSudo()
    {
        var p = LinuxCommands.Journal(ServiceScope.System, "sshd.service", true);
        Assert.Equal("/usr/bin/sudo", p.FileName);
        Assert.Contains("-n", p.ArgumentList);
        Assert.Contains("--output=json", p.ArgumentList);
        Assert.True(p.RedirectStandardOutput);
        Assert.Throws<ArgumentException>(() => LinuxCommands.Journal(ServiceScope.User, "sshd.service", true));
    }
    [Fact]
    public void ClassifiesFailures()
    {
        Assert.Equal(Outcome.PasswordRequired, LinuxCommands.Failure(1, "sudo: a password is required", true).Outcome);
        Assert.Equal(Outcome.Denied, LinuxCommands.Failure(1, "Access denied", false).Outcome);
        Assert.Equal(Outcome.Error, LinuxCommands.Failure(1, "failed", false).Outcome);
    }
}

public class DiscoveryTests
{
    private sealed class FakeSystemd : Systemd
    {
        public List<string[]> Calls { get; } = new();
        public bool Cancel { get; set; }
        protected override Task<(int Code, string Output, string Error)> Execute(System.Diagnostics.ProcessStartInfo p, CancellationToken ct)
        {
            Calls.Add(p.ArgumentList.ToArray());
            ct.ThrowIfCancellationRequested();
            if (Cancel) throw new OperationCanceledException(ct);
            if (p.ArgumentList.Contains("list-unit-files"))
                return Task.FromResult((0, "demo.service enabled enabled\nalias.service alias -\nmasked.service masked enabled\n", ""));
            if (p.ArgumentList.Contains("show"))
                return Task.FromResult((0, "Id=demo.service\nNames=demo.service alias.service\nActiveState=active\nSubState=running\nDescription=Demo\nMainPID=123\nActiveEnterTimestampMonotonic=1\n\n", ""));
            return Task.FromResult((0, "", ""));
        }
    }
    [Fact]
    public async Task DiscoveryCombinesLoadedAndInstalledAndFiltersAliases()
    {
        var fake = new FakeSystemd();
        var rows = await fake.ListAsync(ServiceScope.System, CancellationToken.None);
        Assert.Equal(2, rows.Count);
        Assert.Equal(123, rows.Single(x => x.Unit == "demo.service").Pid);
        Assert.Equal(ServiceState.Running, rows.Single(x => x.Unit == "demo.service").State);
        Assert.False(rows.Single(x => x.Unit == "masked.service").CanStart);
        Assert.Equal(2, fake.Calls.Count);
    }
    [Fact]
    public async Task CommandsPropagateCancellation()
    {
        var fake = new FakeSystemd();
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fake.ListAsync(ServiceScope.System, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fake.RunAsync(ServiceScope.System, "demo.service", ServiceAction.Start, false, cts.Token));
    }
    [Fact]
    public async Task ElevatedCommandMatchesInteractiveArguments()
    {
        var fake = new FakeSystemd();
        await fake.RunAsync(ServiceScope.System, "demo.service", ServiceAction.Restart, true, CancellationToken.None);
        Assert.Equal(Systemd.Interactive("demo.service", ServiceAction.Restart).ArgumentList, fake.Calls.Single().Skip(1));
    }
}

public class HistoryTests
{
    [Theory]
    [InlineData("Interactive authentication required.")]
    [InlineData("Interactive authentication is required.")]
    public void ClassifiesInteractiveAuthentication(string error) => Assert.Equal(Outcome.Denied, LinuxCommands.Failure(1, error, false).Outcome);

    [Fact]
    public void HistoryUsesCursorAndDoesNotFollow()
    {
        var p = LinuxCommands.History(ServiceScope.User, "demo.service", false, "s=abc;i=1");
        Assert.Contains("--user", p.ArgumentList);
        Assert.Contains("--cursor=s=abc;i=1", p.ArgumentList);
        Assert.Contains("--reverse", p.ArgumentList);
        Assert.Contains("--lines=501", p.ArgumentList);
        Assert.DoesNotContain("--follow", p.ArgumentList);
        Assert.Throws<ArgumentException>(() => LinuxCommands.History(ServiceScope.User, "demo.service", true, "cursor"));
    }

    [Fact]
    public void RemovesControlsFromErrors()
    {
        Assert.DoesNotContain('\u001b', LinuxCommands.Failure(1, "error\u001b[31m", false).Message);
        Assert.Equal(Outcome.Error, LinuxCommands.Failure(1, "unit password service failed", true).Outcome);
        var info = new ServiceInfo("demo.service", ServiceState.Stopped, "masked-runtime", "", null, null, "");
        Assert.False(info.CanStart);
    }
}
