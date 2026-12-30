using Cleanup.Core;
using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Tui;
using Processes.Core;
using Services.Core;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Smgr.Tests;

/// <summary>
/// The Clean up disk tab of smgr: its place among the tabs, when its check starts, the configuration beside the settings, quitting with unsaved
/// changes or a running deletion, and Enter, which opens termex. The checks run on a temporary system, so only the test's own folder is ever
/// deleted, and no settings folder, home or temporary folder of the user is read.
/// </summary>
[Collection("Terminal GUI")]
public sealed partial class CleanupTabTests
{
    private sealed class Source : IProcessSource
    {
        public ProcessSnapshot Read(bool everything, CancellationToken ct) => new(TimeSpan.FromSeconds(1), [], 4, 1L << 30, 4L << 30);
        public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct) => new(null, null);
    }

    private sealed class QuietServices : IServiceManager
    {
        public bool IsWindows => false;
        public Task<IReadOnlyList<ServiceInfo>> ListAsync(ServiceScope scope, CancellationToken ct) => Task.FromResult<IReadOnlyList<ServiceInfo>>([]);
        public Task<ServiceResult> RunAsync(ServiceScope scope, string unit, ServiceAction action, bool sudo, CancellationToken ct) =>
            throw new InvalidOperationException();
    }

    // The platform of the temporary system, as root would see it.
    private sealed class ElevatedPlatform(ICleanupPlatform inner) : ICleanupPlatform
    {
        public PlatformKind Kind => inner.Kind;
        public bool IsSupported => inner.IsSupported;
        public string HomeFolder => inner.HomeFolder;
        public string TempFolder => inner.TempFolder;
        public string UserToken => inner.UserToken;
        public bool RunsElevated => true;
        public int UncheckedProcesses => inner.UncheckedProcesses;
        public bool BelongsToCurrentUser(string path) => inner.BelongsToCurrentUser(path);
        public InUseAnswer InUse(string path) => inner.InUse(path);
        public bool IsProcessRunning(int processId) => inner.IsProcessRunning(processId);
        public string? DeviceOf(string path) => inner.DeviceOf(path);
        public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
            inner.Measure(path, onEntry, cancellation);
    }

    private sealed class Context
    {
        public required IApplication App { get; init; }
        public required SmgrWindow Window { get; init; }
        public required string Root { get; init; }

        // How many checks asked for their environment.
        public int Checks;

        public string Settings => Path.Combine(Root, "settings");
        public string Config => Path.Combine(Settings, CleanupConfig.FileName);
        public string Temp => Path.Combine(Root, "tmp");
        public CleanupSession Cleanup => Window.Sessions.OfType<CleanupSession>().Single();
        public void Press(Key key) => App.Keyboard.RaiseKeyDownEvent(key);
        public bool Shows(string text) => Enumerable.Range(0, App.Screen.Height).Any(row => UiScenario.Row(App, row).Contains(text));
    }

    private static void Test(Func<Context, IEnumerable<bool>> steps, bool elevated = false, string? config = null, Action<string>? arrange = null,
        Action<Context>? after = null)
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Directory.CreateTempSubdirectory("smgr-cleanup-").FullName;
        try
        {
            string home = Path.Combine(root, "home"), temp = Path.Combine(root, "tmp"), proc = Path.Combine(root, "proc");
            foreach (string folder in new[] { home, temp, proc }) Directory.CreateDirectory(folder);
            if (config != null)
            {
                Directory.CreateDirectory(Path.Combine(root, "settings"));
                File.WriteAllText(Path.Combine(root, "settings", CleanupConfig.FileName), config);
            }

            arrange?.Invoke(root);

            // The clock is a day ahead, so that the files the test makes are idle.
            Func<DateTime> clock = () => DateTime.UtcNow.AddDays(1);
            Context? context = null;
            using var app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(108, 30);
            using var window = new SmgrWindow(app, Path.Combine(root, "settings", "settings.json"))
            {
                Elevated = false, ProcessesAvailable = true, ProcessSource = new Source(), ProcessesOnWindows = false, ServiceManager = new QuietServices(),
                CleanupClock = clock,
                CleanupEnvironmentFor = path =>
                {
                    Interlocked.Increment(ref context!.Checks);
                    ICleanupPlatform platform = new LinuxCleanupPlatform(home, temp, proc);
                    return new CleanupEnvironment(elevated ? new ElevatedPlatform(platform) : platform, clock, null, root, path) { GitCeiling = root };
                },
            };
            context = new Context { App = app, Window = window, Root = root };
            UiScenario.Run(app, window, () => steps(context));
            after?.Invoke(context);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string Minimal => "{\n  \"$schema\": \"" + CleanupConfig.SchemaUri + "\",\n  \"version\": 1\n}\n";

    private static void Folder(Context c, string name)
    {
        string folder = Path.Combine(c.Temp, name);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "data"), new byte[100]);
    }

    private static IEnumerable<bool> Checked(Context c)
    {
        c.Window.OpenCleanup();
        return UiScenario.Until(() => c.Cleanup.State is ReadyState && c.Cleanup.Model.CheckedAtUtc != null, "the check to end");
    }

    // Opens the editor of the configuration and changes its first value.
    private static void Dirty(Context c)
    {
        c.Cleanup.Tab.HandleKey(Key.F4);
        IEditorSession editor = c.Cleanup.Editor.Session!;
        editor.View.NewKeyDownEvent(Key.CursorDown);
        editor.View.NewKeyDownEvent(Key.Enter);
        editor.View.NewKeyDownEvent(new Key('x'));
        editor.View.NewKeyDownEvent(Key.Enter);
        Assert.True(c.Cleanup.IsDirty);
    }

    [Fact]
    public void It_is_the_third_fixed_tab_and_its_check_starts_when_it_is_first_shown() => Test(OrderSteps);

    private static IEnumerable<bool> OrderSteps(Context c)
    {
        c.Window.OpenProcesses();
        yield return true;
        Assert.Equal(["Processes", "Services"], c.Window.Sessions.Take(2).Select(s => s.Path));
        Assert.IsType<CleanupSession>(c.Window.Sessions[2]);
        string tabs = UiScenario.Row(c.App, 0);
        Assert.True(tabs.IndexOf("Services", StringComparison.Ordinal) < tabs.IndexOf("Clean up disk", StringComparison.Ordinal));
        Assert.Equal(0, c.Checks);
        Assert.Null(c.Cleanup.Model.CheckedAtUtc);

        c.Press(Key.PageUp.WithCtrl);
        foreach (bool tick in UiScenario.Until(() => c.Cleanup.Model.CheckedAtUtc != null, "the check to end")) yield return tick;
        Assert.Same(c.Cleanup, c.Window.Active);
        Assert.Equal("Clean up disk — smgr", c.Window.Title);
        Assert.Equal(1, c.Checks);

        c.Press(Key.F4.WithCtrl);
        yield return true;
        Assert.Same(c.Cleanup, c.Window.Active);
        c.Window.Close(c.Cleanup);
        Assert.Equal(3, c.Window.Sessions.Count);
        c.Press(Key.PageDown.WithCtrl);
        Assert.Equal("Processes", c.Window.Active!.Path);
        c.Press(Key.PageUp.WithCtrl);
        Assert.Same(c.Cleanup, c.Window.Active);
        Assert.Equal(1, c.Checks);
    }

    [Fact]
    public void The_Alt_T_menu_lists_it() => Test(MenuSteps);

    private static IEnumerable<bool> MenuSteps(Context c)
    {
        c.Window.OpenServices();
        var rows = new List<string>();
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)));
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        c.Press(Key.T.WithAlt);
        foreach (bool tick in UiScenario.Until(() => rows.Count > 0, "the menu")) yield return tick;
        Assert.Contains(rows.Skip(1), row => row.Contains("Clean up disk", StringComparison.Ordinal));
    }

    [Fact]
    public void The_default_configuration_is_beside_the_settings_and_showing_the_tab_creates_nothing() => Test(DefaultSteps);

    private static IEnumerable<bool> DefaultSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Assert.Equal(c.Config, c.Cleanup.Path);
        Assert.False(Directory.Exists(c.Settings));
    }

    [Fact]
    public void A_configuration_named_on_the_command_line_is_the_one_of_the_tab() => Test(NamedSteps);

    private static IEnumerable<bool> NamedSteps(Context c)
    {
        string named = Path.Combine(c.Root, "my.json");
        File.WriteAllText(named, Minimal);
        c.Window.Open(FixedTab.Cleanup, named);
        yield return true;
        Assert.Same(c.Cleanup, c.Window.Active);
        Assert.Equal(named, c.Cleanup.Path);
    }

    [Fact]
    public void As_root_the_tab_says_that_it_does_not_clean_up() => Test(ElevatedSteps, elevated: true);

    private static IEnumerable<bool> ElevatedSteps(Context c)
    {
        Folder(c, "go-build1");
        c.Window.OpenCleanup();
        foreach (bool tick in UiScenario.Until(() => c.Cleanup.State is MessageState, "the refusal")) yield return tick;
        Assert.True(c.Shows("Cleanup does not run as root or as an administrator."));
        Assert.Equal(0, c.Cleanup.Model.ItemCount);
    }

    [Fact]
    public void Quit_with_unsaved_changes_asks_in_the_tab_row_order_and_Cancel_keeps_smgr_open_on_the_tab() => Test(CancelSteps, config: Minimal);

    private static IEnumerable<bool> CancelSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        yield return true;
        Assert.Contains("*", UiScenario.Row(c.App, 0));
        c.Window.OpenProcesses();
        yield return true;

        // The question as it is shown: Esc cancels it.
        var rows = new List<string>();
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView == c.Window) return true;
            rows.AddRange(Enumerable.Range(0, c.App.Screen.Height).Select(row => UiScenario.Row(c.App, row)));
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        c.Press(Key.Q.WithCtrl);
        yield return true;

        Assert.Contains(rows, row => row.Contains("Close document", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Contains("Save changes?", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Contains("Save", StringComparison.Ordinal) && row.Contains("Discard", StringComparison.Ordinal)
            && row.Contains("Cancel", StringComparison.Ordinal));
        Assert.False(c.Window.StopRequested);
        Assert.Same(c.Cleanup, c.Window.Active);
        Assert.True(c.Cleanup.IsDirty);
        Assert.Equal(Minimal, File.ReadAllText(c.Config));
    }

    [Fact]
    public void Quit_with_unsaved_changes_and_Discard_quits_and_leaves_the_file() => Test(DiscardSteps, config: Minimal);

    private static IEnumerable<bool> DiscardSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        c.Window.ClosePrompt = _ => 1;
        c.Window.Quit();
        Assert.True(c.Window.StopRequested);
        Assert.Equal(Minimal, File.ReadAllText(c.Config));
    }

    [Fact]
    public void Quit_with_unsaved_changes_and_Save_saves_and_quits() => Test(SaveSteps, config: Minimal);

    private static IEnumerable<bool> SaveSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        c.Window.ClosePrompt = _ => 0;
        c.Window.Quit();
        Assert.True(c.Window.StopRequested);
        Assert.NotEqual(Minimal, File.ReadAllText(c.Config));
    }

    [Fact]
    public void Ctrl_S_saves_the_configuration_that_is_edited() => Test(CtrlSSteps, config: Minimal);

    private static IEnumerable<bool> CtrlSSteps(Context c)
    {
        foreach (bool tick in Checked(c)) yield return tick;
        Dirty(c);
        c.Press(Key.S.WithCtrl);
        yield return true;
        Assert.False(c.Cleanup.IsDirty);
        Assert.NotEqual(Minimal, File.ReadAllText(c.Config));
        Assert.DoesNotContain("*", UiScenario.Row(c.App, 0));
    }

    [Fact]
    public void Quit_while_a_deletion_runs_asks_and_Cancel_keeps_smgr_and_Stop_ends_it_and_quits() => Test(DeletionSteps);

    private static IEnumerable<bool> DeletionSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        CleanupSession session = c.Cleanup;
        session.Ask = (owner, title, message, choices, chosen) => chosen(0);
        session.Tab.HandleKey(Key.Delete);
        Assert.True(session.IsDeleting);
        c.Window.OpenServices();

        var asked = new List<string[]>();
        session.AskNow = (title, message, choices) => { asked.Add(choices); return 1; };
        c.Window.Quit();
        Assert.False(c.Window.StopRequested);
        Assert.Same(session, c.Window.Active);
        Assert.Equal(["_Stop and quit", "_Cancel"], Assert.Single(asked));

        // The deletion may have ended while smgr stayed open, and then there is nothing to ask about.
        session.AskNow = (title, message, choices) => 0;
        c.Window.Quit();
        Assert.True(c.Window.StopRequested);
        Assert.False(session.IsDeleting);
    }

    // A termex of the test, which writes its folder and arguments to a file.
    private static string FakeTermex(Context c)
    {
        string bin = Path.Combine(c.Root, "bin");
        Directory.CreateDirectory(bin);
        string program = Path.Combine(bin, "termex");
        File.WriteAllText(program, "#!/bin/sh\n{ pwd; printf '%s\\n' \"$@\"; } > \"$(dirname \"$0\")/ran\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        c.Window.Termex = new TermexLauncher(null, bin, windows: false);
        c.Window.ReleaseTerminal = () => new Released();
        return Path.Combine(bin, "ran");
    }

    private sealed class Released : IDisposable
    {
        public void Dispose() { }
    }

    [Fact]
    public void Enter_hands_the_terminal_to_termex_on_the_folder_and_coming_back_does_not_check_again() => Test(EnterSteps);

    private static IEnumerable<bool> EnterSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        string ran = FakeTermex(c);
        DateTime? checkedAt = c.Cleanup.Model.CheckedAtUtc;

        // The row of the category, whose folder is the temporary folder.
        c.Press(Key.Enter);
        foreach (bool tick in UiScenario.Until(() => File.Exists(ran), "termex to run")) yield return tick;
        yield return true;

        Assert.Equal([c.Temp, c.Temp], File.ReadAllLines(ran));
        Assert.Same(c.Cleanup, c.Window.Active);
        Assert.Equal(checkedAt, c.Cleanup.Model.CheckedAtUtc);
        Assert.IsType<ReadyState>(c.Cleanup.State);
        Assert.Equal(1, c.Checks);
    }

    [Fact]
    public void Without_termex_Enter_says_so() => Test(NoTermexSteps);

    private static IEnumerable<bool> NoTermexSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        c.Window.Termex = new TermexLauncher(null, null, windows: false);
        c.Window.Authenticate = (_, _) => throw new InvalidOperationException("Nothing is run.");

        c.Press(Key.Enter);
        foreach (bool tick in UiScenario.Until(() => c.Cleanup.Message != null, "the message")) yield return tick;

        Assert.Equal("termex was not found, so the folder cannot be opened.", c.Cleanup.Message);
        Assert.True(c.Shows("termex was not found, so the folder cannot be opened."));
    }

    [Fact]
    public void Enter_on_a_folder_that_is_gone_says_so() => Test(GoneSteps);

    private static IEnumerable<bool> GoneSteps(Context c)
    {
        Folder(c, "go-build1");
        foreach (bool tick in Checked(c)) yield return tick;
        c.Window.Authenticate = (_, _) => throw new InvalidOperationException("Nothing is run.");
        Directory.Delete(c.Temp, recursive: true);

        c.Press(Key.Enter);
        foreach (bool tick in UiScenario.Until(() => c.Cleanup.Message != null, "the message")) yield return tick;

        Assert.Equal($"{c.Temp} is gone, so it cannot be opened.", c.Cleanup.Message);
    }
}
