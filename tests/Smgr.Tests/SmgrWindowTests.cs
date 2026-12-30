using System.Diagnostics;
using Processes.Core;
using Processes.Tui;
using Services.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Smgr.Tests;

[Collection("Terminal GUI")]
public class SmgrWindowTests
{
    private sealed class Source : IProcessSource
    {
        private int _reads;
        public int Reads => Volatile.Read(ref _reads);

        public ProcessSnapshot Read(bool everything, CancellationToken ct)
        {
            int read = Interlocked.Increment(ref _reads);
            var info = new ProcessInfo { Key = new ProcessKey("", 4321, 1), ParentPid = 0, Name = "example", Cpu = TimeSpan.Zero, Memory = 1024, Commit = 2048 };
            return new ProcessSnapshot(TimeSpan.FromSeconds(read), [info], 4, 1L << 30, 4L << 30);
        }

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => new(null, null);
    }

    private sealed class Services : IServiceManager
    {
        public bool IsWindows => false;
        public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) => Task.FromResult<IReadOnlyList<ServiceInfo>>(
            [new("example.service", ServiceState.Running, "enabled", "Example worker", 123, null, "running")]);
        public Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct) =>
            throw new InvalidOperationException();
    }

    private static ProcessStartInfo Child() => new("/bin/sh")
    {
        ArgumentList = { "-c", "echo '{\"MESSAGE\":\"journal test message\"}'; exec sleep 30" },
        UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
    };

    private static void Test(Func<IApplication, SmgrWindow, Source, IEnumerable<bool>> steps, bool processes = true, string? settings = null, bool windows = false)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        var source = new Source();
        using var window = new SmgrWindow(app, settings)
        {
            Elevated = false, ProcessesAvailable = processes, ProcessSource = source, ProcessesOnWindows = windows, ServiceManager = new Services(),
            JournalCommand = (_, _, _) => Child(),
        };
        UiScenario.Run(app, window, () => steps(app, window, source));
    }

    private static bool Shows(IApplication app, string text) =>
        Enumerable.Range(0, app.Screen.Height).Any(row => UiScenario.Row(app, row).Contains(text));

    private static void MiddleClickTab(IApplication app, string title)
    {
        int column = UiScenario.Row(app, 0).IndexOf(title, StringComparison.Ordinal);
        Assert.True(column >= 0, $"No tab '{title}'.");
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.MiddleButtonClicked, ScreenPosition = new(column + 1, 0) });
    }

    private static string[] Titles(SmgrWindow window) => window.Sessions.Select(session => session.Path).ToArray();

    [Fact]
    public void TheFixedTabsCannotBeClosed() => Test(FixedSteps);

    private static IEnumerable<bool> FixedSteps(IApplication app, SmgrWindow window, Source source)
    {
        window.OpenProcesses();
        yield return true;
        Assert.Equal("Processes — smgr", window.Title);
        Assert.Contains("smgr ▾", UiScenario.Row(app, 0));
        foreach (string title in new[] { "Processes", "Services" })
        {
            var shown = window.Active;
            app.Keyboard.RaiseKeyDownEvent(Key.F4.WithCtrl);
            yield return true;
            Assert.Same(shown, window.Active);
            MiddleClickTab(app, title);
            yield return true;
            Assert.Equal(["Processes", "Services"], Titles(window));
            app.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
            yield return true;
        }

        window.Close(window.Active!);
        Assert.Equal(2, window.Sessions.Count);
    }

    [Fact]
    public void CtrlPageKeysWrapOverAllTabs() => Test(WrapSteps);

    private static IEnumerable<bool> WrapSteps(IApplication app, SmgrWindow window, Source source)
    {
        if (!OperatingSystem.IsLinux()) yield break;
        window.OpenJournal(ServiceScope.System, "example.service", false);
        yield return true;
        Assert.Equal(["Processes", "Services", "example logs"], Titles(window));
        foreach (string expected in new[] { "Processes", "Services", "example logs", "Processes" })
        {
            app.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
            yield return true;
            Assert.Equal(expected, window.Active!.Path);
        }

        foreach (string expected in new[] { "example logs", "Services", "Processes", "example logs" })
        {
            app.Keyboard.RaiseKeyDownEvent(Key.PageUp.WithCtrl);
            yield return true;
            Assert.Equal(expected, window.Active!.Path);
        }
    }

    [Fact]
    public void ClosingTheLastLogGoesBackToServices() => Test(LastLogSteps);

    private static IEnumerable<bool> LastLogSteps(IApplication app, SmgrWindow window, Source source)
    {
        if (!OperatingSystem.IsLinux()) yield break;
        window.OpenJournal(ServiceScope.System, "example.service", false);
        yield return true;
        MiddleClickTab(app, "example logs");
        yield return true;
        Assert.Equal(["Processes", "Services"], Titles(window));
        Assert.Equal("Services", window.Active!.Path);
        Assert.Equal("Services — smgr", window.Title);
    }

    [Fact]
    public void WithoutProcessesThereIsOnlyServices() => Test(OnlyServicesSteps, processes: false);

    private static IEnumerable<bool> OnlyServicesSteps(IApplication app, SmgrWindow window, Source source)
    {
        window.OpenProcesses();
        yield return true;
        Assert.IsType<ServicesSession>(window.Active);
        Assert.Equal(["Services"], Titles(window));
        app.Keyboard.RaiseKeyDownEvent(Key.PageDown.WithCtrl);
        yield return true;
        Assert.IsType<ServicesSession>(window.Active);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public void AJournalHasNoBrowseCommand() => Test(JournalSteps);

    private static IEnumerable<bool> JournalSteps(IApplication app, SmgrWindow window, Source source)
    {
        if (!OperatingSystem.IsLinux()) yield break;
        window.OpenJournal(ServiceScope.System, "example.service", false);
        foreach (var tick in UiScenario.Until(() => Shows(app, "journal test message"), "the journal row")) yield return tick;
        Assert.True(Shows(app, "F5 Load older"));
        Assert.False(Shows(app, "Browse"));
        var journal = window.Active;
        app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
        yield return true;
        Assert.Same(journal, window.Active);

        var rows = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        foreach (var tick in UiScenario.Until(() => rows.Count > 0, "the palette")) yield return tick;
        Assert.Contains(rows, row => row.Contains("Load older"));
        Assert.DoesNotContain(rows, row => row.Contains("Browse"));
    }

    [Fact]
    public void AProgramThatCannotRunIsReportedAndTheTabResumes() => Test(FailureSteps);

    private static IEnumerable<bool> FailureSteps(IApplication app, SmgrWindow window, Source source)
    {
        window.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => source.Reads >= 1, "the first read")) yield return tick;
        var view = window.Active!.View;
        string? error = null;
        window.ReportError = message => error = message;
        window.ReleaseTerminal = () => throw new NotSupportedException("unsupported test driver");
        int reads = source.Reads;

        Assert.Null(window.Authenticate!(new ProcessStartInfo("unused"), view));

        Assert.Equal("Could not run program: unsupported test driver", error);
        foreach (var tick in UiScenario.Until(() => source.Reads > reads, "a read after the return")) yield return tick;
        Assert.True(view.HasFocus);

        // Only the shown tab may have the terminal.
        error = null;
        window.OpenServices();
        Assert.Null(window.Authenticate!(new ProcessStartInfo("unused"), view));
        Assert.Null(error);
    }

    [Fact]
    public void AColumnThatCannotBeSavedIsSaidInTheList()
    {
        var folder = Directory.CreateTempSubdirectory("smgr-window-");
        try
        {
            string settings = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(settings, "[1]");
            // Windows has a Commit column.
            Test(UnsavedSteps, settings: settings, windows: true);
            Assert.Equal("[1]", File.ReadAllText(settings));
        }
        finally { folder.Delete(recursive: true); }
    }

    private static IEnumerable<bool> UnsavedSteps(IApplication app, SmgrWindow window, Source source)
    {
        window.OpenProcesses();
        var list = Assert.IsType<ProcessesView>(window.Active!.View);
        foreach (var tick in UiScenario.Until(() => list.Selected != null, "the first read")) yield return tick;
        ChooseCommand(app, "Columns");
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            ChooseCommand(app, "Commit");
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        foreach (var tick in UiScenario.Until(() => Shows(app, "Could not save the columns to the settings file. They apply until smgr closes."), "the message")) yield return tick;
    }

    // Chooses a command of the next menu by typing its name.
    private static void ChooseCommand(IApplication app, string name) =>
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char c in name) app.Keyboard.RaiseKeyDownEvent((Key)c);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
}
