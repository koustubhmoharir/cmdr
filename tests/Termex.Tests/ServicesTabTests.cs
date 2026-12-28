using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Services.Core;
using Services.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

[Collection("Terminal GUI")]
public class ServicesTabTests
{
    private sealed class FakeManager(bool windows = false) : IServiceManager
    {
        public bool IsWindows => windows;
        public ConcurrentQueue<(string Unit, ServiceAction Action, bool Sudo)> Requests { get; } = new();
        public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ServiceInfo>>([new(windows ? "BITS" : "example.service", ServiceState.Running,
                "enabled", "Example worker", 123, null, "running") { DisplayName = "Example worker" }]);

        public Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct)
        {
            Requests.Enqueue((unit, action, sudo));
            if (windows && sudo) return Task.FromResult(new ServiceResult(Outcome.Error, "Administrator request cancelled."));
            return Task.FromResult(new ServiceResult(sudo ? Outcome.PasswordRequired : Outcome.Denied, "Access denied"));
        }
    }

    private sealed class FakeEvents : IServiceEvents
    {
        public CancellationToken Token;
        public string? Cursor;
        public async Task<ServiceResult> FollowAsync(ChannelWriter<string> output, CancellationToken ct)
        {
            Token = ct;
            await output.WriteAsync("""{"MESSAGE":"journal test message","__CURSOR":"anchor","PRIORITY":"4","__REALTIME_TIMESTAMP":"1777777777000000"}""", ct);
            await Task.Delay(System.Threading.Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
        public Task<IReadOnlyList<string>> OlderAsync(string cursor, CancellationToken ct)
        {
            Cursor = cursor;
            return Task.FromResult<IReadOnlyList<string>>(["""{"MESSAGE":"older test message","__CURSOR":"before"}"""]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ServicesAndJournalAreReusableNonFileTabs(bool windows)
    {
        if (!windows && !OperatingSystem.IsLinux()) return;
        var events = new FakeEvents();
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 25);
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            ServiceManager = new FakeManager(windows),
            EventReader = name =>
            {
                Assert.Equal("BITS", name);
                return events;
            },
            JournalCommand = (_, _, _) => Child("echo '{\"MESSAGE\":\"journal test message\",\"PRIORITY\":\"4\",\"__REALTIME_TIMESTAMP\":\"1777777777000000\"}'; exec sleep 30")
        };
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (app.TopRunnableView is not CommandPaletteDialog) return true;
                foreach (char c in "services") app.Keyboard.RaiseKeyDownEvent((Key)c);
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                return false;
            });
            app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
            var initial = Assert.IsType<ServicesSession>(workspace.Active);
            var list = Assert.IsType<ServicesView>(initial.View);
            foreach (var tick in UiScenario.Until(() => list.Selected != null, "service discovery")) yield return tick;
            Assert.Contains(windows ? "BITS" : "example", UiScenario.Row(app, 4));
            Assert.Contains("^R Restart", UiScenario.Row(app, app.Screen.Height - 1));
            Assert.Contains("F5 Refresh", UiScenario.Row(app, app.Screen.Height - 1));
            string header = UiScenario.Row(app, 3);
            string data = UiScenario.Row(app, 4);
            Assert.Equal(header.IndexOf("PID", StringComparison.Ordinal), data.IndexOf("123", StringComparison.Ordinal));
            Assert.Equal(header.IndexOf("Startup", StringComparison.Ordinal), data.IndexOf("enabled", StringComparison.Ordinal));
            app.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl);
            yield return true;
            var journal = Assert.IsType<JournalTab>(workspace.Active);
            Assert.Equal(windows ? "BITS logs" : "example logs", journal.Path);
            foreach (var tick in UiScenario.Until(() => Enumerable.Range(2, 6).Any(i => UiScenario.Row(app, i).Contains("journal test message")), "live journal row")) yield return tick;
            if (windows)
            {
                app.Keyboard.RaiseKeyDownEvent(Key.F5);
                foreach (var tick in UiScenario.Until(() => events.Cursor == "anchor", "older events")) yield return tick;
            }
            workspace.OpenServices();
            Assert.Same(initial, workspace.Active);
            workspace.OpenJournal(ServiceScope.System, windows ? "bits" : "example.service", false);
            Assert.Same(journal, workspace.Active);
            Assert.Equal(2, workspace.Sessions.Count);
            Assert.Empty(((IEditorHostFiles)workspace).OpenFiles);
            app.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            yield return true;
            Assert.Same(initial, workspace.Active);
            if (windows) Assert.True(events.Token.IsCancellationRequested);
        }
    }

    [Theory]
    [InlineData("Auto", false)]
    [InlineData("Off", false)]
    [InlineData("Ask", false)]
    [InlineData("Auto", true)]
    [InlineData("Off", true)]
    [InlineData("Ask", true)]
    public void RestartConfirmsThenElevatesOnlyWhenAllowed(string mode, bool windows)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        var manager = new FakeManager(windows);
        ProcessStartInfo? requested = null;
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            ServiceManager = manager,
            Sudo = Enum.Parse<SudoMode>(mode),
            Authenticate = (start, _) => { requested = start; return 0; }
        };
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            workspace.OpenServices();
            var list = Assert.IsType<ServicesView>(workspace.Active!.View);
            foreach (var tick in UiScenario.Until(() => list.Selected != null)) yield return tick;
            app.Keyboard.RaiseKeyDownEvent(Key.R.WithCtrl);
            yield return true;
            Assert.Empty(manager.Requests);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            if (mode == "Ask")
            {
                foreach (var tick in UiScenario.Until(() => !manager.Requests.IsEmpty && DialogScope.Of(list)?.HasOpenDialog == true, "sudo consent")) yield return tick;
                Assert.Single(manager.Requests);
                Assert.Null(requested);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            }
            bool auto = mode == "Auto";
            foreach (var tick in UiScenario.Until(() => auto && !windows ? requested != null :
                UiScenario.Row(app, app.Screen.Height - 2).Contains(auto ? "Administrator request cancelled" : "Access denied"), "restart response")) yield return tick;
            Assert.Equal((windows ? "BITS" : "example.service", ServiceAction.Restart, false), manager.Requests.First());
            Assert.Equal(auto ? 2 : 1, manager.Requests.Count);
            if (auto) Assert.True(manager.Requests.Last().Sudo);
            if (auto && !windows)
            {
                Assert.Equal("/usr/bin/sudo", requested!.FileName);
                Assert.Equal("example.service", requested.ArgumentList.Last());
            }
            else Assert.Null(requested);
        }
    }

    [Fact]
    public void RestrictedJournalAuthenticatesOnceThenRestartsTheReader()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 25);
        int attempts = 0;
        var prompts = new List<ProcessStartInfo>();
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            Sudo = SudoMode.Auto,
            ServiceManager = new FakeManager(),
            Authenticate = (start, _) => { prompts.Add(start); return 0; },
            JournalCommand = (_, _, elevated) =>
            {
                if (!elevated) return Child("echo 'Permission denied' >&2; exit 1");
                if (Interlocked.Increment(ref attempts) == 1) return Child("echo 'sudo: a password is required' >&2; exit 1");
                return Child("echo '{\"MESSAGE\":\"after authentication\"}'; exec sleep 30");
            }
        };
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            workspace.OpenJournal(ServiceScope.System, "example.service", false);
            foreach (var tick in UiScenario.Until(() => Enumerable.Range(2, 6).Any(i =>
                UiScenario.Row(app, i).Contains("after authentication")), "authenticated reader")) yield return tick;
            var prompt = Assert.Single(prompts);
            Assert.Equal("/usr/bin/sudo", prompt.FileName);
            Assert.Equal("-v", Assert.Single(prompt.ArgumentList));
            Assert.Equal(2, attempts);
            Assert.Contains("[sudo]", workspace.Active!.Path);
        }
    }

    private static ProcessStartInfo Child(string script) => new("/bin/sh")
    {
        ArgumentList = { "-c", script }, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
    };

    [Fact]
    public async Task StreamingStopsOnCancellationAndRecognizesPartialJournalAccess()
    {
        if (!OperatingSystem.IsLinux()) return;
        var pipe = Channel.CreateBounded<string>(1);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var denied = await JournalTab.Stream(Child("echo 'Hint: You are currently not seeing messages from other users' >&2; exec sleep 30"), false, pipe.Writer, stop.Token);
        Assert.Equal(Outcome.Denied, denied.Outcome);
        var stream = JournalTab.Stream(Child("echo $$; exec sleep 30"), false, pipe.Writer, stop.Token);
        using var child = Process.GetProcessById(int.Parse(await pipe.Reader.ReadAsync(stop.Token)));
        stop.Cancel();
        Assert.True(child.WaitForExit(2000));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.WaitAsync(TimeSpan.FromSeconds(3)));
    }
}
