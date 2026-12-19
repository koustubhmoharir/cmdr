using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class ReferenceViewTests
{
    [Fact]
    public void Groups_filters_and_jumps_to_selected_match()
    {
        CodeLocation[] items =
        [
            new("/project/a.cs", new(0, 1)),
            new("/project/b.cs", new(2, 3)),
            new("/project/a.cs", new(4, 5))
        ];
        using var view = new ReferenceView("/project", items, ["alpha", "beta", "gamma"]);
        Assert.Equal(new[] { -1, 0, 2, -1, 1 }, view.Rows.Select(row => row.Index));
        CodeLocation? jumped = null;
        view.Jump += item => jumped = item;
        view.HandleKey(Key.CursorDown);
        view.HandleKey(Key.Enter);
        Assert.Equal(items[2], jumped);
        view.HandleKey(Key.B);
        Assert.Equal(new[] { -1, 1 }, view.Rows.Select(row => row.Index));
        view.HandleKey(Key.Enter);
        Assert.Equal(items[1], jumped);
        view.HandleKey(Key.Esc);
        Assert.Equal(5, view.Rows.Count);
    }

    [Fact]
    public void Home_and_end_select_first_and_last_match()
    {
        CodeLocation[] items = [new("/project/a", new(0, 0)), new("/project/b", new(1, 0))];
        using var view = new ReferenceView("/project", items, ["one", "two"]);
        view.HandleKey(Key.End);
        Assert.Equal(1, view.SelectedIndex);
        view.HandleKey(Key.Home);
        Assert.Equal(0, view.SelectedIndex);
    }

    [Fact]
    public void Renders_groups_and_supports_scrolling_and_detach_click()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 8);
        using var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        CodeLocation[] items =
        [
            new("/project/src/a.cs", new(0, 0)),
            new("/project/src/a.cs", new(1, 0)),
            new("/project/src/b.cs", new(2, 0)),
            new("/project/src/b.cs", new(3, 0)),
            new("/project/src/b.cs", new(4, 0)),
            new("/project/src/b.cs", new(5, 0)),
            new("/project/src/b.cs", new(6, 0))
        ];
        using var view = new ReferenceView("/project", items,
            [new string('x', 70) + " END_MARKER", "second code", "third code", "fourth code", "fifth code", "sixth code", "seventh code"])
        { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        window.Add(view);
        bool detached = false;
        view.Detach += () => detached = true;
        UiScenario.Run(app, window, Steps);

        IEnumerable<bool> Steps()
        {
            view.SetFocus();
            yield return true;
            Assert.Contains("src/a.cs", UiScenario.Row(app, 1));
            Assert.Contains("second code", UiScenario.Row(app, 3));
            Assert.Contains("src/b.cs", UiScenario.Row(app, 4));
            Assert.Contains("third code", UiScenario.Row(app, 5));
            for (int i = 0; i < 8; i++) app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            yield return true;
            Assert.Contains("END_MARKER", UiScenario.Row(app, 2));
            for (int i = 0; i < 8; i++) app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            string beforeWheel = UiScenario.Row(app, 1);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown, ScreenPosition = new System.Drawing.Point(5, 3) });
            yield return true;
            string scrolled = UiScenario.Row(app, 1);
            Assert.NotEqual(beforeWheel, scrolled);
            Assert.Contains("src/b.cs", scrolled);
            view.SetNeedsDraw();
            yield return true;
            Assert.Equal(scrolled, UiScenario.Row(app, 1));
            string footer = UiScenario.Row(app, 7);
            int hint = footer.IndexOf("Ctrl+T Move to tab", StringComparison.Ordinal);
            Assert.True(hint >= 0);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new System.Drawing.Point(hint, 7) });
            Assert.True(detached);
        }
    }
}
