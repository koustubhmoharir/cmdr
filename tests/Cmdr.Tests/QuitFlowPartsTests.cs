using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using CmdrSession = Cmdr.Core.Session.Session;

namespace Cmdr.Tests;

/// <summary>
/// The parts of the quit flow that a hosted session calls one at a time: the question about running commands, and the carrying out of its
/// answer. The question is answered by a fake, so no dialog is shown; the waiting dialog runs its own loop and ends when the commands are gone.
/// The commands are real <c>sleep</c> processes, so the tests that start them run on Linux only.
/// </summary>
[Collection("Terminal GUI")]
public sealed class QuitFlowPartsTests
{
    private const int StopAndWait = 0;
    private const int ForceKill = 1;
    private const int Cancel = 2;

    [Fact]
    public void Ask_with_nothing_running_returns_null_and_shows_no_question()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var asked = new List<string>();
        var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => { }, Answer(asked, Cancel));

        Assert.Null(flow.AskAboutRunning());
        Assert.Empty(asked);
    }

    [Fact]
    public void Ask_names_the_file_when_the_session_is_hosted()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            var asked = new List<string>();
            var flow = new QuitFlow(app, temp.Session, "Open", () => true, () => { }, Answer(asked, Cancel), namedFile: "cmdr.json");

            Assert.Equal(QuitFlow.RunningChoice.Cancel, flow.AskAboutRunning());
            Assert.Equal(new[] { "cmdr.json: 1 command(s) are running or have leftover processes." }, asked);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Cancel_stops_nothing_and_finish_returns_false()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            var seen = new List<string>();
            var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => seen.Add("stopping"), Answer(new List<string>(), Cancel));

            QuitFlow.RunningChoice? choice = flow.AskAboutRunning();

            Assert.False(flow.FinishRunning(choice));
            Assert.Empty(seen);
            Assert.Equal(1, temp.Session.ActiveEntries.Count);
            Assert.Equal(ProcessState.Running, temp.Session.AllEntries.Single().Process.Snapshot.State);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Stop_and_wait_calls_onStopping_before_the_stop_and_waits_for_the_exit()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            CommandEntry command = temp.Session.AllEntries.Single();
            var seen = new List<ProcessState>();
            var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => seen.Add(command.Process.Snapshot.State), Answer(new List<string>(), StopAndWait));

            Assert.True(flow.FinishRunning(flow.AskAboutRunning()));

            // The command was still running when onStopping ran; the stop came after it.
            Assert.Equal(new[] { ProcessState.Running }, seen);
            Assert.Empty(temp.Session.ActiveEntries);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Force_kill_kills_and_waits_for_the_exit()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            var stops = new List<string>();
            var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => stops.Add("stopping"), Answer(new List<string>(), ForceKill));

            Assert.True(flow.FinishRunning(flow.AskAboutRunning()));

            Assert.Equal(new[] { "stopping" }, stops);
            Assert.Empty(temp.Session.ActiveEntries);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Finish_without_an_answer_asks_about_a_command_that_started_since()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            var asked = new List<string>();
            var stops = new List<string>();
            var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => stops.Add("stopping"), Answer(asked, Cancel));

            // The question found nothing; a command starts before the finish.
            Assert.Null(flow.AskAboutRunning());
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));

            Assert.False(flow.FinishRunning(null));
            Assert.Single(asked);
            Assert.Empty(stops);
            Assert.Equal(1, temp.Session.ActiveEntries.Count);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    [Fact]
    public void Run_with_nothing_running_stops_nothing_asks_nothing_and_quits()
    {
        using TempSession temp = TempSession.Sample();
        using IApplication app = Application.Create();
        app.Init("ansi");
        var asked = new List<string>();
        var stops = new List<string>();
        var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => stops.Add("stopping"), Answer(asked, Cancel));

        Assert.True(flow.Run());

        Assert.Empty(asked);
        Assert.Equal(new[] { "stopping" }, stops);
    }

    [Fact]
    public void Run_with_a_running_command_and_Cancel_returns_false_and_stops_nothing()
    {
        if (!OperatingSystem.IsLinux()) return;

        using TempSession temp = TempSession.Open(new GroupSpec { Name = "g", Items = { Sleeper("c") } });
        using IApplication app = Application.Create();
        app.Init("ansi");
        try
        {
            Assert.Null(temp.Session.Activate(temp.Session.AllEntries));
            var stops = new List<string>();
            var flow = new QuitFlow(app, temp.Session, "Quit", () => true, () => stops.Add("stopping"), Answer(new List<string>(), Cancel));

            Assert.False(flow.Run());

            Assert.Empty(stops);
            Assert.Equal(1, temp.Session.ActiveEntries.Count);
        }
        finally
        {
            EndAll(temp.Session);
        }
    }

    /// <summary>A question that records its message and answers with the button index.</summary>
    private static Func<string, string, string[], int?> Answer(List<string> asked, int button) =>
        (_, message, _) =>
        {
            asked.Add(message);
            return button;
        };

    private static CommandSpec Sleeper(string name) => new() { Name = name, Program = "sleep", Args = new List<string> { "30" } };

    /// <summary>Force-kills the session's commands and waits until they are gone (or ten seconds have passed).</summary>
    private static void EndAll(CmdrSession session)
    {
        session.ForceKillAll();
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (session.ActiveEntries.Count > 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }
    }
}
