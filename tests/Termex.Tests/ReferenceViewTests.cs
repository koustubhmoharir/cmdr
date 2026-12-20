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
    public void Groups_by_reference_count_and_navigates_collapsible_rows()
    {
        CodeLocation[] items =
        [
            new("/project/src/deep/a.cs", new(0, 0)),
            new("/project/src/deep/a.cs", new(1, 0)),
            new("/project/src/deep/b.cs", new(2, 0)),
            new("/project/other/c.cs", new(3, 0))
        ];
        using var view = new ReferenceView("/project", items, ["one", "two", "three", "four"]);
        Assert.Contains("src/deep", view.Rows[0].Text);
        Assert.Equal(0, view.SelectedIndex);
        view.HandleKey(Key.CursorLeft); // file
        view.HandleKey(Key.CursorLeft); // collapse file
        Assert.DoesNotContain(view.Rows, r => r.Index == 0);
        view.HandleKey(Key.CursorRight); // expand file
        Assert.Contains(view.Rows, r => r.Index == 0);
        view.HandleKey(Key.CursorLeft); // collapse file again
        view.HandleKey(Key.CursorLeft); // directory
        view.HandleKey(Key.CursorLeft); // collapse directory
        Assert.DoesNotContain(view.Rows, r => r.Index == 2);
        view.HandleKey(Key.CursorRight);
        Assert.Contains(view.Rows, r => r.Index == 2);
    }

    [Fact]
    public void Filtering_reveals_matches_and_restores_collapsed_state_and_selection()
    {
        CodeLocation[] items = [new("/project/src/a.cs", new(0, 0)), new("/project/src/a.cs", new(1, 0)), new("/project/src/b.cs", new(2, 0))];
        using var view = new ReferenceView("/project", items, ["alpha", "beta", "gamma"]);
        view.HandleKey(Key.CursorLeft);
        view.HandleKey(Key.CursorLeft);
        Assert.DoesNotContain(view.Rows, r => r.Index == 1);
        view.HandleKey(Key.B);
        Assert.Contains(view.Rows, r => r.Index == 1);
        Assert.DoesNotContain(view.Rows, r => r.Index == 0);
        view.HandleKey(Key.Esc);
        Assert.DoesNotContain(view.Rows, r => r.Index == 1);
        view.HandleKey(Key.CursorRight);
        Assert.Contains(view.Rows, r => r.Index == 1);
    }

    [Fact]
    public void Right_previews_and_enter_jumps_to_the_selected_match()
    {
        CodeLocation[] items = [new("/project/a.cs", new(0, 1)), new("/project/a.cs", new(2, 3))];
        using var view = new ReferenceView("/project", items, ["alpha", "beta"]);
        CodeLocation? preview = null, jump = null;
        view.PreviewRequested += item => preview = item;
        view.Jump += item => jump = item;
        view.HandleKey(Key.CursorRight);
        Assert.Equal(items[0], preview);
        view.HandleKey(Key.CursorDown);
        view.HandleKey(Key.Enter);
        Assert.Equal(items[1], jump);
        view.RefreshPreviews();
        Assert.Equal(1, view.SelectedIndex);
    }

    [Fact]
    public void Selection_highlights_excerpt_with_terminal_default_colors()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(70, 8);
        using var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
        CodeLocation[] items = [new("/project/a.cs", new(0, 0)), new("/project/a.cs", new(1, 0))];
        using var view = new ReferenceView("/project", items, ["alpha symbol tail", "beta symbol tail"])
        { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Symbol = "symbol" };
        view.SetScheme(new Scheme(new Terminal.Gui.Drawing.Attribute(Color.None, Color.None)));
        window.Add(view);
        UiScenario.Run(app, window, Steps);

        IEnumerable<bool> Steps()
        {
            view.SetFocus();
            yield return true;
            int first = UiScenario.Row(app, 2).IndexOf("alpha", StringComparison.Ordinal);
            int second = UiScenario.Row(app, 3).IndexOf("beta", StringComparison.Ordinal);
            Assert.True(first > 0 && second > 0);
            var cells = app.Driver!.Contents!;
            var normal = cells[3, second].Attribute!.Value.Background;
            var selected = cells[2, first].Attribute!.Value.Background;
            Assert.NotEqual(normal, selected);
            Assert.NotEqual(0, selected.A);
            Assert.Equal(selected, cells[2, first + "alpha ".Length].Attribute!.Value.Background);
            Assert.Equal(normal, cells[2, 0].Attribute!.Value.Background);
            Assert.Equal(normal, cells[2, 69].Attribute!.Value.Background);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            yield return true;
            cells = app.Driver!.Contents!;
            Assert.Equal(normal, cells[2, first].Attribute!.Value.Background);
            Assert.Equal(selected, cells[3, second].Attribute!.Value.Background);
            Assert.Equal(selected, cells[3, second + "beta ".Length].Attribute!.Value.Background);
            Assert.Equal(normal, cells[3, 0].Attribute!.Value.Background);
            Assert.Equal(normal, cells[3, 69].Attribute!.Value.Background);
        }
    }

    [Fact]
    public void Renders_groups_and_supports_scrolling_and_detach_click()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(70, 8);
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
        view.SetScheme(new Scheme(new Terminal.Gui.Drawing.Attribute(new Color(210, 220, 230), new Color(20, 30, 40))));
        window.Add(view);
        bool detached = false;
        view.Detach += () => detached = true;
        UiScenario.Run(app, window, Steps);

        IEnumerable<bool> Steps()
        {
            view.SetFocus();
            yield return true;
            Assert.Contains("src", UiScenario.Row(app, 1));
            Assert.Contains("a.cs", UiScenario.Row(app, 2));
            Assert.Contains("second code", UiScenario.Row(app, 4));
            var cells = app.Driver!.Contents!;
            int start = UiScenario.Row(app, 3).IndexOf('x');
            Assert.True(start > 1);
            Assert.Equal(cells[4, 0].Attribute!.Value.Background, cells[3, 0].Attribute!.Value.Background);
            Assert.Equal(cells[4, start].Attribute!.Value.Foreground, cells[3, start].Attribute!.Value.Background);
            Assert.Contains("b.cs", UiScenario.Row(app, 5));
            Assert.Contains("third code", UiScenario.Row(app, 6));
            for (int i = 0; i < 8; i++) app.Keyboard.RaiseKeyDownEvent(Key.CursorRight.WithShift);
            yield return true;
            Assert.Contains("END_MARKER", UiScenario.Row(app, 3));
            for (int i = 0; i < 8; i++) app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft.WithShift);
            string beforeWheel = UiScenario.Row(app, 1);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.WheeledDown, ScreenPosition = new System.Drawing.Point(5, 3) });
            yield return true;
            string scrolled = UiScenario.Row(app, 1);
            Assert.NotEqual(beforeWheel, scrolled);
            Assert.Contains("second code", scrolled);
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
