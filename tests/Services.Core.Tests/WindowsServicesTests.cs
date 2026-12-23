using System.ComponentModel;
using Services.Core;

public class WindowsServicesTests
{
    private sealed class Fake : IWindowsServiceControl, IWindowsServiceHandle
    {
        public WindowsServiceSnapshot Current = new("demo", "Demo display", 0x10, 4, 1, 123, "manual", "Description");
        public int Starts, Stops;
        public int OpenError, StartError, StopError;
        public Action? AfterStop;
        public Queue<uint> States = new();
        public List<string> Operations = new();
        public IReadOnlyList<WindowsServiceSnapshot> List(CancellationToken ct) => new[] { Current };
        public IWindowsServiceHandle Open(string name, ServiceAction action) { if (OpenError != 0) throw new Win32Exception(OpenError); return this; }
        public WindowsServiceSnapshot Query(bool includeConfig = false)
        {
            if (States.Count > 0) Current = Current with { State = States.Dequeue() };
            Operations.Add($"query:{Current.State}");
            return Current;
        }
        public void Start() { Operations.Add("start"); Starts++; if (StartError != 0) throw new Win32Exception(StartError); Current = Current with { State = 4 }; }
        public void Stop() { Operations.Add("stop"); Stops++; if (StopError != 0) throw new Win32Exception(StopError); Current = Current with { State = 1 }; AfterStop?.Invoke(); }
        public void Dispose() { }
    }
    private static WindowsServices Manager(Fake fake) => new((_, _, _) => Task.FromResult(new ServiceResult(Outcome.Success, "elevated")), fake);
    [Theory]
    [InlineData("")]
    [InlineData("a\\b")]
    [InlineData("a/b")]
    [InlineData("a\nb")]
    public void RejectsInvalidNames(string name) => Assert.False(WindowsServices.ValidName(name));
    [Fact]
    public async Task DiscoveryMapsMetadataAndCapabilities()
    {
        var fake = new Fake();
        var row = Assert.Single(await Manager(fake).ListAsync(ServiceScope.System, default));
        Assert.Equal("Demo display", row.DisplayName);
        Assert.Equal("Description", row.Description);
        Assert.True(row.CanStop);
        fake.Current = fake.Current with { State = 1, Startup = "disabled" };
        row = Assert.Single(await Manager(fake).ListAsync(ServiceScope.System, default));
        Assert.False(row.CanStart);
    }
    [Theory]
    [InlineData(0, ServiceState.Stopped)]
    [InlineData(1077, ServiceState.Stopped)]
    [InlineData(1067, ServiceState.Failed)]
    public async Task DiscoveryDistinguishesConfirmedFailures(uint exitCode, ServiceState expected)
    {
        var fake = new Fake();
        fake.Current = fake.Current with { State = 1, Win32Exit = exitCode };
        var row = Assert.Single(await Manager(fake).ListAsync(ServiceScope.System, default));
        Assert.Equal(expected, row.State);
        if (expected == ServiceState.Failed) Assert.Contains("1067", row.Detail);
    }
    [Fact]
    public async Task PendingServiceCannotBeStopped()
    {
        var fake = new Fake();
        fake.Current = fake.Current with { State = 2 };
        var row = Assert.Single(await Manager(fake).ListAsync(ServiceScope.System, default));
        Assert.Equal(ServiceState.Starting, row.State);
        Assert.Equal(Outcome.Error, (await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Stop, false, default)).Outcome);
        Assert.Equal(0, fake.Stops);
    }
    [Fact]
    public async Task DependentServiceRefusalIsReportedWithoutStarting()
    {
        var fake = new Fake { StopError = 1051 };
        var result = await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Restart, false, default);
        Assert.Equal(Outcome.Error, result.Outcome);
        Assert.Equal(1051, result.NativeError);
        Assert.Equal(0, fake.Starts);
    }
    [Fact]
    public async Task RestartWaitsForStopAndCompletesAfterCancellation()
    {
        using var cts = new CancellationTokenSource();
        var fake = new Fake { AfterStop = () => cts.Cancel() };
        foreach (uint state in new uint[] { 4, 3, 1, 1, 2, 4 }) fake.States.Enqueue(state);
        var result = await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Restart, false, cts.Token);
        Assert.Equal(Outcome.Success, result.Outcome);
        Assert.Equal(new[] { "query:4", "stop", "query:3", "query:1", "query:1", "start", "query:2", "query:4" }, fake.Operations);
    }
    [Fact]
    public async Task RestartStopsBeforeStartingAndReportsPartialFailure()
    {
        var fake = new Fake { StartError = 5 };
        var result = await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Restart, false, default);
        Assert.Equal(Outcome.PartialFailure, result.Outcome);
        Assert.Equal(5, result.NativeError);
        Assert.Equal(1, fake.Stops);
        Assert.Equal(1, fake.Starts);
    }
    [Fact]
    public async Task DenialBeforeMutationIsEligibleForElevation()
    {
        var fake = new Fake { OpenError = 5 };
        var manager = Manager(fake);
        Assert.Equal(Outcome.Denied, (await manager.RunAsync(ServiceScope.System, "demo", ServiceAction.Restart, false, default)).Outcome);
        Assert.Equal(0, fake.Stops);
        Assert.Equal("elevated", (await manager.RunAsync(ServiceScope.System, "demo", ServiceAction.Restart, true, default)).Message);
    }
    [Fact]
    public async Task RefusesDriversAndUnavailableControls()
    {
        var fake = new Fake();
        fake.Current = fake.Current with { Type = 1 };
        Assert.Equal(Outcome.Error, (await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Stop, false, default)).Outcome);
        fake.Current = fake.Current with { Type = 0x10, Controls = 0 };
        Assert.Equal(Outcome.Error, (await Manager(fake).RunAsync(ServiceScope.System, "demo", ServiceAction.Stop, false, default)).Outcome);
        Assert.Equal(0, fake.Stops);
    }
    [Fact]
    public async Task WindowsDiscoveryIsReadOnly()
    {
        if (!OperatingSystem.IsWindows()) return;
        var manager = new WindowsServices((_, _, _) => throw new InvalidOperationException());
        var rows = await manager.ListAsync(ServiceScope.System, default);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.True(WindowsServices.ValidName(row.Unit)));
    }
}
