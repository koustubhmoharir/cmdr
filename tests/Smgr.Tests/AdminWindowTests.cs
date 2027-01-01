using System.ComponentModel;
using System.Diagnostics;
using Processes.Core;
using Processes.Tui;
using Services.Core;
using Services.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Smgr.Tests;

// The window of an elevated smgr, and the command that restarts one that is not. Sudo and UAC are stand-ins.
[Collection("Terminal GUI")]
public class AdminWindowTests
{
    private sealed class Source : IProcessSource
    {
        public ProcessSnapshot Read(bool everything, CancellationToken ct) => new(TimeSpan.FromSeconds(1),
            [new ProcessInfo { Key = new ProcessKey("", 4321, 1), ParentPid = 0, Name = "example", Cpu = TimeSpan.Zero, Memory = 1024 }],
            4, 1L << 30, 4L << 30);

        // Everything is withheld.
        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => new(null, null);
    }

    private sealed class Services(bool windows) : IServiceManager
    {
        public readonly List<bool> Requests = [];
        public bool UserFails;
        public bool IsWindows => windows;

        public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) =>
            UserFails && scope == ServiceScope.User ? throw new InvalidOperationException("Failed to connect to bus: No medium found")
                : Task.FromResult<IReadOnlyList<ServiceInfo>>(
                    [new("example.service", ServiceState.Running, "enabled", "Example worker", 123, null, "running")]);

        public Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct)
        {
            lock (Requests) Requests.Add(sudo);
            return Task.FromResult(new ServiceResult(Outcome.Denied, "Access denied"));
        }
    }

    private sealed class Rig
    {
        public bool Elevated, Windows, UserFails;
        public int? PromptCode = 0;
        public Exception? Refusal;
        public readonly List<string[]> Prompts = [];
        public readonly List<ProcessStartInfo> Started = [];
        public Services Manager = null!;
    }

    private static void Test(Rig rig, Func<IApplication, SmgrWindow, IEnumerable<bool>> steps)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        rig.Manager = new Services(rig.Windows) { UserFails = rig.UserFails };
        var admin = new AdminStart
        {
            Elevated = false, Windows = rig.Windows, ProgramPath = Path.GetFullPath("smgr"), Assembly = null,
            CurrentFolder = () => Path.GetFullPath("."), LocalData = "", TerminalSession = () => null, ConsoleOwnerClass = () => null,
            RunningTerminal = () => null, FileExists = _ => false,
            RunAndWait = _ => throw new InvalidOperationException("Sudo runs after the interface."),
            Start = start =>
            {
                rig.Started.Add(start);
                if (rig.Refusal != null) throw rig.Refusal;
            },
        };
        using var window = new SmgrWindow(app, null)
        {
            Elevated = rig.Elevated, Admin = admin, ProcessesAvailable = true, ProcessSource = new Source(), ProcessesOnWindows = rig.Windows,
            ServiceManager = rig.Manager, EventReader = _ => new Events(),
            JournalCommand = (_, _, _) => new ProcessStartInfo("/bin/sh")
            {
                ArgumentList = { "-c", "exec sleep 30" }, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            },
            Authenticate = (start, _) =>
            {
                rig.Prompts.Add([start.FileName, .. start.ArgumentList]);
                return rig.PromptCode;
            },
        };
        UiScenario.Run(app, window, () => steps(app, window));
    }

    private sealed class Events : IServiceEvents
    {
        public async Task<ServiceResult> FollowAsync(System.Threading.Channels.ChannelWriter<string> output, CancellationToken ct)
        {
            await Task.Delay(System.Threading.Timeout.Infinite, ct);
            return new(Outcome.Success, "");
        }

        public Task<IReadOnlyList<string>> OlderAsync(string cursor, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static string Screen(IApplication app) =>
        string.Join('\n', Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));

    private static bool Shows(IApplication app, string text) => Screen(app).Contains(text);

    private static IEnumerable<bool> Sees(IApplication app, string text) => UiScenario.Until(() => Shows(app, text), text);

    // Opens the palette, takes its rows and closes it.
    private static IEnumerable<bool> Palette(IApplication app, List<string> rows)
    {
        rows.Clear();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            app.LayoutAndDraw();
            rows.AddRange(Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        return UiScenario.Until(() => rows.Count > 0, "the palette");
    }

    // Chooses a command of the palette by typing its name.
    private static void Command(IApplication app, string name)
    {
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char c in name) app.Keyboard.RaiseKeyDownEvent((Key)c);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
    }

    private static void Scope(IApplication app, string name)
    {
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char c in name) app.Keyboard.RaiseKeyDownEvent((Key)c);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.D0);
    }

    private static IEnumerable<bool> Listed(IApplication app, SmgrWindow window)
    {
        window.OpenServices();
        var list = Assert.IsType<ServicesView>(window.Active!.View);
        return UiScenario.Until(() => list.Selected != null, "the services");
    }

    private static IEnumerable<bool> OnProcesses(IApplication app, SmgrWindow window)
    {
        window.OpenProcesses();
        var list = Assert.IsType<ProcessesView>(window.Active!.View);
        return UiScenario.Until(() => list.Selected != null, "the processes");
    }

    [Theory]
    [InlineData(false, false, "smgr")]
    [InlineData(true, false, "smgr [root]")]
    [InlineData(true, true, "smgr [administrator]")]
    public void The_title_says_whether_smgr_is_elevated(bool elevated, bool windows, string name)
    {
        Test(new Rig { Elevated = elevated, Windows = windows }, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in Listed(app, window)) yield return tick;
            yield return true;
            Assert.Equal($"Services — {name}", window.Title);
            Assert.StartsWith($" {name} ▾", UiScenario.Row(app, 0));
        }
    }

    [Theory]
    [InlineData(false, false, "Restart with sudo")]
    [InlineData(false, true, "Restart as administrator")]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    // The cleanup tab is checked with its own tests.
    public void Every_tab_has_the_command_unless_smgr_is_elevated(bool elevated, bool windows, string? command)
    {
        if (!windows && !OperatingSystem.IsLinux()) return;
        Test(new Rig { Elevated = elevated, Windows = windows }, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            var rows = new List<string>();
            foreach (var tab in new Action[]
                {
                    window.OpenProcesses, window.OpenServices,
                    () => window.OpenJournal(ServiceScope.System, "example.service", false),
                })
            {
                tab();
                yield return true;
                foreach (var tick in Palette(app, rows)) yield return tick;
                Assert.Equal(command != null, rows.Any(row => row.Contains("Restart with sudo") || row.Contains("Restart as administrator")));
                if (command != null) Assert.Contains(rows, row => row.Contains(command));
                else Assert.DoesNotContain(rows, row => row.Contains("Sudo mode") || row.Contains("UAC mode") || row.Contains("Logs with sudo"));
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public void A_cancelled_password_keeps_smgr(int? code)
    {
        var rig = new Rig { PromptCode = code };
        Test(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in Listed(app, window)) yield return tick;
            Command(app, "Restart with");
            foreach (var tick in Sees(app, "Cannot restart with sudo · Authentication cancelled or unavailable.")) yield return tick;
            Assert.Equal(["/usr/bin/sudo", "-v"], Assert.Single(rig.Prompts));
            Assert.Null(window.RestartWithSudo);
            Assert.Same(window, app.TopRunnableView);
            foreach (var tick in Listed(app, window)) yield return tick;
        }
    }

    [Theory]
    [InlineData("processes", "processes")]
    [InlineData("services", "services")]
    [InlineData("log", "services")]
    public void With_the_password_the_window_ends_and_asks_for_the_shown_tab(string shown, string expected)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        using var window = new SmgrWindow(app, null)
        {
            Elevated = false, ProcessesAvailable = true, ProcessSource = new Source(), ProcessesOnWindows = false,
            ServiceManager = new Services(false), Authenticate = (_, _) => 0,
            JournalCommand = (_, _, _) => new ProcessStartInfo("/bin/sh")
            {
                ArgumentList = { "-c", "exec sleep 30" }, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            },
        };
        int ticks = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (shown == "processes") window.OpenProcesses();
            else if (shown == "services") window.OpenServices();
            else window.OpenJournal(ServiceScope.System, "example.service", false);
            Command(app, "Restart with");
            return false;
        });
        // Ends a window that does not end itself.
        app.AddTimeout(TimeSpan.FromSeconds(8), () =>
        {
            ticks++;
            app.RequestStop(window);
            return false;
        });

        app.Run(window);

        Assert.Equal(0, ticks);
        Assert.Equal([expected], window.RestartWithSudo!.Arguments);
    }

    [Fact]
    public void On_Windows_the_window_ends_when_the_elevated_smgr_was_started()
    {
        var rig = new Rig { Windows = true, Refusal = new Win32Exception(1223) };
        Test(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in Listed(app, window)) yield return tick;
            Command(app, "Restart as");
            foreach (var tick in Sees(app, "Administrator request cancelled.")) yield return tick;
            Assert.Single(rig.Started);
            Assert.Equal(["services"], rig.Started[0].ArgumentList);
            Assert.Same(window, app.TopRunnableView);
            Assert.Empty(rig.Prompts);
            Assert.Null(window.RestartWithSudo);

            rig.Refusal = null;
            Command(app, "Restart as");
            foreach (var tick in UiScenario.Until(() => rig.Started.Count == 2, "the start")) yield return tick;
        }
    }

    [Fact]
    public void An_elevated_smgr_asks_for_nothing_more()
    {
        var rig = new Rig { Elevated = true };
        Test(rig, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in Listed(app, window)) yield return tick;
            var list = Assert.IsType<ServicesView>(window.Active!.View);
            Assert.DoesNotContain("Sudo", UiScenario.Row(app, 2));
            app.Keyboard.RaiseKeyDownEvent(Key.R.WithCtrl);
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (var tick in Sees(app, "Access denied")) yield return tick;
            Assert.Equal([false], rig.Manager.Requests);
            Assert.NotEqual(true, DialogScope.Of(list)?.HasOpenDialog);
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public void The_details_of_a_process_offer_nothing_when_elevated(bool elevated, bool windows, bool offered)
    {
        Test(new Rig { Elevated = elevated, Windows = windows }, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in OnProcesses(app, window)) yield return tick;
            var list = window.Active!.View;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the details")) yield return tick;
            yield return true;
            Assert.Equal(offered, Shows(app, "Show all with sudo"));
            Assert.Equal(offered, DialogScope.Of(list)!.TopDialog!.SubViews.OfType<Button>().Any());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void As_root_the_user_scope_says_why_it_has_no_list(bool elevated)
    {
        Test(new Rig { Elevated = elevated, UserFails = true }, Steps);

        IEnumerable<bool> Steps(IApplication app, SmgrWindow window)
        {
            foreach (var tick in Listed(app, window)) yield return tick;
            var list = Assert.IsType<ServicesView>(window.Active!.View);
            Scope(app, "User");
            foreach (var tick in Sees(app, elevated ? ServicesView.UserScopeUnavailable : "Service list stale · Failed to connect"))
                yield return tick;
            Assert.Equal(!elevated, Shows(app, "Failed to connect"));
            Scope(app, "System");
            foreach (var tick in UiScenario.Until(() => list.Selected != null && !Shows(app, "systemd")
                && !Shows(app, "Failed to connect"), "the system scope")) yield return tick;
        }
    }
}
