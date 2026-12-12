using System.Drawing;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.App;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

[Collection("Terminal GUI")]
public sealed class ContextPaletteTests
{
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
        app.AddTimeout(TimeSpan.FromMilliseconds(30), () =>
        {
            frame = dialog.FrameToScreen();
            label = dialog.Rows.FirstOrDefault()?.Label;
            app.RequestStop(dialog);
            return false;
        });
        app.Run(dialog);
        Assert.True(new Rectangle(0, 0, 40, 12).Contains(frame));
        Assert.False(frame.IntersectsWith(anchor));
        Assert.Null(dialog.ShadowStyle);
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
}
