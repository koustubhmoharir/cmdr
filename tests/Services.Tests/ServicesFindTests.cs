using Services.Core;
using Services.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Services.Tests;

public class ServicesFindTests
{
    [Fact]
    public void Find_edits_live_and_escape_clears_then_closes()
    {
        Run((app, view) =>
        {
            void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
            Press(Key.F.WithCtrl);
            Assert.True(view.FindBox.HasFocus);
            foreach (char c in "alpa") Press(new Key(c));
            Assert.Null(view.Selected);
            Press(Key.CursorLeft);
            Press(new Key('h'));
            Assert.Equal("alpha", view.FindBox.Text);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(Key.Enter);
            Assert.False(view.FindBox.HasFocus);
            Assert.True(view.FindBox.SuperView!.Visible);
            Press(Key.F.WithCtrl);
            Assert.True(view.FindBox.HasFocus);
            Press(Key.Esc);
            Assert.Equal("", view.FindBox.Text);
            Assert.True(view.FindBox.SuperView!.Visible);
            Assert.True(view.FindBox.HasFocus);
            Press(Key.Esc);
            Assert.False(view.FindBox.SuperView!.Visible);
            Assert.False(view.FindBox.HasFocus);
        });
    }

    [Fact]
    public void Down_from_find_selects_first_result_and_up_returns_to_the_caret()
    {
        Run((app, view) =>
        {
            void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
            Press(Key.CursorDown);
            Assert.Equal("beta.service", view.Selected?.Unit);
            Press(Key.F.WithCtrl);
            Press(new Key('a'));
            Press(Key.CursorDown);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(new Key('/'));
            Press(Key.Esc);
            foreach (char c in "alpa") Press(new Key(c));
            Press(Key.CursorLeft);
            Press(Key.CursorUp);
            Assert.True(view.FindBox.HasFocus);
            Press(Key.CursorDown);
            Assert.False(view.FindBox.HasFocus);
            Assert.Null(view.Selected);
            Press(Key.CursorUp);
            Assert.True(view.FindBox.HasFocus);
            Press(new Key('h'));
            Assert.Equal("alpha", view.FindBox.Text);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(Key.CursorDown);
            Assert.False(view.FindBox.HasFocus);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(Key.CursorUp);
            Assert.True(view.FindBox.HasFocus);
            Press(new Key('x'));
            Assert.Equal("alphxa", view.FindBox.Text);
        });
    }

    [Fact]
    public void List_navigation_editing_and_escape_keep_the_expected_focus()
    {
        Run((app, view) =>
        {
            void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
            Press(Key.F.WithCtrl);
            Press(new Key('a'));
            Press(Key.CursorDown);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(new Key('j'));
            Assert.Equal("beta.service", view.Selected?.Unit);
            Assert.Equal("a", view.FindBox.Text);
            Press(Key.CursorUp);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Press(Key.CursorDown);
            Assert.Equal("beta.service", view.Selected?.Unit);
            Press(Key.Backspace);
            Assert.Equal("", view.FindBox.Text);
            Assert.False(view.FindBox.HasFocus);
            Press(new Key('b'));
            Assert.Equal("b", view.FindBox.Text);
            Assert.True(view.FindBox.HasFocus);
            Assert.Equal("beta.service", view.Selected?.Unit);
            Press(Key.Tab);
            Assert.False(view.FindBox.HasFocus);
            Press(Key.Esc);
            Assert.Equal("", view.FindBox.Text);
            Assert.True(view.FindBox.SuperView!.Visible);
            Assert.False(view.FindBox.HasFocus);
            Press(Key.Esc);
            Assert.False(view.FindBox.SuperView!.Visible);
        });
    }

    [Fact]
    public void Enter_and_mouse_leave_find_without_starting_a_service()
    {
        Run((app, view) =>
        {
            int actions = 0;
            view.UpdateRows([new("alpha.service", ServiceState.Stopped, "enabled", "alpha", null, null, ""),
                             new("beta.service", ServiceState.Stopped, "enabled", "beta", null, null, "")]);
            view.ActionRequested += (_, _) => actions++;
            void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
            Press(Key.D3);
            Press(Key.F.WithCtrl);
            Press(new Key('a'));
            Press(Key.Enter);
            Assert.False(view.FindBox.HasFocus);
            Assert.Equal(0, actions);
            Press(Key.F.WithCtrl);
            Assert.True(view.HandleMouse(new Mouse { Position = new(5, 3), Flags = MouseFlags.LeftButtonClicked }));
            Assert.False(view.FindBox.HasFocus);
            Assert.Equal("alpha.service", view.Selected?.Unit);
            Assert.Equal(0, actions);
        });
    }

    [Fact]
    public void Find_matches_windows_publisher()
    {
        Run((app, view) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            foreach (char c in "contoso") app.Keyboard.RaiseKeyDownEvent(new Key(c));
            Assert.Equal("beta.service", view.Selected?.Unit);
        }, windows: true);
    }

    private static void Run(Action<IApplication, ServicesView> body, bool windows = false)
    {
        using var app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 12);
        using var view = new ServicesView(app, windows) { Width = Dim.Fill(), Height = Dim.Fill() };
        view.UpdateRows([new("alpha.service", ServiceState.Running, "enabled", "alpha", null, null, ""),
                         new ServiceInfo("beta.service", ServiceState.Running, "enabled", "beta", null, null, "") { Publisher = "Contoso" }]);
        using var window = new Window { Width = 80, Height = 12, BorderStyle = LineStyle.None };
        window.Add(view);
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try { view.SetFocus(); app.LayoutAndDraw(); body(app, view); }
            catch (Exception ex) { failure = ex; }
            finally { app.RequestStop(window); }
            return false;
        });
        app.Run(window);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
