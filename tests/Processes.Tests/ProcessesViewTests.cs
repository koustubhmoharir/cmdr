using Processes.Core;
using Shared.Tui;
using Terminal.Gui.Input;
using static Processes.Tests.Sample;

namespace Processes.Tests;

public class ProcessesViewTests
{
    // A server with two workers, one of which has a child, and a single process. Memory orders them while no CPU is used.
    private static ProcessInfo[] Family() =>
    [
        Process(10, "server", memory: 50 * Mega),
        Process(11, "worker", parent: 10, memory: 40 * Mega),
        Process(12, "helper", parent: 11, memory: 30 * Mega),
        Process(20, "single", memory: 20 * Mega),
    ];

    private static string Shown(Processes.Tui.ProcessesView view) =>
        string.Join(",", view.Lines.Select(line => new string('.', line.Depth) + line.Process.Title));

    private static void Press(Terminal.Gui.App.IApplication app, params Key[] keys)
    {
        foreach (var key in keys) app.Keyboard.RaiseKeyDownEvent(key);
    }

    [Fact]
    public void LeftAndRightExpandCollapseAndMove() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        Assert.Equal("server,single", Shown(view));
        Press(app, Key.CursorRight);
        Assert.Equal("server,.server,.worker,.helper,single", Shown(view));
        Press(app, Key.CursorRight);
        Assert.Equal(1, view.SelectedLine!.Depth);
        Press(app, Key.CursorLeft);
        Assert.True(view.SelectedLine!.IsApp);
        Press(app, Key.CursorLeft);
        Assert.Equal("server,single", Shown(view));

        view.SetView(ProcessView.Tree);
        Assert.Equal("server,.worker,..helper,single", Shown(view));
        Press(app, Key.Home, Key.CursorRight, Key.CursorRight);
        Assert.Equal("helper", view.Selected!.Title);
        Press(app, Key.CursorLeft);
        Assert.Equal("worker", view.Selected!.Title);
        Press(app, Key.CursorLeft);
        Assert.Equal("server,.worker,single", Shown(view));
        Press(app, Key.CursorLeft);
        Assert.Equal("server", view.Selected!.Title);
    });

    [Fact]
    public void AltZeroCollapsesAllAndExpandsAll() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        view.SetView(ProcessView.Tree);
        Press(app, Key.End, Key.CursorUp);
        Assert.Equal("helper", view.Selected!.Title);
        Press(app, Key.D0.WithAlt);
        Assert.Equal("server,single", Shown(view));
        Assert.Equal("server", view.Selected!.Title);
        Press(app, Key.D0.WithAlt);
        Assert.Equal("server,.worker,..helper,single", Shown(view));

        // Apps are collapsed to begin with, so the first press expands them.
        view.SetView(ProcessView.Apps);
        Assert.Equal("server,single", Shown(view));
        Press(app, Key.D0.WithAlt);
        Assert.Equal("server,.server,.worker,.helper,single", Shown(view));
        Press(app, Key.D0.WithAlt);
        Assert.Equal("server,single", Shown(view));
    });

    [Fact]
    public void TheOrderHoldsAfterAKeyAndIsSortedAgainLater() => Screen.Run(100, 20, (app, view, clock) =>
    {
        ProcessSnapshot At(double at, double a, double b) =>
            Snapshot(at, Process(10, "alpha", cpu: a), Process(11, "beta", cpu: b));
        view.Update(At(1, 0, 0));
        view.Update(At(2, 1, 0));
        Assert.Equal("alpha,beta", Shown(view));
        Press(app, Key.CursorDown);
        Assert.Equal("beta", view.Selected!.Title);
        clock.Advance(2);
        view.Update(At(3, 1, 2));
        Assert.Equal("alpha,beta", Shown(view));
        clock.Advance(2);
        view.Update(At(4, 1, 3));
        Assert.Equal("beta,alpha", Shown(view));
        Assert.Equal("beta", view.Selected!.Title);

        // F5 sorts anew at once, also for the read that follows.
        Press(app, Key.CursorDown);
        Press(app, Key.F5);
        view.Update(At(5, 3, 3));
        Assert.Equal("alpha,beta", Shown(view));
    });

    [Fact]
    public void ANewOrderDoesNotScrollTheListAfterTheCursor() => Screen.Run(80, 10, (app, view, clock) =>
    {
        ProcessInfo[] Many(long first) => [.. Enumerable.Range(10, 20).Select(i => Process(i, $"p{i}", memory: (i == 10 ? first : 100 - i) * Mega))];
        view.Update(Snapshot(1, Many(100)));
        Press(app, Key.CursorDown, Key.CursorUp);
        clock.Advance(10);
        view.Update(Snapshot(2, Many(1)));
        Assert.Equal("p10", view.Selected!.Title);
        Assert.Contains("p11", Screen.Row(app, 2));
        // The next key goes on from the cursor, and shows it.
        Press(app, Key.CursorUp);
        Assert.Equal("p29", view.Selected!.Title);
        Assert.Contains(Enumerable.Range(2, 6), y => Screen.Row(app, y).Contains("p29"));
    });

    [Fact]
    public void AMessageGoesWithTheNextKeyButAStaleListStaysMarked() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        view.Status("Copied 10");
        Assert.Contains("Copied 10", Screen.Row(app, 18));
        Press(app, Key.CursorDown);
        Assert.DoesNotContain("Copied", Screen.Row(app, 18));
        view.Status(Processes.Tui.ProcessesView.StaleStatus + " · no access", true);
        Press(app, Key.CursorDown);
        Assert.Contains("stale · no access", Screen.Row(app, 18));
        view.Update(Snapshot(2, Family()));
        Assert.DoesNotContain("stale", Screen.Row(app, 18));
    });

    [Fact]
    public void TheFieldOfFindHasTheMenusAndClearingItKeepsTheProcess() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        int menus = 0, reads = 0;
        view.RefreshRequested += () => reads++;
        Screen.Type(view, app, "help");
        foreach (var key in new[] { Key.S.WithAlt, Key.V.WithAlt, Key.F10, Key.P.WithCtrl })
        {
            Screen.OnMenu(app, _ => { menus++; app.Keyboard.RaiseKeyDownEvent(Key.Esc); });
            Press(app, key);
        }

        Press(app, Key.F5);
        Assert.Equal((4, 1), (menus, reads));
        Assert.Equal("help", view.FindBox.Text);
        Press(app, Key.Esc);
        Assert.True(view.FindVisible);
        Assert.Equal("server,.server,.worker,.helper,single", Shown(view));
        Assert.Equal("helper", view.Selected!.Title);
    });

    [Fact]
    public void AnOpenMenuHoldsTheOrder() => Screen.Run(100, 20, (app, view, clock) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", memory: 20 * Mega), Process(11, "beta")));
        Press(app, Key.CursorDown);
        clock.Advance(10);
        Screen.OnMenu(app, menu =>
        {
            view.Update(Snapshot(2, Process(10, "alpha", memory: 20 * Mega), Process(11, "beta", cpu: 1)));
            Assert.Equal("alpha,beta", Shown(view));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });
        Press(app, Key.F10);
        clock.Advance(10);
        view.Update(Snapshot(3, Process(10, "alpha", memory: 20 * Mega), Process(11, "beta", cpu: 2)));
        Assert.Equal("beta,alpha", Shown(view));
    });

    [Fact]
    public void TheCursorFollowsItsProcessAndElseKeepsItsPlace() => Screen.Run(100, 20, (app, view, clock) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", memory: 30 * Mega), Process(11, "beta", memory: 20 * Mega), Process(12, "gamma")));
        Press(app, Key.CursorDown);
        clock.Advance(10);
        view.Update(Snapshot(2, Process(10, "alpha"), Process(11, "beta", memory: 40 * Mega), Process(12, "gamma", memory: 30 * Mega)));
        Assert.Equal("beta", view.Selected!.Title);
        // The ended row goes after five seconds.
        view.Update(Snapshot(3, Process(10, "alpha"), Process(12, "gamma", memory: 30 * Mega)));
        view.Update(Snapshot(20, Process(10, "alpha"), Process(12, "gamma", memory: 30 * Mega)));
        Assert.Equal(2, view.Lines.Count);
        Assert.NotNull(view.Selected);
    });

    [Fact]
    public void BeforeTheCursorIsMovedItStaysAtTheTop() => Screen.Run(100, 20, (_, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", memory: 30 * Mega), Process(11, "beta")));
        view.Update(Snapshot(2, Process(10, "alpha", memory: 30 * Mega), Process(11, "beta", cpu: 1)));
        Assert.Equal("beta", view.Selected!.Title);
    });

    [Fact]
    public void TypingFindsInAFlatListAndClosingKeepsTheProcess() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        Screen.Type(view, app, "help");
        Assert.True(view.FindVisible);
        Assert.Equal("help", view.FindBox.Text);
        Assert.Equal("helper", Shown(view));
        Assert.Contains("1 match · 0.0% · 30 MB", Screen.Row(app, 18));
        Press(app, Key.Enter);
        Press(app, Key.Esc);
        Assert.False(view.FindVisible);
        Assert.Equal("server,.server,.worker,.helper,single", Shown(view));
        Assert.Equal("helper", view.Selected!.Title);
        Assert.Equal(1, view.SelectedLine!.Depth);
    });

    [Fact]
    public void ClosingAFindExpandsTheCollapsedParentsOfTheTree() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        view.SetView(ProcessView.Tree);
        Press(app, Key.D0.WithAlt);
        Screen.Type(view, app, "12");
        Press(app, Key.CursorDown, Key.Esc);
        Assert.Equal("server,.worker,..helper,single", Shown(view));
        Assert.Equal("helper", view.Selected!.Title);
    });

    [Fact]
    public void FindTakesPortsAndSpaceDoesNotOpenIt() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "server", ports: [3000]), Process(11, "other", ports: [8080])));
        Press(app, Key.Space);
        Assert.False(view.FindVisible);
        Screen.Type(view, app, ":30");
        Assert.Equal(":30", view.FindBox.Text);
        Assert.Equal("server", Shown(view));
        Press(app, Key.Esc);
        Assert.True(view.FindVisible);
        Assert.Equal("", view.FindBox.Text);
        Press(app, Key.Esc);
        Assert.False(view.FindVisible);
        Press(app, Key.F.WithCtrl);
        Assert.True(view.FindVisible);
        Press(app, Key.CursorDown);
        Press(app, Key.CursorUp);
        Assert.True(view.FindBox.HasFocus);
    });

    [Fact]
    public void AClickOnAHeadingSorts() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "beta", memory: 30 * Mega), Process(11, "alpha")));
        app.LayoutAndDraw();
        var columns = view.Columns().ToDictionary(column => column.Id);
        Screen.Click(view, columns[ProcessSort.Name].X, 1);
        Assert.Equal((ProcessSort.Name, false), view.SortOrder);
        Assert.Equal("alpha,beta", Shown(view));
        Screen.Click(view, columns[ProcessSort.Name].X, 1);
        Assert.Equal((ProcessSort.Name, true), view.SortOrder);
        Screen.Click(view, columns[ProcessSort.Memory].X, 1);
        Assert.Equal((ProcessSort.Memory, true), view.SortOrder);
        Assert.Contains("Private ↓", Screen.Row(app, 1));
    });

    [Fact]
    public void MenusMarkTheCurrentChoiceAndTheViewButtonOpensTheViews() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Family()));
        app.LayoutAndDraw();
        Assert.Contains(view.SortCommands(), command => command.Name == "● CPU %" && command.KeyText == "↓");
        Assert.Contains(view.ViewCommands(), command => command.Name == "● Apps");
        bool opened = false;
        Screen.OnMenu(app, _ =>
        {
            opened = true;
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });
        Screen.Click(view, app.Screen.Width - 4, 0);
        Assert.True(opened);
        Assert.Equal(ProcessView.Tree, view.ShownView);
        Assert.EndsWith("View: Tree ", Screen.Row(app, 0));
        Assert.Contains(view.Commands(), command => command is { Name: "Collapse or expand all", Section: "List" });
        Assert.Contains(view.Commands(), command => command is { Name: "Details", Section: "Item" });
    });

    [Fact]
    public void TheHostsCommandsAreThoseOfTheList() => Screen.Run(100, 20, (_, view, _) =>
    {
        view.HostCommands = () => [new("Show all with sudo", () => { })];
        view.Update(Snapshot(1, Family()));
        Assert.Contains(view.Commands(), command => command is { Name: "Show all with sudo", Section: "List" });
    });

    [Fact]
    public void DetailsCanShowMoreThanTheListHas() => Screen.Run(100, 20, (_, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha")));
        var row = view.Selected!;
        var more = row.Info with { Program = "/opt/more/alpha" };
        Assert.Contains("/opt/more/alpha", view.DetailsText(row.Key, new ProcessDetails("/", []), more));
        Assert.DoesNotContain("/opt/more/alpha", view.DetailsText(row.Key, new ProcessDetails("/", [])));
    });

    [Fact]
    public void ItemCommandsAreOfferedOnlyForWhatIsKnown() => Screen.Run(100, 20, (_, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", program: "/opt/a/alpha")));
        Assert.Equal(["Details", "End…", "Force to end…", "Mark", "Copy command line", "Copy name", "Copy PID", "Copy program path", "Open program folder"],
            view.ItemCommands().Select(command => command.Name));
        string? folder = null;
        view.FolderRequested += path => folder = path;
        view.ItemCommands().Single(command => command.Name == "Open program folder").Execute!();
        Assert.Equal("/opt/a", folder);
        view.Update(Snapshot(2, Process(11, "beta") with { Arguments = null }));
        view.HandleKey(Key.End);
        Assert.DoesNotContain(view.ItemCommands(), command => command.Name.StartsWith("Copy command", StringComparison.Ordinal)
            || command.Name.Contains("program"));
    });

    [Fact]
    public void AMenuActsOnItsProcessOrSaysThatItEnded() => Screen.Run(100, 20, (app, view, clock) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", memory: 30 * Mega), Process(11, "beta")));
        var requested = new List<string>();
        view.DetailsRequested += row => requested.Add(row.Title);
        var details = view.ItemCommands().Single(command => command.Name == "Details");
        clock.Advance(10);
        view.Update(Snapshot(2, Process(11, "beta", memory: 40 * Mega), Process(10, "alpha")));
        details.Execute!();
        Assert.Equal(["alpha"], requested);
        view.Update(Snapshot(3, Process(11, "beta")));
        details.Execute!();
        Assert.Single(requested);
        Assert.Contains("The process 10 has ended.", Screen.Row(app, 18));
    });

    [Fact]
    public void EnterAndDoubleClickAskForDetails() => Screen.Run(100, 20, (app, view, _) =>
    {
        view.Update(Snapshot(1, Process(10, "alpha", memory: 30 * Mega), Process(11, "beta")));
        app.LayoutAndDraw();
        var requested = new List<string>();
        view.DetailsRequested += row => requested.Add(row.Title);
        Press(app, Key.Enter);
        Screen.Click(view, 5, 3, MouseFlags.LeftButtonDoubleClicked);
        Assert.Equal(["alpha", "beta"], requested);
        Assert.Equal("beta", view.Selected!.Title);
    });

    [Fact]
    public void TheWheelLeavesTheCursorBehind() => Screen.Run(80, 10, (app, view, _) =>
    {
        view.Update(Snapshot(1, [.. Enumerable.Range(10, 20).Select(i => Process(i, $"p{i}", memory: (100 - i) * Mega))]));
        app.LayoutAndDraw();
        Screen.Click(view, 5, 3, MouseFlags.WheeledDown);
        Assert.Contains("p13", Screen.Row(app, 2));
        Assert.Equal("p10", view.Selected!.Title);
        view.Update(Snapshot(2, [.. Enumerable.Range(10, 20).Select(i => Process(i, $"p{i}", memory: (100 - i) * Mega))]));
        Assert.Contains("p13", Screen.Row(app, 2));
    });
}
