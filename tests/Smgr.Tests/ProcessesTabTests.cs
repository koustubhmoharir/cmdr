using System.Diagnostics;
using Processes.Core;
using Processes.Tui;
using Services.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Smgr.Tests;

[Collection("Terminal GUI")]
public partial class ProcessesTabTests
{
    private sealed class FakeSource(string program) : IProcessSource
    {
        private int _running, _most, _reads, _everything;
        public readonly ManualResetEventSlim Gate = new(true);
        public volatile bool Fail, Ended;
        public int Reads => Volatile.Read(ref _reads);
        public int Everything => Volatile.Read(ref _everything);
        public int Most => Volatile.Read(ref _most);

        public ProcessSnapshot Read(bool everything, CancellationToken ct)
        {
            int running = Interlocked.Increment(ref _running);
            try
            {
                if (running > Most) Volatile.Write(ref _most, running);
                if (everything) Interlocked.Increment(ref _everything);
                int read = Interlocked.Increment(ref _reads);
                if (!Gate.Wait(TimeSpan.FromSeconds(10), CancellationToken.None)) throw new TimeoutException();
                if (Fail) throw new IOException("no access");
                var info = new ProcessInfo
                {
                    Key = new ProcessKey("", 4321, 1), ParentPid = 0, Name = "example", Arguments = ["example", "--serve"], Program = program,
                    Cpu = TimeSpan.Zero, Memory = 1024 * 1024,
                };
                return new ProcessSnapshot(TimeSpan.FromSeconds(read), [info], 4, 1L << 30, 4L << 30);
            }
            finally { Interlocked.Decrement(ref _running); }
        }

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => Ended ? null : new("/srv/example", ["/dev/null"]);
    }

    // Services that list nothing, for a test that leaves the tab.
    private sealed class QuietServices : IServiceManager
    {
        public bool IsWindows => false;
        public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) => Task.FromResult<IReadOnlyList<ServiceInfo>>([]);
        public Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct) =>
            throw new InvalidOperationException();
    }

    private static void Test(Func<IApplication, SmgrWindow, FakeSource, string, IEnumerable<bool>> steps)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("processes-tab-");
        try
        {
            var source = new FakeSource(Path.Combine(folder.FullName, "example"));
            using var app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(108, 30);
            using var workspace = new SmgrWindow(app, null) { Elevated = false, ProcessSource = source, ServiceManager = new QuietServices() };
            try { UiScenario.Run(app, workspace, () => steps(app, workspace, source, folder.FullName)); }
            finally { source.Gate.Set(); }
        }
        finally { folder.Delete(recursive: true); }
    }

    private static bool Shows(IApplication app, string text) =>
        Enumerable.Range(0, app.Screen.Height).Any(row => UiScenario.Row(app, row).Contains(text));

    private static ProcessesView List(SmgrWindow workspace) => Assert.IsType<ProcessesView>(Assert.IsType<ProcessesSession>(workspace.Active).View);

    // Chooses a command of the next menu by typing its name.
    private static void Choose(IApplication app, string name) =>
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog) return true;
            foreach (char c in name) app.Keyboard.RaiseKeyDownEvent((Key)c);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });

    // The rows of the next menu, without its frame, and then closes it.
    private static void ReadMenu(IApplication app, List<string> rows) =>
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog menu) return true;
            app.LayoutAndDraw();
            var frame = menu.FrameToScreen();
            for (int row = frame.Top; row < frame.Bottom; row++)
                rows.Add(UiScenario.Row(app, row).Substring(frame.Left, frame.Width).Trim(' ', '│', '┃', '║'));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });

    [Fact]
    public void TheMenuSelectsTheOneTab() => Test(Steps);

    private static IEnumerable<bool> Steps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenServices();
        Choose(app, "Processes");
        app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
        var session = Assert.IsType<ProcessesSession>(workspace.Active);
        Assert.Equal("Processes", session.Path);
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null, "the first read")) yield return tick;
        Assert.True(Shows(app, "example --serve"));
        workspace.OpenProcesses();
        Assert.Same(session, workspace.Active);
        Assert.Equal(2, workspace.Sessions.Count);

        var rows = new List<string>();
        ReadMenu(app, rows);
        app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt);
        // The tab is listed once, and no command would open it.
        Assert.Contains("● Processes", rows);
        Assert.DoesNotContain("Processes", rows);
    }

    [Fact]
    public void ItReadsOnlyWhileShownAndTwiceSoon() => Test(ShownSteps);

    private static IEnumerable<bool> ShownSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => source.Reads >= 2, "the second read")) yield return tick;
        workspace.OpenServices();
        Assert.IsType<ServicesSession>(workspace.Active);
        yield return true;
        int reads = source.Reads;
        // Longer than any interval: a read that was still planned would have started.
        for (int i = 0; i < 120; i++) yield return true;
        Assert.Equal(reads, source.Reads);
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => source.Reads > reads, "a read after the return")) yield return tick;
    }

    [Fact]
    public void AFailedReadKeepsTheListUntilTheNextGoodOne() => Test(StaleSteps);

    private static IEnumerable<bool> StaleSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null)) yield return tick;
        source.Fail = true;
        app.Keyboard.RaiseKeyDownEvent(Key.F5);
        foreach (var tick in UiScenario.Until(() => Shows(app, "Process list stale · no access"), "the warning")) yield return tick;
        Assert.NotNull(list.Selected);
        Assert.True(source.Everything >= 1);
        source.Fail = false;
        app.Keyboard.RaiseKeyDownEvent(Key.F5);
        foreach (var tick in UiScenario.Until(() => !Shows(app, "Process list stale"), "the recovery")) yield return tick;
    }

    [Fact]
    public void ThereAreNeverTwoReadsAtOnce() => Test(OneAtATimeSteps);

    private static IEnumerable<bool> OneAtATimeSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        source.Gate.Reset();
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => source.Reads == 1)) yield return tick;
        app.Keyboard.RaiseKeyDownEvent(Key.F5);
        app.Keyboard.RaiseKeyDownEvent(Key.F5);
        // Leaving and coming back cancels the read, which still runs.
        workspace.OpenServices();
        Assert.IsType<ServicesSession>(workspace.Active);
        workspace.OpenProcesses();
        app.Keyboard.RaiseKeyDownEvent(Key.F5);
        for (int i = 0; i < 20; i++) yield return true;
        Assert.Equal(1, source.Reads);
        source.Gate.Set();
        foreach (var tick in UiScenario.Until(() => source.Everything >= 1 && List(workspace).Selected != null, "the queued read")) yield return tick;
        Assert.Equal(1, source.Most);
    }

    [Fact]
    public void EnterShowsTheDetailsInTheTab() => Test(DetailsSteps);

    private static IEnumerable<bool> DetailsSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null)) yield return tick;
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the details")) yield return tick;
        yield return true;
        Assert.True(Shows(app, "/srv/example"));
        Assert.True(Shows(app, "Open files (1)"));
        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog != true)) yield return tick;
        source.Ended = true;
        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        foreach (var tick in UiScenario.Until(() => Shows(app, "The process 4321 has ended."), "the message")) yield return tick;
        Assert.False(DialogScope.Of(list)!.HasOpenDialog);
    }

    [Fact]
    public void TheProgramFolderIsCopied() => Test(FolderSteps);

    private static IEnumerable<bool> FolderSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null)) yield return tick;
        Assert.False(Shows(app, $"Copied {folder}"));
        Choose(app, "Copy program folder");
        app.Keyboard.RaiseKeyDownEvent(Key.F10);
        foreach (var tick in UiScenario.Until(() => Shows(app, $"Copied {folder}"), "the copy")) yield return tick;
    }

    [Fact]
    public void TheProgramFolderOpensInTermex() => Test(OpenFolderSteps);

    private static IEnumerable<bool> OpenFolderSteps(IApplication app, SmgrWindow workspace, FakeSource source, string folder)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null)) yield return tick;
        string termex = Path.Combine(folder, "termex");
        File.WriteAllText(termex, "");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(termex, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        workspace.Termex = new TermexLauncher(null, folder, windows: false);
        var started = new List<ProcessStartInfo>();
        workspace.Authenticate = (start, view) =>
        {
            Assert.Same(list, view);
            started.Add(start);
            return 0;
        };

        Choose(app, "Open program folder");
        app.Keyboard.RaiseKeyDownEvent(Key.F10);
        foreach (var tick in UiScenario.Until(() => started.Count == 1, "termex")) yield return tick;

        Assert.Equal(termex, started[0].FileName);
        Assert.Equal([folder], started[0].ArgumentList);
        Assert.Equal(folder, started[0].WorkingDirectory);

        workspace.Termex = new TermexLauncher(null, null, windows: false);
        Choose(app, "Open program folder");
        app.Keyboard.RaiseKeyDownEvent(Key.F10);
        foreach (var tick in UiScenario.Until(() => Shows(app, "termex was not found, so the folder cannot be opened."), "the message")) yield return tick;
        Assert.Single(started);
    }
}
