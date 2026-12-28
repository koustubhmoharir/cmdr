using Processes.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessesEndingTests
{
    private static ProcessInfo[] Three() =>
        [Process(10, "alpha", memory: 30 * Mega), Process(11, "beta", memory: 20 * Mega), Process(12, "gamma")];

    private static void Press(IApplication app, params Key[] keys)
    {
        foreach (var key in keys) app.Keyboard.RaiseKeyDownEvent(key);
    }

    private static List<string> Requests(Processes.Tui.ProcessesView view)
    {
        var requests = new List<string>();
        view.EndRequested += (chosen, force) => requests.Add((force ? "force " : "") + string.Join(",", chosen.Select(row => row.Title)));
        return requests;
    }

    [Fact]
    public void SpaceMarksAndMovesDownAndEscClears() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Three()));
        Press(app, Key.Space, Key.Space);
        Assert.Equal("gamma", view.Selected!.Title);
        Assert.Equal([10, 11], view.Marked.Select(key => key.Pid).Order());
        Assert.Contains("2 marked · 3 processes", Screen.Row(app, 18));
        Assert.Equal('*', Screen.Row(app, 2)[1]);
        Assert.Equal(' ', Screen.Row(app, 4)[1]);
        // The name is on a block of its own colour.
        Assert.NotEqual(Screen.At(app, 4, 4).Background, Screen.At(app, 4, 2).Background);
        Assert.NotEqual(Screen.At(app, 60, 2).Background, Screen.At(app, 4, 2).Background);

        Press(app, Key.Home, Key.Space);
        Assert.Equal([11], view.Marked.Select(key => key.Pid));
        Press(app, Key.Esc);
        Assert.Empty(view.Marked);
        Assert.DoesNotContain("marked", Screen.Row(app, 18));
    });

    [Fact]
    public void EscClosesTheFindBeforeItClearsTheMarksAndSpaceInTheFieldIsText() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Three()));
        var requests = Requests(view);
        Press(app, Key.Space);
        Screen.Type(view, app, "a");
        Press(app, Key.Space);
        Assert.Equal("a ", view.FindBox.Text);
        // These edit the text of the field.
        Press(app, Key.Delete, Key.Delete.WithShift);
        Assert.Empty(requests);
        Assert.Single(view.Marked);
        Press(app, Key.Enter, Key.Esc);
        Assert.False(view.FindVisible);
        Assert.Single(view.Marked);
        Press(app, Key.Esc);
        Assert.Empty(view.Marked);
    });

    [Fact]
    public void DelAsksForTheMarkedOnesElseTheCurrentOne() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Three()));
        var requests = Requests(view);
        Press(app, Key.CursorDown, Key.Delete, Key.Delete.WithShift);
        Press(app, Key.Home, Key.Space, Key.CursorDown, Key.Space, Key.Home, Key.CursorDown, Key.Delete);
        Assert.Equal(["beta", "force beta", "alpha,gamma"], requests);

        // With the find open and the list focused, Del still ends.
        Press(app, Key.Esc);
        Screen.Type(view, app, "beta");
        Press(app, Key.Enter, Key.Delete);
        Assert.Equal("beta", requests[^1]);
        Assert.Equal("beta", view.FindBox.Text);
    });

    [Fact]
    public void AnAppLineMarksItsFirstProcessAndEndedOnesLoseTheMark() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "server", memory: 50 * Mega), Process(11, "worker", parent: 10)));
        var requests = Requests(view);
        Press(app, Key.Space);
        Assert.Equal([10], view.Marked.Select(key => key.Pid));
        view.Update(Snapshot(2, Process(11, "worker")));
        Assert.Empty(view.Marked);
        Press(app, Key.Home);
        int ended = view.Lines.ToList().FindIndex(line => line.Process.Ended);
        for (int i = 0; i < ended; i++) Press(app, Key.CursorDown);
        Press(app, Key.Space);
        Assert.Empty(view.Marked);
        Press(app, Key.CursorUp, Key.Delete);
        Assert.Empty(requests);
        Assert.Contains("The process 10 has ended.", Screen.Row(app, 18));
    });

    [Fact]
    public void TheMenuAndThePaletteEndAndMark() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Three()));
        var requests = Requests(view);
        var commands = view.ItemCommands();
        Assert.Equal([("End…", "Del"), ("Force to end…", "⇧Del"), ("Mark", "Space")],
            commands.Where(command => command.KeyText is "Del" or "⇧Del" or "Space").Select(command => (command.Name, command.KeyText)));
        commands.Single(command => command.Name == "End…").Execute!();
        commands.Single(command => command.Name == "Force to end…").Execute!();
        commands.Single(command => command.Name == "Mark").Execute!();
        Assert.Equal(["alpha", "force alpha"], requests);
        Assert.Equal([10], view.Marked.Select(key => key.Pid));
        Assert.Equal("beta", view.Selected!.Title);
        view.ItemCommands().Single(command => command.Name == "End…").Execute!();
        Assert.Equal("alpha", requests[^1]);
        Assert.Contains(view.Commands(), command => command is { Name: "End…", Section: "Item" });
    });

    [Fact]
    public void TheHintOfDelFollowsDetails() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Three()));
        Assert.Contains("Enter Details  Del End  ^F Find", Screen.Row(app, 19));
    });
}
