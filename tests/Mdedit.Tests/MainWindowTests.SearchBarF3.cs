using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// F3 with the search bar closed: it opens the bar and goes to the match. A match that the bar would hide, on the last row of the view, is brought
/// to the middle, in view mode and in edit mode; a match that stays on the screen does not scroll.
/// </summary>
public sealed partial class MainWindowTests
{
    /// <summary>
    /// Forty list items, one row each, and the item <paramref name="matchItem"/> holds the match. With the bar closed the view has ten rows, so item
    /// 10 is its last row, the one the bar pushes out of the view when it opens.
    /// </summary>
    private static string ListItems(int matchItem) =>
        string.Concat(Enumerable.Range(1, 40).Select(number => number == matchItem ? $"- item {number} web\n" : $"- item {number}\n"));

    [Fact]
    public void F3_with_the_bar_closed_brings_a_match_on_the_last_row_to_the_middle_of_the_view()
    {
        OpenedFile file = Opened("items.md", ListItems(10));

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "web"),
            (_, window) => window.NewKeyDownEvent(Key.Esc),
            (_, window) => window.NewKeyDownEvent(Key.F3));

        // Closed, the match is the view's last row; the bar would take the top row and hide it, so it is centred. The view has nine rows under the bar.
        Assert.Equal(9, session.Screens[3].RowOf("item 10 web"));
        Assert.Equal(5, session.Screens[^1].RowOf("item 10 web"));
    }

    [Fact]
    public void F3_with_the_bar_closed_does_not_scroll_a_match_that_stays_on_the_screen()
    {
        OpenedFile file = Opened("items.md", ListItems(3));

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "web"),
            (_, window) => window.NewKeyDownEvent(Key.Esc),
            (_, window) => window.NewKeyDownEvent(Key.F3));

        // The match is the third row and stays on the screen under the bar, so the top item is still the first one, on the row under the bar.
        TerminalScreen screen = session.Screens[^1];
        Assert.Equal(1, screen.RowOf("item 1"));
        Assert.Equal(3, screen.RowOf("item 3 web"));
    }

    [Fact]
    public void F3_in_edit_mode_with_the_bar_closed_brings_a_match_on_the_last_row_to_the_middle_of_the_editor()
    {
        OpenedFile file = Opened("items.md", ListItems(10));

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "web"),
            (_, window) => window.NewKeyDownEvent(Key.Esc),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.F3));

        Assert.Equal(9, session.Screens[^2].RowOf("- item 10 web"));
        Assert.Equal(5, session.Screens[^1].RowOf("- item 10 web"));
    }
}
