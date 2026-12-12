using System.Drawing;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.App;
using Terminal.Gui.Views;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Testing;

namespace Shared.Tui.Tests;

[Collection("Terminal GUI")]
public sealed class ContextPaletteTests
{
    [Theory]
    [InlineData(MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonReleased)]
    [InlineData(MouseFlags.RightButtonPressed, MouseFlags.RightButtonReleased)]
    public void Terminal_mouse_click_outside_cancels_context_menu(MouseFlags press, MouseFlags release)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        bool timedOut = false, executed = false;
        TerminalHarness.RunWindow(app, new Window(), 80, 24, () =>
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                var injector = app.GetInputInjector();
                var options = new InputInjectionOptions { Mode = InputInjectionMode.Pipeline };
                injector.InjectMouse(new Mouse { Flags = press, ScreenPosition = new Point(2, 2) }, options);
                injector.InjectMouse(new Mouse { Flags = release, ScreenPosition = new Point(2, 2) }, options);
                return false;
            });
            app.AddTimeout(TimeSpan.FromSeconds(2), () =>
            {
                timedOut = true;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                return false;
            });
            Assert.False(CommandPalette.ShowContext(app, new Rectangle(10, 5, 1, 1),
                [new PaletteCommand("First", () => executed = true)]));
        });
        Assert.False(timedOut);
        Assert.False(executed);
    }

    [Theory]
    [InlineData(MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonReleased, MouseFlags.LeftButtonClicked)]
    [InlineData(MouseFlags.RightButtonPressed, MouseFlags.RightButtonReleased, MouseFlags.RightButtonClicked)]
    public void Outside_click_cancels_context_menu_and_is_consumed(MouseFlags press, MouseFlags release, MouseFlags click)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        var window = new Window();
        bool executed = false, timedOut = false;
        var events = new List<Mouse>();
        TerminalHarness.RunWindow(app, window, 80, 24, () =>
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                foreach (var flag in new[] { press, release, click })
                {
                    var mouse = new Mouse { Flags = flag, ScreenPosition = new Point(2, 2) };
                    events.Add(mouse);
                    app.Mouse.RaiseMouseEvent(mouse);
                }
                return false;
            });
            app.AddTimeout(TimeSpan.FromSeconds(2), () =>
            {
                timedOut = true;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                return false;
            });
            Assert.False(CommandPalette.ShowContext(app, new Rectangle(10, 5, 1, 1),
                [new PaletteCommand("First", () => executed = true)]));
        });
        Assert.False(timedOut);
        Assert.False(executed);
        Assert.All(events, mouse => Assert.True(mouse.Handled));
    }

    [Fact]
    public void Context_menu_item_click_executes_command()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        bool executed = false, timedOut = false;
        TerminalHarness.RunWindow(app, new Window(), 80, 24, () =>
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new Point(11, 8) });
                return false;
            });
            app.AddTimeout(TimeSpan.FromSeconds(2), () =>
            {
                timedOut = true;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                return false;
            });
            Assert.True(CommandPalette.ShowContext(app, new Rectangle(10, 5, 1, 1),
                [new PaletteCommand("First", () => executed = true)]));
        });
        Assert.False(timedOut);
        Assert.True(executed);
    }

    [Fact]
    public void Context_menu_close_button_cancels_and_ignores_outside_motion_and_wheel()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        bool executed = false, timedOut = false;
        var motion = new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new Point(2, 2) };
        var wheel = new Mouse { Flags = MouseFlags.WheeledDown, ScreenPosition = new Point(2, 2) };
        TerminalHarness.RunWindow(app, new Window(), 80, 24, () =>
        {
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                app.Mouse.RaiseMouseEvent(motion);
                app.Mouse.RaiseMouseEvent(wheel);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new Point(24, 7) });
                return false;
            });
            app.AddTimeout(TimeSpan.FromSeconds(2), () =>
            {
                timedOut = true;
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                return false;
            });
            Assert.False(CommandPalette.ShowContext(app, new Rectangle(10, 5, 1, 1),
                [new PaletteCommand("First", () => executed = true)]));
        });
        Assert.False(timedOut);
        Assert.False(executed);
        Assert.False(motion.Handled);
        Assert.False(wheel.Handled);
    }

    [Fact]
    public void Placement_prefers_below_then_above_then_beside_and_clamps()
    {
        Assert.Equal(new Point(10, 6), MenuAnchor.Place(new Rectangle(10, 5, 1, 1), 80, 24, 20, 8));
        Assert.Equal(new Point(10, 11), MenuAnchor.Place(new Rectangle(10, 19, 1, 1), 80, 24, 20, 8));
        Assert.Equal(new Point(11, 2), MenuAnchor.Place(new Rectangle(10, 4, 1, 1), 80, 10, 20, 8));
        Assert.Equal(new Point(0, 0), MenuAnchor.Place(new Rectangle(10, 4, 1, 1), 10, 5, 10, 5));
    }

    [Fact]
    public void Filtering_keeps_separators_only_between_matching_groups()
    {
        IReadOnlyList<PaletteCommand>[] groups = [
            [new("Find", Key.F3, "F3"), new("Save", Key.S, "S")],
            [],
            [new("Find next", Key.F4, "F4")],
            [new("Close", Key.Q, "Q")]
        ];
        Assert.Equal([0, -1, 2], CommandPaletteRows.GroupedRows(groups, "find", 20).Select(row => row.Item));
        Assert.Equal([1], CommandPaletteRows.GroupedRows(groups, "save", 20).Select(row => row.Item));
        Assert.Empty(CommandPaletteRows.GroupedRows(groups, "missing", 20));
    }

    [Fact]
    public void Ordinary_palette_anchors_to_the_focused_view_and_close_cancels()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(100, 30);
        var window = new Window();
        var field = new TextField { X = 7, Y = 5, Width = 20, Height = 1 };
        window.Add(field);
        Rectangle frame = default;
        Point expected = default;
        TerminalHarness.RunWindow(app, window, 100, 30, () =>
        {
            Rectangle bounds = field.ViewportToScreen();
            expected = new Point(bounds.Left, bounds.Bottom);
            using var dialog = new CommandPaletteDialog(app, [new PaletteCommand("First", Key.F1, "F1")]);
            app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                frame = dialog.FrameToScreen();
                Rectangle filter = dialog.Filter.FrameToScreen();
                app.Mouse.RaiseMouseEvent(new Mouse
                {
                    Flags = MouseFlags.LeftButtonClicked,
                    ScreenPosition = new Point(filter.Right, filter.Top)
                });
                return false;
            });
            bool timedOut = false;
            app.AddTimeout(TimeSpan.FromSeconds(3), () =>
            {
                timedOut = true;
                app.RequestStop(dialog);
                return false;
            });
            app.Run(dialog);
            Assert.False(timedOut);
            Assert.Null(dialog.Result);
        });
        Assert.Equal(expected, frame.Location);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(39, 11)]
    public void Context_menu_fits_screen_and_shows_the_longest_command_and_shortcut(int x, int y)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var anchor = new Rectangle(x, y, 1, 1);
        IReadOnlyList<PaletteCommand>[] groups = [[new("Insert column right", Key.I.WithCtrl, "^I")]];
        using var dialog = new CommandPaletteDialog(app, groups, anchor);
        Rectangle frame = default;
        string? label = null;
        var drawn = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(30), () =>
        {
            frame = dialog.FrameToScreen();
            label = dialog.Rows.FirstOrDefault()?.Label;
            for (int line = 1; line <= 2; line++)
            {
                drawn.Add(string.Concat(Enumerable.Range(frame.Left, frame.Width).Select(column => app.Driver!.Contents![frame.Top + line, column].Grapheme)));
            }

            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.True(new Rectangle(0, 0, 40, 12).Contains(frame));

        // A blank column is inside each border: beside the close mark on the filter's row, and around the command and its key.
        Assert.EndsWith(" X ┃", drawn[0], StringComparison.Ordinal);
        Assert.Equal("┃ Insert column right  ^I ┃", drawn[1]);
        Assert.False(frame.IntersectsWith(anchor));
        Assert.True(dialog.ShadowStyle is null or ShadowStyles.None);
        Assert.Equal(0, dialog.Margin.Thickness.Horizontal);
        Assert.Equal(4, frame.Height); // Two borders, the filter and one command.
        Assert.Equal(1, dialog.List.Viewport.Height);
        Assert.StartsWith("Insert column right  ", label, StringComparison.Ordinal);
        Assert.EndsWith("^I", label, StringComparison.Ordinal);
    }

    [Fact]
    public void Down_skips_separator_and_enter_selects_next_command()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        IReadOnlyList<PaletteCommand>[] groups = [[new("First", Key.F1, "F1")], [new("Second", Key.F2, "F2")]];
        using var dialog = new CommandPaletteDialog(app, groups, new Rectangle(5, 5, 1, 1));
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.Equal(1, dialog.Result);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hover_selects_a_command_without_focusing_or_executing_it(bool grouped)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        PaletteCommand[] commands = [new("First", Key.F1, "F1"), new("Second", Key.F2, "F2")];
        using var dialog = grouped
            ? new CommandPaletteDialog(app, [commands], new Rectangle(5, 5, 1, 1))
            : new CommandPaletteDialog(app, commands);
        int? hovered = null;
        bool filterFocused = false, hoverLeftResultEmpty = false, highlightMatchesKeyboard = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            Rectangle bounds = dialog.List.ViewportToScreen();
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();
            var keyboardAttribute = app.Driver!.Contents![bounds.Top + 1, bounds.Left].Attribute;
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new Point(bounds.Left, bounds.Top + 1) });
            app.LayoutAndDraw();
            highlightMatchesKeyboard = keyboardAttribute == app.Driver!.Contents![bounds.Top + 1, bounds.Left].Attribute;
            hovered = dialog.List.SelectedItem;
            filterFocused = dialog.Filter.HasFocus;
            hoverLeftResultEmpty = dialog.Result is null;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.Equal(1, hovered);
        Assert.True(filterFocused);
        Assert.True(hoverLeftResultEmpty);
        Assert.True(highlightMatchesKeyboard);
        Assert.Equal(1, dialog.Result);
    }

    [Fact]
    public void Hover_ignores_separators_and_blank_rows_after_filtering()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 24);
        IReadOnlyList<PaletteCommand>[] groups = [[new("Find first", Key.F1, "F1"), new("Other", Key.F2, "F2")], [new("Find second", Key.F3, "F3")]];
        using var dialog = new CommandPaletteDialog(app, groups, new Rectangle(5, 5, 1, 1));
        int? afterSeparator = null, afterBlank = null, afterCommand = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            dialog.Filter.Text = "find";
            Rectangle bounds = dialog.List.ViewportToScreen();
            void Hover(int y) => app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new Point(bounds.Left, bounds.Top + y) });
            Hover(1);
            afterSeparator = dialog.List.SelectedItem;
            Hover(3);
            afterBlank = dialog.List.SelectedItem;
            Hover(2);
            afterCommand = dialog.List.SelectedItem;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.Equal(0, afterSeparator);
        Assert.Equal(0, afterBlank);
        Assert.Equal(2, afterCommand);
        Assert.Equal(2, dialog.Result);
    }

    [Fact]
    public void Hover_selects_the_visible_row_in_a_scrolled_list()
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 8);
        PaletteCommand[] commands = Enumerable.Range(0, 12).Select(i => new PaletteCommand($"Command {i}", Key.F1, "F1")).ToArray();
        using var dialog = new CommandPaletteDialog(app, commands);
        int offset = 0;
        int? hovered = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.End);
            offset = dialog.List.Viewport.Y;
            Rectangle bounds = dialog.List.ViewportToScreen();
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new Point(bounds.Left, bounds.Top) });
            hovered = dialog.List.SelectedItem;
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.True(offset > 0);
        Assert.Equal(offset, hovered);
        Assert.Equal(offset, dialog.Result);
    }

}
