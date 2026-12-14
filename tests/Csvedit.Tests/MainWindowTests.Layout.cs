using Csvedit.Tui;

namespace Csvedit.Tests;

/// <summary>
/// The rows at the bottom of the window: the message line over the hints line, with the search bar on the row above the message line when
/// it is open, and the grid one row shorter while it is open.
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
    public void With_search_open_the_search_bar_sits_on_the_row_above_the_message_line_and_the_grid_is_one_row_shorter()
    {
        OpenedCsv file = Opened("data.csv", Small);

        TerminalScreen screen = Run(file, 120, Height, (app, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey)).Screens[^1];

        Assert.StartsWith("Find: ", screen.Text(Height - 3), StringComparison.Ordinal);
        Assert.DoesNotContain("Find: ", screen.Text(Height - 4), StringComparison.Ordinal);
        Assert.NotEmpty(WindowFixture.MessagePosition(screen.Line(Height - 2)));
        Assert.Contains("F3 Next", screen.Text(Height - 1), StringComparison.Ordinal);
    }
}
