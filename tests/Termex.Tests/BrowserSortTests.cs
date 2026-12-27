using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>The sort of a browser's list: the sort menu of Alt+S, the Name header's text for the sort by Type, and where the sort menu is offered.</summary>
public sealed partial class BrowserViewTests
{
    // The items of the sort menu, which Alt+S opens under the Name header. The menu is replaced by the test, so nothing is shown.
    private static List<PaletteCommand> SortMenu(Harness h)
    {
        List<PaletteCommand>? items = null;
        h.Browser.ShowMenu = (_, groups) => items = groups.Single().ToList();
        Press(h, Key.S.WithAlt);
        return items ?? throw new InvalidOperationException("The sort menu was not shown.");
    }

    [Fact]
    public void Alt_S_opens_the_sort_menu_with_the_four_columns_and_a_dot_on_the_one_sorted_by()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = SortMenu(h);
            yield return true;
            Assert.Equal(["● Name", "  Type", "  Size", "  Modified"], menu.Select(command => command.Name));
            Assert.Equal(["▲", string.Empty, string.Empty, string.Empty], menu.Select(command => command.KeyText));
        }
    }

    [Fact]
    public void Choosing_Type_sorts_by_the_extension_and_the_header_says_so_and_choosing_it_again_reverses_the_order()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.md"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = SortMenu(h);
            yield return true;
            menu.Single(command => command.Name == "  Type").Execute!();
            yield return true;
            Assert.Equal(FolderSortColumn.Type, h.List.SortColumn);
            Assert.True(h.List.SortAscending);
            Assert.Contains("  Name (Type) ▲", Row(h, 2));

            List<PaletteCommand> again = SortMenu(h);
            yield return true;
            Assert.Equal(["  Name", "● Type", "  Size", "  Modified"], again.Select(command => command.Name));
            Assert.Equal(["", "▲", "", ""], again.Select(command => command.KeyText));
            again[1].Execute!();
            yield return true;
            Assert.False(h.List.SortAscending);
            Assert.Contains("  Name (Type) ▼", Row(h, 2));
        }
    }

    [Fact]
    public void Alt_S_opens_the_sort_menu_in_a_temporary_browser_too()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, prepare: h => h.Browser.IsTemporary = true);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = SortMenu(h);
            yield return true;
            Assert.Equal(["● Name", "  Type", "  Size", "  Modified"], menu.Select(command => command.Name));
        }
    }

    [Fact]
    public void Alt_S_does_nothing_during_a_name_find_and_the_context_menu_has_no_sort_item_there()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "a");
            foreach (bool tick in WaitFor(() => h.List.IsSearching && !h.List.IsSearchRunning, "The search")) yield return tick;
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);

            bool shown = false;
            h.Browser.ShowMenu = (_, _) => shown = true;
            Press(h, Key.S.WithAlt);
            yield return true;
            Assert.False(shown);
            Assert.DoesNotContain("Sort by…", MenuNames(h));
        }
    }

    [Fact]
    public void The_sort_menu_is_also_the_sort_by_item_of_the_palette()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = MenuOf(h, "Sort by…");
            yield return true;
            Assert.Equal(["● Name", "  Type", "  Size", "  Modified"], menu.Select(command => command.Name));
        }
    }
}
