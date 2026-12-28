using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>
/// The find of the browser through its keys: the tree of results (Left and Right on the directory rows), the preview of a result, Enter on a folder
/// that narrows the search, Alt+Left and Alt+Right between the folders searched, Ctrl+D that hides a folder, and the marks and the hints of a find.
/// </summary>
public sealed partial class BrowserViewTests
{
    // A folder with three matches in docs and in src/Lib, one in misc, and one at the top. The query "x" matches the names only.
    private static void FindTree(string root)
    {
        string docs = System.IO.Path.Combine(root, "docs");
        string lib = System.IO.Path.Combine(root, "src", "Lib");
        Directory.CreateDirectory(docs);
        Directory.CreateDirectory(lib);
        Directory.CreateDirectory(System.IO.Path.Combine(root, "misc"));
        foreach (string name in new[] { "x1.txt", "x2.txt", "x3.txt" }) Touch(System.IO.Path.Combine(docs, name));
        foreach (string name in new[] { "x4.txt", "x5.txt", "x6.txt" }) Touch(System.IO.Path.Combine(lib, name));
        Touch(System.IO.Path.Combine(root, "misc", "x7.txt"));
        Touch(System.IO.Path.Combine(root, "x8.txt"));
    }

    // Types the query, waits for the search to finish with the rows it gives, and moves the focus to the list with Enter.
    private static IEnumerable<bool> FindX(Harness h, int rows)
    {
        Press(h, Key.F.WithCtrl);
        Type(h, "x");
        foreach (bool tick in WaitFor(() => h.List.IsSearching && !h.List.IsSearchRunning && h.List.FoundEntries.Count == rows, "The search")) yield return tick;
        Press(h, Key.Enter);
        yield return true;
        Assert.True(h.List.HasFocus);
    }

    [Fact]
    public void Left_and_Right_on_a_directory_row_collapse_and_expand_it_and_never_change_the_folder()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            Press(h, Key.CursorLeft);
            yield return true;
            Assert.DoesNotContain("x1.txt", Names(h.List));
            Assert.Equal(h.Root, h.List.Folder);

            Press(h, Key.CursorRight);
            yield return true;
            Assert.Contains("x1.txt", Names(h.List));
            Assert.Equal(h.Root, h.List.Folder);
            Assert.True(h.Browser.FindRow.Visible);
        }
    }

    [Fact]
    public void Right_on_a_file_shows_its_preview_and_Left_closes_it_without_changing_the_folder()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "x8.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => !h.List.Visible, "The preview")) yield return tick;
            Assert.Equal(System.IO.Path.Combine(h.Root, "x8.txt"), h.Browser.CurrentPath);
            Press(h, Key.CursorLeft);
            foreach (bool tick in WaitFor(() => h.List.Visible, "The list")) yield return tick;
            Assert.Equal(h.Root, h.List.Folder);
            Assert.True(h.List.IsSearching);
        }
    }

    [Fact]
    public void Enter_on_a_directory_row_narrows_the_search_and_Alt_Left_and_Alt_Right_go_between_the_folders_searched()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            Press(h, Key.Enter);
            string docs = System.IO.Path.Combine(h.Root, "docs");
            foreach (bool tick in WaitFor(() => h.List.SearchScope == docs && !h.List.IsSearchRunning, "The narrowed search")) yield return tick;
            Assert.Equal(["x1.txt", "x2.txt", "x3.txt"], h.List.FoundEntries.Select(entry => entry.Name).Order());
            Assert.Equal("x", h.Find.Text);
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Contains("in docs", Row(h, 0));

            Press(h, Key.CursorLeft.WithAlt);
            foreach (bool tick in WaitFor(() => h.List.SearchScope == h.Root && !h.List.IsSearchRunning, "The folder searched before")) yield return tick;
            Assert.Contains("docs", Names(h.List));

            Press(h, Key.CursorRight.WithAlt);
            foreach (bool tick in WaitFor(() => h.List.SearchScope == docs && !h.List.IsSearchRunning, "The folder searched after")) yield return tick;
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Ctrl_D_on_a_directory_row_hides_the_folder_from_the_find_and_does_nothing_on_a_file()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            Press(h, Key.D.WithCtrl);
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && h.List.FoundEntries.Count == 6, "The search without the folder")) yield return tick;
            Assert.DoesNotContain("docs", Names(h.List));
            Assert.DoesNotContain("x1.txt", Names(h.List));
            Assert.Contains("x7.txt", Names(h.List));

            Press(h, Key.Home);
            CursorTo(h, "x8.txt");
            Press(h, Key.D.WithCtrl);
            Assert.Equal(6, h.List.FoundEntries.Count);
            Assert.Equal("x8.txt", h.List.Current!.Name);
        }
    }

    [Fact]
    public void Space_on_a_directory_row_marks_the_folder_and_the_status_counts_it()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            Press(h, Key.Space);
            yield return true;
            FolderEntry selected = Assert.Single(h.List.Selected);
            Assert.Equal(System.IO.Path.Combine(h.Root, "docs"), selected.FullPath);
            Assert.True(selected.IsFolder);
            Assert.Contains("1 marked", Row(h, 0));
        }
    }

    [Fact]
    public void The_hints_and_the_palette_show_the_find_keys_while_a_search_runs()
    {
        Scenario(FindTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "docs");
            yield return true;

            // The find's hints name its keys; hiding a folder is in the palette, which the hints do not repeat.
            Assert.StartsWith("Space Mark  ^B Pin  ^X Unlist  Alt+0 Fold   ", Row(h, h.App.Screen.Height - 1), StringComparison.Ordinal);

            IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
            Assert.Contains(commands, command => command.Name == "Hide folder from the search");
        }
    }

    [Fact]
    public void Up_on_the_first_row_returns_to_the_name_find_field_with_its_text_and_no_selection()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            Press(h, Key.Home);
            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.FindField.HasFocus);
            Assert.Equal("x", h.Browser.FindField.Text);

            // Typing goes on the text: a selection would have replaced it.
            Type(h, "1");
            yield return true;
            Assert.Equal("x1", h.Browser.FindField.Text);
        }
    }

    [Fact]
    public void Up_from_a_lower_row_only_moves_the_cursor_and_the_focus_stays_in_the_list()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            Press(h, Key.Home);
            string first = h.List.Current!.FullPath;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorUp);
            yield return true;

            Assert.True(h.List.HasFocus);
            Assert.False(h.Browser.FindField.HasFocus);
            Assert.Equal(first, h.List.Current!.FullPath);
        }
    }

    [Fact]
    public void Up_with_no_rows_returns_to_the_name_find_field()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "zzz");
            foreach (bool tick in WaitFor(() => h.List.SearchTerms == "zzz" && !h.List.IsSearchRunning, "The empty search")) yield return tick;
            Assert.Empty(h.List.FoundEntries);
            Press(h, Key.Enter);
            yield return true;
            Assert.True(h.List.HasFocus);

            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.FindField.HasFocus);
            Assert.Equal("zzz", h.Browser.FindField.Text);
        }
    }

    [Fact]
    public void Shift_Up_on_the_first_row_does_not_leave_the_list()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            Press(h, Key.Home);
            Press(h, Key.CursorUp.WithShift);
            yield return true;

            Assert.True(h.List.HasFocus);
            Assert.False(h.Browser.FindField.HasFocus);
        }
    }

    [Fact]
    public void Up_in_a_plain_listing_does_nothing()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Press(h, Key.Home);
            Press(h, Key.CursorUp);
            yield return true;

            Assert.True(h.List.HasFocus);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.False(h.List.IsSearching);
        }
    }

    [Fact]
    public void Alt_0_folds_and_unfolds_the_find_from_its_list_and_its_field_and_does_nothing_in_a_listing()
    {
        Scenario(FindTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.False(h.List.IsSearching);
            Assert.False(h.Browser.FindRow.Visible);

            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.True(h.List.IsAnyCollapsed);
            Assert.DoesNotContain("x1.txt", Names(h.List));

            // The menu names the command Alt+0 does now, and the other has no key.
            IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
            Assert.Equal("Alt+0", commands.Single(command => command.Name == "Expand all").KeyText);
            Assert.Equal(string.Empty, commands.Single(command => command.Name == "Collapse all").KeyText);

            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.False(h.List.IsAnyCollapsed);
            Assert.Contains("x1.txt", Names(h.List));

            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(h.Browser.FindField.HasFocus);
            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.True(h.List.IsAnyCollapsed);
            Assert.True(h.Browser.FindField.HasFocus);
        }
    }

    [Fact]
    public void The_hints_of_the_name_find_follow_the_focus_between_its_field_and_its_list()
    {
        Scenario(FindTree, Body, width: 120, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.StartsWith("^B Pin  Alt+0 Fold   ", Row(h, last), StringComparison.Ordinal);

            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.StartsWith("Space Mark  ^B Pin  ^X Unlist  Alt+0 Fold   ", Row(h, last), StringComparison.Ordinal);
            Assert.EndsWith("Alt+T Tabs", Row(h, last).TrimEnd());

            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.FindField.HasFocus);
            Assert.StartsWith("^B Pin  Alt+0 Fold   ", Row(h, last), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_name_search_that_ends_while_a_preview_shows_closes_the_find_row_so_the_text_does_not_come_back_with_the_listing()
    {
        Scenario(FindTree, Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in FindX(h, rows: 10)) yield return tick;
            CursorTo(h, "x8.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => !h.List.Visible, "The preview")) yield return tick;
            Assert.False(h.Browser.FindRow.Visible);

            // The search ends while the preview shows, as a Reveal of the active file does.
            h.List.EndFind();
            yield return true;
            Assert.Equal(string.Empty, h.Find.Text);

            Press(h, Key.CursorLeft);
            foreach (bool tick in WaitFor(() => h.List.Visible, "The list")) yield return tick;
            yield return true;
            Assert.False(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);
            Assert.False(h.List.IsSearching);
            Assert.DoesNotContain("Find: ", Row(h, 2));
            Assert.Equal(2, h.List.FrameToScreen().Y);

            // With no find row, Ctrl+F starts an empty find, as it does on a listing that never had one.
            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);
        }
    }
}
