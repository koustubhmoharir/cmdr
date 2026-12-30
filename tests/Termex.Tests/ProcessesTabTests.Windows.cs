using Processes.Core;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

// The tab as Windows shows it, on any system: the source stands in, and the workspace says that its processes are those of Windows.
public partial class ProcessesTabTests
{
    private sealed class WindowsSource : IProcessSource
    {
        public ProcessSnapshot Read(bool everything, CancellationToken ct)
        {
            var info = new ProcessInfo
            {
                Key = new ProcessKey("", 4321, 1), ParentPid = 0, Name = "example.exe", CommandLine = "\"C:\\Apps\\example.exe\"  --serve",
                Arguments = [@"C:\Apps\example.exe", "--serve"], Program = @"C:\Apps\example.exe", Cpu = TimeSpan.Zero,
                Memory = 1024 * 1024, Commit = 2 * 1024 * 1024, Handles = 12, Threads = 3, Read = 0, Written = 0, Disk = 0,
            };
            return new ProcessSnapshot(TimeSpan.FromSeconds(1), [info], 4, 1L << 30, 4L << 30)
            {
                DiskIsAllIo = true,
                System = new SystemFigures { CommitUsed = 2L << 30, CommitLimit = 6L << 30 },
            };
        }

        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => new(null, null) { FilesUnsupported = true };
    }

    private static void TestWindows(Func<IApplication, Workspace, IEnumerable<bool>> steps, RecentFiles? recent = null)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 60);
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), recent)
        {
            ProcessSource = new WindowsSource(), ProcessesOnWindows = true,
        };
        UiScenario.Run(app, workspace, () => steps(app, workspace));
    }

    [Fact]
    public void OnWindowsNothingIsEndedAndSudoIsNotOffered() => TestWindows(OnWindowsSteps);

    private static IEnumerable<bool> OnWindowsSteps(IApplication app, Workspace workspace)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null, "the first read")) yield return tick;
        Assert.True(Shows(app, "Committed 2.0 of 6 GB"));
        Assert.True(Shows(app, "I/O"));

        const string refusal = "Ending processes on Windows is not there yet.";
        foreach (var key in new[] { Key.Delete, Key.Delete.WithShift })
        {
            list.Status("");
            app.Keyboard.RaiseKeyDownEvent(key);
            yield return true;
            Assert.True(Shows(app, refusal));
            Assert.NotEqual(true, DialogScope.Of(list)?.HasOpenDialog);
        }

        list.Status("");
        Choose(app, "End…");
        app.Keyboard.RaiseKeyDownEvent(Key.F10);
        foreach (var tick in UiScenario.Until(() => Shows(app, refusal), "the refusal of the menu")) yield return tick;

        var rows = new List<string>();
        ReadMenu(app, rows);
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        yield return true;
        Assert.Contains(rows, row => row.StartsWith("System details…", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, row => row.Contains("sudo", StringComparison.OrdinalIgnoreCase));

        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the details")) yield return tick;
        yield return true;
        Assert.True(Shows(app, "Open files      not read on Windows"));
        Assert.False(Shows(app, "sudo"));
        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog != true)) yield return tick;

        Choose(app, "System details");
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog == true, "the system details")) yield return tick;
        yield return true;
        Assert.True(Shows(app, "Free to commit"));
        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        foreach (var tick in UiScenario.Until(() => DialogScope.Of(list)?.HasOpenDialog != true)) yield return tick;
    }

    [Fact]
    public void AChosenColumnIsRememberedByTheNextWorkspace()
    {
        var folder = Directory.CreateTempSubdirectory("processes-columns-");
        try
        {
            var recent = RecentFiles.Load(Path.Combine(folder.FullName, "recent.json"));
            TestWindows(TurnOffSteps, recent);
            Assert.Contains("\"commit\": false", File.ReadAllText(Path.Combine(folder.FullName, "settings.json")));
            TestWindows(RememberedSteps, recent);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static IEnumerable<bool> TurnOffSteps(IApplication app, Workspace workspace)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null, "the first read")) yield return tick;
        Assert.True(Shows(app, "Commit  "));
        // The palette, and then the menu of the columns that it opens.
        Choose(app, "Columns");
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            Choose(app, "Commit");
            return false;
        });
        app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
        foreach (var tick in UiScenario.Until(() => !Shows(app, "Commit  "), "the column to go")) yield return tick;
    }

    private static IEnumerable<bool> RememberedSteps(IApplication app, Workspace workspace)
    {
        workspace.OpenProcesses();
        var list = List(workspace);
        foreach (var tick in UiScenario.Until(() => list.Selected != null, "the first read")) yield return tick;
        yield return true;
        Assert.False(Shows(app, "Commit  "));
        Assert.True(Shows(app, "I/O"));
    }
}
