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
    private sealed class FakeManager : Systemd
    {
        public ConcurrentQueue<(string Unit, ServiceAction Action, bool Sudo)> Requests { get; } = new();
        public override Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ServiceInfo>>([new("example.service", ServiceState.Running, "enabled", "Example worker", 123, null, "running")]);

        public override Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct)
        {
            Requests.Enqueue((unit, action, sudo));
            return Task.FromResult(new ServiceResult(sudo ? Outcome.PasswordRequired : Outcome.Denied, "Access denied"));
        }
    }

    [Fact]
    public void ServicesAndJournalAreReusableNonFileTabs()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 25);
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            ServiceManager = new FakeManager(),
            JournalCommand = (_, _, _) => Child("echo '{\"MESSAGE\":\"journal test message\",\"PRIORITY\":\"4\",\"__REALTIME_TIMESTAMP\":\"1777777777000000\"}'; exec sleep 30")
        };
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            workspace.OpenServices();
            var initial = Assert.IsType<ServicesSession>(workspace.Active);
            var list = Assert.IsType<ServicesView>(initial.View);
            foreach (var tick in UiScenario.Until(() => list.Selected != null, "service discovery")) yield return tick;
            Assert.Contains("example", UiScenario.Row(app, 4));
            Assert.Contains("^R Restart", UiScenario.Row(app, 24));
            Assert.Contains("F5 Refresh", UiScenario.Row(app, 24));
            string header = UiScenario.Row(app, 3);
            string data = UiScenario.Row(app, 4);
            Assert.Equal(header.IndexOf("PID", StringComparison.Ordinal), data.IndexOf("123", StringComparison.Ordinal));
            Assert.Equal(header.IndexOf("Startup", StringComparison.Ordinal), data.IndexOf("enabled", StringComparison.Ordinal));
            app.Keyboard.RaiseKeyDownEvent(Key.L.WithCtrl);
            yield return true;
            var journal = Assert.IsType<JournalTab>(workspace.Active);
            Assert.Equal("example logs", journal.Path);
            foreach (var tick in UiScenario.Until(() => Enumerable.Range(2, 6).Any(i => UiScenario.Row(app, i).Contains("journal test message")), "live journal row")) yield return tick;
            workspace.OpenServices();
            Assert.Same(initial, workspace.Active);
            workspace.OpenJournal(ServiceScope.System, "example.service", false);
            Assert.Same(journal, workspace.Active);
            Assert.Equal(2, workspace.Sessions.Count);
            Assert.Empty(((IEditorHostFiles)workspace).OpenFiles);
            app.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            yield return true;
            Assert.Same(initial, workspace.Active);
        }
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("Off")]
    [InlineData("Ask")]
    public void RestartConfirmsThenElevatesOnlyWhenAllowed(string mode)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 25);
        var manager = new FakeManager();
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
            foreach (var tick in UiScenario.Until(() => auto ? requested != null : UiScenario.Row(app, 23).Contains("Access denied"), "restart response")) yield return tick;
            Assert.Equal(("example.service", ServiceAction.Restart, false), manager.Requests.First());
            Assert.Equal(auto ? 2 : 1, manager.Requests.Count);
            if (auto)
            {
                Assert.True(manager.Requests.Last().Sudo);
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
