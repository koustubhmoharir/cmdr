using System.Diagnostics;
using System.Globalization;
using Processes.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex.Tests;

// Sudo is never run: the reader is a plain /bin/sh, or a stand-in, and the password prompt is a stand-in. What the reader reads
// is this system as the current user, and the only process that is ended is one a test started itself.
public partial class ProcessesTabTests
{
    private sealed class SudoRig : IDisposable
    {
        public readonly string Folder = Directory.CreateTempSubdirectory("processes-sudo-").FullName;
        public readonly ListSource Source = new();
        public readonly List<string[]> Prompts = [];
        public readonly Process Child;
        public readonly ProcessInfo Info;
        public SudoMode Sudo = SudoMode.Ask;
        public int? PromptCode = 0;
        /// <summary>The reader asks for a password until the prompt has succeeded.</summary>
        public bool NeedsPassword;
        /// <summary>What the reader does instead of reading.</summary>
        public string? Failure;
        private int _commands;

        public SudoRig()
        {
            var start = new ProcessStartInfo("/bin/sleep") { WorkingDirectory = Folder };
            start.ArgumentList.Add("31.4159");
            Child = Process.Start(start)!;
            string stat = File.ReadAllText($"/proc/{Child.Id}/stat");
            long started = long.Parse(stat[(stat.LastIndexOf(')') + 2)..].Split(' ')[19], CultureInfo.InvariantCulture);
            // As the list has it without sudo when the system withholds values.
            Info = new ProcessInfo
            {
                Key = new ProcessKey("", Child.Id, started), ParentPid = Environment.ProcessId, Name = "sleep",
                Cpu = TimeSpan.Zero, Memory = 1024 * 1024,
            };
            Source.Processes = [Info];
            Source.Details = new ProcessDetails(null, null);
        }

        public int Commands => Volatile.Read(ref _commands);

        public int[] Readers() => File.Exists(Path.Combine(Folder, "pids"))
            ? File.ReadAllLines(Path.Combine(Folder, "pids")).Select(line => int.Parse(line, CultureInfo.InvariantCulture)).ToArray()
            : [];

        public ProcessStartInfo Command()
        {
            Interlocked.Increment(ref _commands);
            string script = Path.Combine(Folder, "reader.sh");
            string password = NeedsPassword
                ? "[ -e \"$1/password\" ] || { echo 'sudo: a password is required' >&2; exit 1; }\n" : "";
            File.WriteAllText(script, $"{password}{Failure}\necho $$ >> \"$1/pids\"\nexec /bin/sh -s\n");
            var start = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            start.ArgumentList.Add(script);
            start.ArgumentList.Add(Folder);
            return start;
        }

        public int? Prompt(ProcessStartInfo command)
        {
            Prompts.Add([command.FileName, .. command.ArgumentList]);
            if (PromptCode == 0) File.WriteAllText(Path.Combine(Folder, "password"), "");
            return PromptCode;
        }

        public void Dispose()
        {
            if (!Child.HasExited) Child.Kill();
            Child.WaitForExit(5000);
            Child.Dispose();
            Directory.Delete(Folder, recursive: true);
        }
    }

    private static void WithSudo(Action<SudoRig> arrange, Func<IApplication, Workspace, SudoRig, IEnumerable<bool>> steps)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var rig = new SudoRig();
        arrange(rig);
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(108, 30);
        using var workspace = new Workspace(app, [new TextEditorFactory()], Path.GetTempPath(), null)
        {
            ProcessSource = rig.Source,
            ProcessReaderCommand = rig.Command,
            Sudo = rig.Sudo,
            Authenticate = (start, _) => rig.Prompt(start),
        };
        UiScenario.Run(app, workspace, () => Opened(app, workspace, (a, w) => steps(a, w, rig)));
    }

    private static string Title(Workspace workspace) => Assert.IsType<ProcessesSession>(workspace.Active).Path;

    private static void Command(IApplication app, string name)
    {
        Choose(app, name);
        Press(app, Key.P.WithCtrl);
    }

    private static bool Running(int pid) => Directory.Exists($"/proc/{pid}")
        && !File.ReadAllText($"/proc/{pid}/stat").Contains(") Z ");

    // Every process of this system, so there are more than the one the normal source has.
    private static bool ShowsTheSystem(Workspace workspace) => List(workspace).Rows.Any(row => !row.Ended && row.Key.Pid == Environment.ProcessId);

    private static IEnumerable<bool> NextReads(SudoRig rig)
    {
        int reads = rig.Source.Reads;
        return UiScenario.Until(() => rig.Source.Reads >= reads + 2, "two more reads");
    }

    [Fact]
    public void AllIsShownWithSudoAndOnlyWhileTheTabIsShown() => WithSudo(_ => { }, Shown);

    private static IEnumerable<bool> Shown(IApplication app, Workspace workspace, SudoRig rig)
    {
        Assert.Equal("Processes", Title(workspace));
        Assert.Equal(0, rig.Commands);
        var session = workspace.Active;
        Choose(app, "Flat");
        Press(app, Key.V.WithAlt);
        Press(app, Key.Home);
        Command(app, "Show all with sudo");
        Assert.Equal("Processes [sudo]", Title(workspace));
        foreach (var tick in UiScenario.Until(() => ShowsTheSystem(workspace), "the list of the reader")) yield return tick;
        Assert.Equal(rig.Child.Id, List(workspace).Selected!.Key.Pid);
        Assert.Empty(rig.Prompts);
        int first = Assert.Single(rig.Readers());

        File.WriteAllText(Path.Combine(rig.Folder, "file.txt"), "text");
        Assert.True(workspace.Open(Path.Combine(rig.Folder, "file.txt")));
        foreach (var tick in UiScenario.Until(() => !Running(first), "the reader of the hidden tab to end")) yield return tick;
        for (int i = 0; i < 60; i++) yield return true;
        Assert.Single(rig.Readers());

        workspace.OpenProcesses();
        Assert.Same(session, workspace.Active);
        foreach (var tick in UiScenario.Until(() => rig.Readers().Length == 2, "another reader")) yield return tick;
        Assert.Equal("Processes [sudo]", Title(workspace));
        int second = rig.Readers()[1];

        Command(app, "Stop showing all with sudo");
        Assert.Equal("Processes", Title(workspace));
        foreach (var tick in UiScenario.Until(() => !Running(second) && !ShowsTheSystem(workspace)
            && List(workspace).Rows.Any(row => !row.Ended), "the normal list")) yield return tick;
        Assert.Equal(rig.Child.Id, List(workspace).Selected!.Key.Pid);

        Command(app, "Show all with sudo");
        foreach (var tick in UiScenario.Until(() => rig.Readers().Length == 3 && ShowsTheSystem(workspace), "the reader")) yield return tick;
        Command(app, "Sudo mode");
        foreach (var tick in Question(app, workspace, "Ask before using sudo", "Off")) yield return tick;
        Press(app, (Key)'o');
        foreach (var tick in Sees(app, "Sudo is off.")) yield return tick;
        Assert.Equal("Processes", Title(workspace));
        foreach (var tick in UiScenario.Until(() => !Running(rig.Readers()[2]), "the reader to end")) yield return tick;
    }

    [Fact]
    public void OffPreventsIt() => WithSudo(rig => rig.Sudo = SudoMode.Off, OffSteps);

    private static IEnumerable<bool> OffSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        Command(app, "Show all with sudo");
        foreach (var tick in Sees(app, "Sudo is off. Change the sudo setting first.")) yield return tick;
        Assert.Equal("Processes", Title(workspace));
        Assert.Equal(0, rig.Commands);
    }

    [Fact]
    public void APasswordIsAskedForInTheTerminalAndThenItReads() => WithSudo(rig => rig.NeedsPassword = true, PasswordSteps);

    private static IEnumerable<bool> PasswordSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        Command(app, "Show all with sudo");
        foreach (var tick in UiScenario.Until(() => ShowsTheSystem(workspace), "the list of the reader")) yield return tick;
        Assert.Equal(["/usr/bin/sudo", "-v"], Assert.Single(rig.Prompts));
        Assert.Equal("Processes [sudo]", Title(workspace));
        Assert.Equal(2, rig.Commands);

        // The password has run out when the tab is shown again.
        File.WriteAllText(Path.Combine(rig.Folder, "file.txt"), "text");
        Assert.True(workspace.Open(Path.Combine(rig.Folder, "file.txt")));
        File.Delete(Path.Combine(rig.Folder, "password"));
        workspace.OpenProcesses();
        foreach (var tick in UiScenario.Until(() => rig.Prompts.Count == 2 && rig.Readers().Length == 2, "another prompt")) yield return tick;
        Assert.Equal("Processes [sudo]", Title(workspace));
    }

    [Theory]
    [InlineData(1, "Cannot show all with sudo · Authentication cancelled or unavailable.")]
    [InlineData(null, "Cannot show all with sudo · Authentication unavailable.")]
    // The password was taken, and sudo still wants one: it is asked for once.
    [InlineData(0, "Cannot show all with sudo · The reader ended. sudo: a password is required")]
    public void WithoutAPasswordTheNormalListComesBack(int? code, string message)
    {
        WithSudo(rig =>
        {
            rig.PromptCode = code;
            if (code == 0) rig.Failure = "echo 'sudo: a password is required' >&2; exit 1";
            else rig.NeedsPassword = true;
        }, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace, SudoRig rig)
        {
            Command(app, "Show all with sudo");
            foreach (var tick in Sees(app, message)) yield return tick;
            Assert.Equal("Processes", Title(workspace));
            foreach (var tick in NextReads(rig)) yield return tick;
            yield return true;
            Assert.True(Shows(app, message));
            Assert.Single(rig.Prompts);
        }
    }

    [Fact]
    public void AFailedReaderGivesTheNormalListAndItsMessageStays() =>
        WithSudo(rig => rig.Failure = "echo boom >&2; exit 3", FailureSteps);

    private static IEnumerable<bool> FailureSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        Command(app, "Show all with sudo");
        foreach (var tick in Sees(app, "Cannot show all with sudo · The reader ended. boom")) yield return tick;
        Assert.Equal("Processes", Title(workspace));
        foreach (var tick in NextReads(rig)) yield return tick;
        yield return true;
        Assert.True(Shows(app, "Cannot show all with sudo · The reader ended. boom"));
        Assert.Empty(rig.Prompts);
        Assert.Equal(1, rig.Commands);
    }

    private const string Button = "Show all with sudo";

    private static ValueDialog Dialog(Workspace workspace) => Assert.IsType<ValueDialog>(DialogScope.Of(List(workspace))!.TopDialog);

    private static Button? Action(Workspace workspace) => Dialog(workspace).SubViews.OfType<Button>().SingleOrDefault();

    private static IEnumerable<bool> Details(IApplication app, Workspace workspace)
    {
        Press(app, Key.Enter);
        foreach (var tick in UiScenario.Until(() => Asks(workspace), "the details")) yield return tick;
        yield return true;
    }

    [Fact]
    public void DetailsOfferSudoForWhatIsWithheldAndShowIt() => WithSudo(rig => rig.NeedsPassword = true, ButtonSteps);

    private static IEnumerable<bool> ButtonSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        foreach (var tick in Details(app, workspace)) yield return tick;
        Assert.True(Shows(app, "withheld"));
        Assert.True(Shows(app, Button));
        // Nothing is asked for by itself.
        for (int i = 0; i < 20; i++) yield return true;
        Assert.Equal(0, rig.Commands);

        // By the keyboard: Tab reaches the button from the text.
        Press(app, Key.Tab);
        Assert.True(Action(workspace)!.HasFocus);
        Press(app, Key.Enter);
        foreach (var tick in Sees(app, "/bin/sleep 31.4159")) yield return tick;
        Assert.True(Shows(app, rig.Folder));
        Assert.True(Shows(app, "Open files ("));
        Assert.False(Shows(app, "withheld"));
        Assert.False(Shows(app, Button));
        Assert.True(Asks(workspace));
        Assert.Null(Action(workspace));
        Assert.Equal(["/usr/bin/sudo", "-v"], Assert.Single(rig.Prompts));
        // Only this process was read, and the reader has ended. The list is still the normal one.
        int reader = Assert.Single(rig.Readers());
        foreach (var tick in UiScenario.Until(() => !Running(reader), "the reader to end")) yield return tick;
        Assert.Equal("Processes", Title(workspace));
    }

    [Fact]
    public void WithoutAPasswordTheDetailsStay() => WithSudo(rig =>
    {
        rig.NeedsPassword = true;
        rig.PromptCode = 1;
    }, CancelledSteps);

    private static IEnumerable<bool> CancelledSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        const string message = "Cannot show all with sudo · Authentication cancelled or unavailable.";
        foreach (var tick in Details(app, workspace)) yield return tick;
        Action(workspace)!.InvokeCommand(Terminal.Gui.Input.Command.Accept);
        foreach (var tick in Sees(app, message)) yield return tick;
        Assert.True(Asks(workspace));
        Assert.True(Shows(app, "withheld"));
        Assert.True(Action(workspace)!.Enabled);
        Press(app, Key.Esc);
        foreach (var tick in UiScenario.Until(() => !Asks(workspace))) yield return tick;
        // And it is in the status line of the list.
        Assert.True(Shows(app, message));
    }

    [Fact]
    public void OffDisablesTheButtonAndSaysWhy() => WithSudo(rig => rig.Sudo = SudoMode.Off, DisabledSteps);

    private static IEnumerable<bool> DisabledSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        foreach (var tick in Details(app, workspace)) yield return tick;
        Assert.False(Action(workspace)!.Enabled);
        Assert.True(Shows(app, "Sudo is off"));
        Action(workspace)!.InvokeCommand(Terminal.Gui.Input.Command.Accept);
        for (int i = 0; i < 10; i++) yield return true;
        Assert.Equal(0, rig.Commands);
    }

    [Theory]
    [InlineData("nothing", false)]
    [InlineData("folder", true)]
    [InlineData("files", true)]
    [InlineData("program", true)]
    [InlineData("arguments", true)]
    [InlineData("exited", false)]
    public void TheButtonIsThereOnlyWhenSomethingIsWithheld(string missing, bool there)
    {
        WithSudo(rig =>
        {
            rig.Source.Processes =
            [
                rig.Info with
                {
                    Program = missing is "program" or "exited" ? null : "/bin/sleep",
                    Arguments = missing is "arguments" or "exited" ? null : ["sleep"],
                    Exited = missing == "exited",
                },
            ];
            rig.Source.Details = new ProcessDetails(missing == "folder" ? null : "/", missing == "files" ? null : []);
        }, Steps);

        IEnumerable<bool> Steps(IApplication app, Workspace workspace, SudoRig rig)
        {
            foreach (var tick in Details(app, workspace)) yield return tick;
            Assert.Equal(there, Action(workspace) != null);
        }
    }

    [Fact]
    public void WhileAllIsShownWithSudoItsReaderGivesTheDetails() => WithSudo(_ => { }, ReaderDetailsSteps);

    private static IEnumerable<bool> ReaderDetailsSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        Command(app, "Show all with sudo");
        foreach (var tick in UiScenario.Until(() => ShowsTheSystem(workspace), "the list of the reader")) yield return tick;
        Find(app, "31.4159");
        Assert.Equal(rig.Child.Id, List(workspace).Selected!.Key.Pid);
        foreach (var tick in Details(app, workspace)) yield return tick;
        Assert.True(Shows(app, "/bin/sleep 31.4159"));
        Assert.True(Shows(app, rig.Folder));
        Assert.Null(Action(workspace));
        Assert.Single(rig.Readers());
        Assert.Equal(1, rig.Commands);
    }

    [Fact]
    public void AProcessThatEndedMeanwhileIsSaidSo() => WithSudo(_ => { }, EndedSteps);

    private static IEnumerable<bool> EndedSteps(IApplication app, Workspace workspace, SudoRig rig)
    {
        foreach (var tick in Details(app, workspace)) yield return tick;
        rig.Child.Kill();
        rig.Child.WaitForExit(5000);
        Action(workspace)!.InvokeCommand(Terminal.Gui.Input.Command.Accept);
        foreach (var tick in Sees(app, $"The process {rig.Child.Id} has ended.")) yield return tick;
        Assert.True(Asks(workspace));
    }
}
