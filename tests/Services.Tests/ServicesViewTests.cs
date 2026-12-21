using Services.Core;
using Services.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Terminal.Gui.Drawing;

namespace Services.Tests;

public class ServicesViewTests
{
    [Fact]
    public void WindowsSelectionAndMenusUseServiceIdentityIgnoringCase()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app, windows: true);
        view.HandleKey(Key.D3);
        view.UpdateRows([Row("Alpha", ServiceState.Stopped), Row("Beta", ServiceState.Stopped)]);
        var start = view.Commands().Single(c => c.Name == "Start");
        view.UpdateRows([Row("ALPHA", ServiceState.Stopped), Row("Beta", ServiceState.Stopped)]);
        string? started = null;
        view.ActionRequested += (row, _) => started = row.Unit;
        start.Execute!();
        Assert.Equal("ALPHA", started);
        view.UpdateRows([Row("Beta", ServiceState.Stopped)]);
        started = null;
        start.Execute!();
        Assert.Null(started);
        Assert.DoesNotContain(view.Commands(), c => c.Name is "Change scope" or "Logs with sudo" or "Sudo mode");
        Assert.Contains(view.Commands(), c => c.Name == "UAC mode");
        view.HandleKey(Key.S);
        Assert.Equal(ServiceScope.System, view.Scope);
    }

    [Fact]
    public void WindowsSearchFindsFriendlyNameAndPendingIdentitySurvivesCaseChanges()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app, windows: true);
        view.UpdateRows([Row("Svc", ServiceState.Running) with { DisplayName = "Friendly Name" }, Row("Other", ServiceState.Running)]);
        view.HandleKey(Key.F.WithCtrl);
        view.FindBox.Text = "friend";
        Assert.Equal("Svc", view.Selected?.Unit);
        view.Pending(ServiceScope.System, "svc", ServiceAction.Stop);
        view.UpdateRows([Row("SVC", ServiceState.Stopped) with { DisplayName = "Friendly Name" }]);
        Assert.Equal("SVC", view.Selected?.Unit);
        view.Pending(ServiceScope.System, "svc", null);
        Assert.Null(view.Selected);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(130)]
    public void WindowsHeaderTargetsRemainUsableAtDifferentWidths(int width)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, 10);
        using var view = new ServicesView(app, windows: true) { Width = Dim.Fill(), Height = Dim.Fill() };
        view.UpdateRows([Row("Svc", ServiceState.Running)]);
        var window = new Window { Width = width, Height = 10, BorderStyle = LineStyle.None };
        window.Add(view);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                // First header target is the Live filter, not a scope switch.
                Assert.True(view.HandleMouse(new Mouse { Position = new(1, 0), Flags = MouseFlags.LeftButtonClicked }));
                Assert.Equal(ServiceScope.System, view.Scope);
                bool logs = false;
                view.LogsRequested += (_, elevated) => logs = !elevated;
                Assert.True(view.HandleMouse(new Mouse { Position = new(5, 2), Flags = MouseFlags.LeftButtonDoubleClicked }));
                Assert.True(logs);
            }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure is not null) throw failure;
    }

    private static ServiceInfo Row(string unit, ServiceState state) => new(unit, state, "enabled", "description", null, null, "detail");
    [Fact]
    public void SelectionSurvivesRefreshAndModesIncludeFailed()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([Row("b.service", ServiceState.Failed), Row("a.service", ServiceState.Running), Row("c.service", ServiceState.Stopped)]);
        Assert.Equal("a.service", view.Selected?.Unit);
        view.HandleKey(Key.CursorDown);
        Assert.Equal("b.service", view.Selected?.Unit);
        view.UpdateRows([Row("b.service", ServiceState.Failed), Row("a.service", ServiceState.Running)]);
        Assert.Equal("b.service", view.Selected?.Unit);
        view.HandleKey(Key.D2);
        Assert.Equal("b.service", view.Selected?.Unit);
        view.HandleKey(Key.D3);
        Assert.Equal("b.service", view.Selected?.Unit);
    }
    [Fact]
    public void ActionsRespectCapabilities()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([Row("a.service", ServiceState.Running)]);
        var actions = new List<ServiceAction>();
        view.ActionRequested += (_, action) => actions.Add(action);
        view.HandleKey(Key.Enter);
        view.HandleKey(Key.C.WithCtrl);
        Assert.Equal([ServiceAction.Stop], actions);
    }
    [Fact]
    public void FilterPreservesSelectionAndMatchesMultipleWords()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([new("a.service", ServiceState.Running, "enabled", "alpha beta", null, null, ""), Row("b.service", ServiceState.Running)]);
        view.HandleKey(Key.CursorDown);
        view.HandleKey(Key.F.WithCtrl);
        view.FindBox.Text = "alpha b";
        Assert.Equal("a.service", view.Selected?.Unit);
        view.HandleKey(Key.Esc);
        view.HandleKey(Key.Esc);
        Assert.Equal("b.service", view.Selected?.Unit);
    }

    [Fact]
    public void PendingDisablesActionsAndScopeCanBeChanged()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([Row("a.service", ServiceState.Running)]);
        int calls = 0;
        view.ActionRequested += (_, _) => calls++;
        view.Pending(ServiceScope.System, "a.service", ServiceAction.Stop);
        view.HandleKey(Key.C.WithCtrl);
        Assert.Equal(0, calls);
        Assert.DoesNotContain(view.Commands(), c => c.Name == "Stop");
        view.Pending(ServiceScope.System, "a.service", null);
        view.HandleKey(Key.C.WithCtrl);
        Assert.Equal(1, calls);
        view.SetScope(ServiceScope.User);
        Assert.Equal(ServiceScope.User, view.Scope);
    }
    [Fact]
    public void NarrowViewAcceptsFocusAndMouseNavigation()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 10);
        using var view = new ServicesView(app) { Width = Dim.Fill(), Height = Dim.Fill() };
        view.UpdateRows([Row("a.service", ServiceState.Running), Row("b.service", ServiceState.Running)]);
        var window = new Window { Width = 40, Height = 10, BorderStyle = LineStyle.None };
        window.Add(view);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                view.SetFocus();
                app.LayoutAndDraw();
                Assert.True(view.HasFocus);
                view.HandleMouse(new Mouse { Position = new(5, 3), Flags = MouseFlags.PositionReport });
                Assert.Equal("a.service", view.Selected?.Unit);
                view.HandleMouse(new Mouse { Position = new(5, 3), Flags = MouseFlags.LeftButtonClicked });
                Assert.Equal("b.service", view.Selected?.Unit);
                bool logs = false;
                view.LogsRequested += (_, sudo) => logs = !sudo;
                view.HandleMouse(new Mouse { Position = new(5, 3), Flags = MouseFlags.LeftButtonDoubleClicked });
                Assert.True(logs);
                app.LayoutAndDraw();
            }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure is not null) throw failure;
    }

    [Fact]
    public void WheelScrollsRowsWithoutChangingSelectionAndKeyboardRevealsIt()
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 10);
        using var view = new ServicesView(app) { Width = Dim.Fill(), Height = Dim.Fill() };
        var rows = Enumerable.Range(0, 12).Select(i => Row($"unit{i:D2}.service", ServiceState.Running)).ToArray();
        view.UpdateRows(rows);
        using var window = new Window { Width = 40, Height = 10, BorderStyle = LineStyle.None };
        window.Add(view);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                void AssertTop(int index)
                {
                    app.LayoutAndDraw();
                    Assert.Equal("unit00.service", view.Selected?.Unit);
                    string line = string.Concat(Enumerable.Range(0, view.Viewport.Width)
                        .Select(x => app.Driver.Contents![2, x].Grapheme));
                    Assert.Contains($"unit{index:D2}", line);
                }
                void Wheel(MouseFlags flags) => Assert.True(view.HandleMouse(new Mouse { Position = new(5, 2), Flags = flags }));

                AssertTop(0);
                Wheel(MouseFlags.WheeledDown);
                AssertTop(3);
                Wheel(MouseFlags.WheeledDown);
                AssertTop(6);
                Wheel(MouseFlags.WheeledUp);
                AssertTop(3);
                view.UpdateRows(rows);
                AssertTop(3);
                Wheel(MouseFlags.WheeledUp);
                Wheel(MouseFlags.WheeledUp);
                AssertTop(0);
                for (int i = 0; i < 4; i++) Wheel(MouseFlags.WheeledDown);
                AssertTop(7); // Twelve rows and five visible rows.
                Assert.True(view.HandleKey(Key.CursorDown));
                Assert.Equal("unit01.service", view.Selected?.Unit);
                app.LayoutAndDraw();
                string top = string.Concat(Enumerable.Range(0, view.Viewport.Width)
                    .Select(x => app.Driver.Contents![2, x].Grapheme));
                Assert.Contains("unit01", top);
            }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure is not null) throw failure;
    }

    [Fact]
    public void FilterWordsMatchAcrossFieldsInAnyOrder()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([
            new("alpha.service", ServiceState.Running, "enabled", "background beta", null, null, ""),
            new("other.service", ServiceState.Running, "enabled", "beta", null, null, "")]);
        view.HandleKey(Key.F.WithCtrl);
        view.FindBox.Text = "beta alpha";
        Assert.Equal("alpha.service", view.Selected?.Unit);
        view.HandleKey(Key.Enter);
        view.HandleKey(Key.End);
        Assert.Equal("alpha.service", view.Selected?.Unit);
    }

    [Fact]
    public void NumericSortUsesValuesAndTogglesDirection()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.UpdateRows([
            new("a.service", ServiceState.Running, "enabled", "", 100, TimeSpan.FromSeconds(2), ""),
            new("b.service", ServiceState.Running, "enabled", "", 9, TimeSpan.FromSeconds(100), ""),
            new("c.service", ServiceState.Running, "enabled", "", null, null, "")]);
        view.Sort(4);
        view.HandleKey(Key.Home);
        Assert.Equal("b.service", view.Selected?.Unit);
        view.Sort(4);
        view.HandleKey(Key.Home);
        Assert.Equal("a.service", view.Selected?.Unit);
        view.HandleKey(Key.End);
        Assert.Equal("c.service", view.Selected?.Unit);
        view.Sort(5);
        view.HandleKey(Key.Home);
        Assert.Equal("a.service", view.Selected?.Unit);
        view.Sort(5);
        view.HandleKey(Key.Home);
        Assert.Equal("b.service", view.Selected?.Unit);
    }

    [Fact]
    public void PendingRowSurvivesARefreshUntilRequestFinishes()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        var row = Row("a.service", ServiceState.Running);
        view.UpdateRows([row]);
        view.Pending(ServiceScope.System, row.Unit, ServiceAction.Stop);
        view.UpdateRows([row with { State = ServiceState.Stopped }]);
        Assert.Equal(row.Unit, view.Selected?.Unit);
        view.UpdateRows([]);
        Assert.Equal(row.Unit, view.Selected?.Unit);
        view.Pending(ServiceScope.System, row.Unit, null);
        Assert.Null(view.Selected);
    }

    [Fact]
    public void MenuCannotStartAnotherUnitAfterRefresh()
    {
        using var app = Application.Create();
        using var view = new ServicesView(app);
        view.HandleKey(Key.D3);
        view.UpdateRows([Row("first.service", ServiceState.Stopped)]);
        var command = view.Commands().Single(command => command.Name == "Start");
        view.UpdateRows([Row("second.service", ServiceState.Stopped)]);
        view.ActionRequested += (_, _) => Assert.Fail("A stale menu started a different unit");
        command.Execute!();
    }
}
