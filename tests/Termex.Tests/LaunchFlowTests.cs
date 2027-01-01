using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex.Tests;

// What ForegroundActions asks and does for a program beside termex, with a stand-in for the launcher.
public class LaunchFlowTests
{
    private sealed class Rig
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required ForegroundActions Actions { get; init; }
        public required string Folder { get; init; }
        public required BrowserView Browser { get; init; }
        public List<string> Errors { get; } = [];
        public List<string> Questions { get; } = [];
        public int Handoffs { get; set; }

        public DialogScope Scope => DialogScope.Of(Browser)!;

        public void Request(TerminalAction action, string? file = null) => Actions.Request(action, Folder, Browser, file);

        public TextField Field => Descendants(Scope.TopDialog!).OfType<TextField>().Single();

        public void Press(Key key) => App.Keyboard.RaiseKeyDownEvent(key);

        private static IEnumerable<View> Descendants(View view) => view.SubViews.SelectMany(child => new[] { child }.Concat(Descendants(child)));
    }

    // The terminal cannot be released by the test driver, so a handoff ends in an error that counts it.
    private static void Run(FakeTerminal fake, Func<Rig, IEnumerable<bool>> steps)
    {
        string folder = Path.Combine(Path.GetTempPath(), $"termex-launch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "go.sh"), "");
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(80, 25);
            using var workspace = new Workspace(app, [new TextEditorFactory()], folder, null);
            Rig? rig = null;
            var actions = new ForegroundActions(app, workspace)
            {
                Host = fake.Host(),
                ReportError = message => rig!.Errors.Add(message),
                ConfirmShell = (detail, answered) =>
                {
                    rig!.Questions.Add(detail);
                    answered(true);
                },
                ReleaseTerminal = () =>
                {
                    rig!.Handoffs++;
                    throw new NotSupportedException("unsupported test driver");
                },
            };
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                workspace.Browse();
                rig = new Rig { App = app, Workspace = workspace, Actions = actions, Folder = folder, Browser = workspace.Browsers[0] };
                yield return true;
                foreach (bool tick in steps(rig)) yield return tick;
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Open_shell_beside_termex_asks_nothing() => Run(new FakeTerminal().InZellij(), Steps);

    private static IEnumerable<bool> Steps(Rig rig)
    {
        var fake = rig.Actions.Host;
        rig.Request(TerminalAction.OpenShell);
        Assert.False(rig.Scope.HasOpenDialog);
        foreach (bool tick in UiScenario.Until(() => !rig.Actions.Launching, "The launch")) yield return tick;
        Assert.Empty(rig.Questions);
        Assert.Empty(rig.Errors);
        Assert.Equal(0, rig.Handoffs);
        Assert.Equal(LaunchTarget.Zellij, fake.Target());
    }

    [Fact]
    public void A_second_request_while_a_launcher_is_under_way_is_ignored()
    {
        using var release = new ManualResetEventSlim();
        var fake = new FakeTerminal().InZellij();
        var answer = fake.Answer;
        fake.Answer = start =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return answer(start);
        };
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Request(TerminalAction.OpenShell);
            rig.Request(TerminalAction.OpenShell);
            rig.Request(TerminalAction.RunCommand);
            Assert.False(rig.Scope.HasOpenDialog);
            release.Set();
            foreach (bool tick in UiScenario.Until(() => !rig.Actions.Launching, "The launch")) yield return tick;
            Assert.Equal(["new-pane", "focus-pane-id"], fake.Starts.Select(start => start.ArgumentList[1]));
        }
    }

    [Fact]
    public void The_run_field_starts_with_the_file_selected_and_the_command_goes_to_the_launcher()
    {
        var fake = new FakeTerminal().InZellij();
        fake.Variables["SHELL"] = "/bin/bash";
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Request(TerminalAction.RunCommand, Path.Combine(rig.Folder, "go.sh"));
            Assert.Equal("Run command (bash)", rig.Scope.TopDialog!.Title);
            Assert.Equal("./go.sh", rig.Field.Text);
            Assert.Equal("./go.sh", rig.Field.SelectedText);
            rig.Press(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => !rig.Scope.HasOpenDialog && !rig.Actions.Launching, "The launch")) yield return tick;
            Assert.Equal("./go.sh", fake.Starts.Single(start => start.ArgumentList[1] == "write-chars").ArgumentList[^1]);

            // Typing replaces what the field started with.
            fake.Starts.Clear();
            rig.Request(TerminalAction.RunCommand, Path.Combine(rig.Folder, "go.sh"));
            rig.Press(Key.X);
            Assert.Equal("x", rig.Field.Text);
            rig.Press(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => !rig.Scope.HasOpenDialog && !rig.Actions.Launching, "The launch")) yield return tick;
            Assert.Equal("x", fake.Starts.Single(start => start.ArgumentList[1] == "write-chars").ArgumentList[^1]);
            Assert.Equal(0, rig.Handoffs);
        }
    }

    [Theory]
    [InlineData("start")]
    [InlineData("exit")]
    public void A_launcher_that_opens_nothing_falls_back_to_this_terminal(string how)
    {
        var fake = new FakeTerminal().InZellij();
        fake.Answer = _ => how == "start" ? FakeTerminal.CannotStart() : new LauncherResult(true, 1);
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Request(TerminalAction.OpenShell);
            foreach (bool tick in UiScenario.Until(() => rig.Handoffs == 1, "The handoff")) yield return tick;
            Assert.Single(rig.Questions);

            rig.Request(TerminalAction.RunCommand, Path.Combine(rig.Folder, "go.sh"));
            rig.Press(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => rig.Handoffs == 2, "The handoff")) yield return tick;
            Assert.Single(rig.Questions);
        }
    }

    [Theory]
    [InlineData("zellij")]
    [InlineData("Windows Terminal")]
    public void The_question_of_a_fallback_says_why_the_launcher_opened_nothing(string surroundings)
    {
        var fake = surroundings == "zellij" ? new FakeTerminal().InZellij() : new FakeTerminal { Windows = true };
        if (surroundings != "zellij") fake.Variables["WT_SESSION"] = "1";
        fake.Answer = _ => new LauncherResult(true, 1, "", "no window\n");
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Request(TerminalAction.OpenShell);
            foreach (bool tick in UiScenario.Until(() => rig.Handoffs == 1, "The handoff")) yield return tick;

            string kind = surroundings == "zellij" ? "No new pane" : "No new tab";
            string question = Assert.Single(rig.Questions);
            Assert.StartsWith($"{kind}: ", question, StringComparison.Ordinal);
            string[] lines = question.Split('\n');
            Assert.Equal($"{kind}: {(surroundings == "zellij" ? "zellij" : "wt.exe")} exited with code 1: no window", lines[0]);
            Assert.StartsWith("Working directory: ", lines[1], StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("new-pane")]
    [InlineData("write-chars")]
    public void A_launcher_that_may_have_opened_something_shows_an_error_and_runs_nothing_else(string step)
    {
        var fake = new FakeTerminal().InZellij();
        var answer = fake.Answer;
        fake.Answer = start => start.ArgumentList[1] == step ? new LauncherResult(false, 0) : answer(start);
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Request(TerminalAction.RunCommand, Path.Combine(rig.Folder, "go.sh"));
            rig.Press(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => rig.Errors.Count == 1, "The error")) yield return tick;
            Assert.Contains("zellij", rig.Errors[0]);
            Assert.Equal(0, rig.Handoffs);
        }
    }

    [Fact]
    public void A_missing_folder_is_reported_and_nothing_is_started()
    {
        var fake = new FakeTerminal().InZellij();
        Run(fake, Body);

        IEnumerable<bool> Body(Rig rig)
        {
            rig.Actions.Request(TerminalAction.OpenShell, Path.Combine(rig.Folder, "gone"), rig.Browser);
            Assert.StartsWith("Directory does not exist", Assert.Single(rig.Errors));
            Assert.Empty(fake.Starts);
            yield break;
        }
    }
}
