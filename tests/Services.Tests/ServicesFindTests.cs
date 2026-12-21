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
    public void Find_edits_live_and_keeps_the_row_when_the_list_takes_focus()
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
            Assert.False(view.FindBox.SuperView!.Visible);
            Assert.False(view.FindBox.HasFocus);
        });
    }

    [Fact]
    public void Down_leaves_find_and_mouse_selects_a_filtered_row()
    {
        Run((app, view) =>
        {
            void Press(Key key) => app.Keyboard.RaiseKeyDownEvent(key);
            Press(Key.F.WithCtrl);
            Press(new Key('a'));
            Press(Key.CursorDown);
            Assert.False(view.FindBox.HasFocus);
            Assert.Equal("beta.service", view.Selected?.Unit);
            Press(new Key('/'));
            Assert.True(view.FindBox.HasFocus);
            Assert.Equal("a", view.FindBox.Text);
            Assert.True(view.HandleMouse(new Mouse { Position = new(5, 3), Flags = MouseFlags.LeftButtonClicked }));
            Assert.False(view.FindBox.HasFocus);
            Assert.Equal("alpha.service", view.Selected?.Unit);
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
