using Csvedit.Tui;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The message and hints lines stay at the bottom, and the search bar takes the first row while open.
/// </summary>
public sealed partial class MainWindowTests
{
    [Fact]
    public void With_search_closed_the_message_line_and_the_hints_are_the_bottom_two_rows_and_the_grid_ends_above_them()
    {
        OpenedCsv file = Opened("data.csv", Small);

        TerminalScreen screen = Run(file, 120, Height).Screens[^1];

        Assert.DoesNotContain("Find: ", screen.Text(Height - 3), StringComparison.Ordinal);
        Assert.NotEmpty(WindowFixture.MessagePosition(screen.Line(Height - 2)));
        Assert.Contains("^O Browse", screen.Text(Height - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void With_search_open_the_search_bar_sits_above_the_grid()
    {
        OpenedCsv file = Opened("data.csv", Small);

        TerminalScreen screen = Run(file, 120, Height, (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey)).Screens[^1];

        Assert.StartsWith("Find: ", screen.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("Find: ", screen.Text(1), StringComparison.Ordinal);
        Assert.NotEmpty(WindowFixture.MessagePosition(screen.Line(Height - 2)));
        Assert.Contains("F3 Next", screen.Text(Height - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F_shows_the_search_keys_on_the_hints_row_and_Enter_gives_the_focus_to_the_grid_with_the_open_bar_hints()
    {
        OpenedCsv file = Opened("data.csv", Small);

        var session = Run(file, 120, Height, (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey), (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", session.Screens[1].Text(Height - 1), StringComparison.Ordinal);
        // The bar stays open with the focus in the grid, so the hints are the ones the grid shows while the bar is open.
        Assert.StartsWith("Alt+N Count  F3 Next", session.Screens[2].Text(Height - 1), StringComparison.Ordinal);
    }
}
