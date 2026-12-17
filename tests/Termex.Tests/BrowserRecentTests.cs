using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;

namespace Termex.Tests;

/// <summary>
/// Recent mode of the browser through its keys: the recent files in the list, the filter, Enter, Space, Del, Right and Left, the Esc steps, the keys
/// that change files and do nothing, the menu, the refresh, and the find row that Recent takes the place of.
/// </summary>
public sealed partial class BrowserViewTests
{
    // The state a Recent test runs with: the browser, the recent list, the collapsed folders it keeps, and the store file the list is saved to.
    private sealed record RecentFixture(Harness H, RecentFiles Recent, HashSet<string> Collapsed, string Store);

    // The folder of the recent files: docs with a.txt, b.txt and c.txt, which are the three recent files, most recent first.
    private static void SeedDocs(string root)
    {
        string docs = System.IO.Path.Combine(root, "docs");
        Directory.CreateDirectory(docs);
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt" }) Touch(System.IO.Path.Combine(docs, name));
    }

    private static string DocsOf(Harness h) => System.IO.Path.Combine(h.Root, "docs");

    private static string FileA(Harness h) => System.IO.Path.Combine(DocsOf(h), "a.txt");

    private static string FileB(Harness h) => System.IO.Path.Combine(DocsOf(h), "b.txt");

    private static string FileC(Harness h) => System.IO.Path.Combine(DocsOf(h), "c.txt");

    // The home folder of a test is one that does not exist, so that no path is shown as under it.
    private static string NoHome => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "termex-no-home");

    // Recent mode over the browser's folder, with the list's collapsed folders kept in the session's set.
    private static void ShowRecent(Harness h, RecentFiles? recent, HashSet<string> collapsed) =>
        h.Browser.ShowRecent(new RecentSession(recent, h.Root, NoHome, _ => null, File.Exists, Directory.Exists, collapsed));

    // Runs the body in a browser over the folder of SeedDocs, with the recent list of its three files and Recent mode shown over the browser's folder.
    // With inDocs, the browser lists docs first, so the groups' context is one folder up from the list. The store is deleted with the test.
    private static void RecentScenario(Func<RecentFixture, IEnumerable<bool>> body, int width = 120, int height = 24, bool inDocs = false)
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            Scenario(SeedDocs, Begin, width, height);

            IEnumerable<bool> Begin(Harness h)
            {
                if (inDocs)
                {
                    h.List.Open(DocsOf(h));
                    foreach (bool tick in WaitFor(() => h.List.Folder == DocsOf(h) && !h.List.IsLoading, "The docs folder")) yield return tick;
                }

                // The most recent file is added last, so that the list holds c.txt last.
                RecentFiles recent = RecentFiles.Load(store);
                foreach (string file in new[] { FileC(h), FileB(h), FileA(h) }) recent.Add(file);
                var collapsed = new HashSet<string>();
                ShowRecent(h, recent, collapsed);
                foreach (bool tick in body(new RecentFixture(h, recent, collapsed, store))) yield return tick;
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    // The entries of the list that are files, by name.
    private static string[] FileNames(FileListView list) => list.Entries.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToArray();

    // Whether some row of the screen contains the text.
    private static bool ScreenHas(Harness h, string text) => Enumerable.Range(0, h.App.Screen.Height).Any(row => Row(h, row).Contains(text, StringComparison.Ordinal));

    // Moves the cursor of the list to the named entry, with the list's keys, as CursorTo does for the folder's rows.
    private static void RecentCursorTo(Harness h, string name)
    {
        int guard = 0;
        while (h.List.Current?.Name != name)
        {
            Press(h, Key.CursorUp);
            Assert.True(++guard < 100, $"The cursor reaches {name}");
        }
    }

    [Fact]
    public void Recent_lists_the_recent_files_with_the_cursor_on_the_most_recent_one_and_a_status_that_counts_them()
    {
        RecentScenario(Body, width: 160);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.True(h.Browser.Active.IsRecent);
            Assert.Equal(FindMode.Given, h.List.SearchMode);
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
            Assert.Equal("Recent, 3 files", h.Browser.StatusLabel.Text);
            yield return true;

            Assert.True(h.Browser.Active.RecentRow.Visible);
            Assert.False(h.Path.Visible);
            Assert.Contains(FileA(h), Row(h, 0));
        }
    }

    [Fact]
    public void A_printable_key_in_the_list_starts_the_filter_and_the_rows_are_the_matching_files()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            yield return true;

            Assert.True(h.Browser.Active.RecentFilter.HasFocus);
            Assert.Equal("b", h.Browser.Active.RecentFilter.Text);
            Assert.Equal(["b.txt"], FileNames(h.List));
            Assert.Equal("Recent, 1 file", h.Browser.StatusLabel.Text);
            Assert.Equal(FileB(h), h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void A_filter_with_no_match_shows_its_own_empty_text()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Type(f.H, "zz");
            yield return true;

            Assert.Empty(FileNames(f.H.List));
            Assert.True(ScreenHas(f.H, "No recent file matches the filter."));
        }
    }

    [Fact]
    public void Down_and_Tab_in_the_filter_go_to_the_list_and_Esc_clears_the_filter_and_goes_to_the_list()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.Equal("b", h.Browser.Active.RecentFilter.Text);

            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.Browser.Active.RecentFilter.HasFocus);
            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.List.HasFocus);

            Type(h, "c");
            Press(h, Key.Esc);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.Equal(string.Empty, h.Browser.Active.RecentFilter.Text);
            Assert.True(h.Browser.Active.IsRecent);
            Assert.Equal(0, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Enter_in_the_filter_opens_the_first_match_and_ends_Recent()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.Enter);
            yield return true;

            Assert.Equal([FileB(h)], h.Host.Opened);
            Assert.False(h.Browser.Active.IsRecent);
            Assert.False(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Backspace_in_the_list_takes_the_last_character_of_the_filter()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "ab");
            Press(h, Key.CursorDown);
            Press(h, Key.Backspace);
            yield return true;

            Assert.Equal("a", h.Browser.Active.RecentFilter.Text);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Enter_on_a_file_opens_it_and_ends_Recent_with_the_folder_shown_again()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.Enter);
            yield return true;

            Assert.Equal([FileA(h)], h.Host.Opened);
            Assert.False(h.Browser.Active.IsRecent);
            Assert.False(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Enter_on_a_file_that_no_longer_exists_shows_the_error_and_Recent_stays()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            File.Delete(FileA(h));
            Press(h, Key.Enter);
            yield return true;

            Assert.Empty(h.Host.Opened);
            Assert.Equal([$"File no longer exists: {FileA(h)}"], h.Host.Errors);
            Assert.True(h.Browser.Active.IsRecent);
        }
    }

    [Fact]
    public void Enter_on_a_folder_row_shows_that_folder_and_ends_Recent()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorUp);
            Assert.Equal(DocsOf(h), h.List.Current?.FullPath);
            Press(h, Key.Enter);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.Equal(DocsOf(h), h.List.Folder);
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void Enter_on_the_group_row_shows_its_folder_from_another_folder()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.Equal(DocsOf(h), h.List.Folder);
            RecentCursorTo(h, "docs");
            yield return true;

            // The row above the docs folder is the group's: the browser's context, which is the root.
            Press(h, Key.CursorUp);
            Assert.Equal(RecentCursorKind.Group, RecentCursorKindOf(h));
            Press(h, Key.Enter);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    // The kind of the cursor's row in the active pane's Recent mode.
    private static RecentCursorKind RecentCursorKindOf(Harness h) => h.Browser.Active.CursorKind;

    [Fact]
    public void Space_pins_the_file_and_saves_the_list_and_the_cursor_stays_on_it()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.Space);
            yield return true;

            Assert.True(f.Recent.IsPinned(FileA(h)));
            Assert.True(RecentFiles.Load(f.Store).IsPinned(FileA(h)));
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void Space_on_a_folder_row_pins_the_folder()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorUp);
            Press(h, Key.Space);
            yield return true;

            Assert.True(RecentFiles.Load(f.Store).IsPinned(DocsOf(h)));
        }
    }

    [Fact]
    public void Space_on_a_group_row_does_nothing()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RecentCursorTo(h, "docs");
            Press(h, Key.CursorUp);
            Press(h, Key.Space);
            yield return true;

            Assert.Empty(f.Recent.Pinned);
            Assert.Empty(RecentFiles.Load(f.Store).Pinned);
        }
    }

    [Fact]
    public void Del_removes_the_file_from_the_list_and_saves_it_and_the_cursor_takes_its_place()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.Delete);
            yield return true;

            Assert.DoesNotContain(FileA(h), f.Recent.Files);
            Assert.DoesNotContain(FileA(h), RecentFiles.Load(f.Store).Files);
            // The docs folder has two files left, so it has no row, and the cursor keeps its index: the row that now holds it is c.txt.
            Assert.Equal(FileC(h), h.List.Current?.FullPath);
            Assert.Equal("Recent, 2 files", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void Right_on_a_file_previews_it_and_closing_the_preview_brings_Recent_back()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;

            Assert.False(h.Browser.Active.RecentRow.Visible);
            Assert.True(h.Browser.Active.IsRecent);

            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsPreviewing);
            Assert.True(h.Browser.Active.IsRecent);
            Assert.True(h.Browser.Active.RecentRow.Visible);
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void Left_collapses_a_folder_row_and_Right_expands_it_again()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            int expanded = h.List.Entries.Count;
            Press(h, Key.CursorUp);
            Press(h, Key.CursorLeft);
            yield return true;

            int collapsed = h.List.Entries.Count;
            Press(h, Key.CursorRight);
            yield return true;

            Assert.True(collapsed < expanded);
            Assert.Equal(expanded, h.List.Entries.Count);
        }
    }

    [Fact]
    public void A_collapsed_folder_stays_collapsed_when_Recent_is_shown_again()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorUp);
            Press(h, Key.CursorLeft);
            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.Contains(DocsOf(h), f.Collapsed);

            ShowRecent(h, f.Recent, f.Collapsed);
            yield return true;

            Assert.Equal(2, h.List.Entries.Count);
        }
    }

    [Fact]
    public void Esc_clears_the_filter_then_ends_Recent_then_the_browser_leaves()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.CursorDown);
            Press(h, Key.Esc);
            yield return true;

            Assert.True(h.Browser.Active.IsRecent);
            Assert.Equal(string.Empty, h.Browser.Active.RecentFilter.Text);

            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.Equal(0, h.Host.LeaveCount);

            Press(h, Key.Esc);
            yield return true;

            Assert.Equal(1, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Ctrl_L_and_Ctrl_F_end_Recent_before_they_do_their_own_work()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.True(h.Browser.FindRow.Visible);
            Assert.False(h.Browser.Active.RecentRow.Visible);

            ShowRecent(h, f.Recent, f.Collapsed);
            Press(h, Key.L.WithCtrl);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void The_keys_that_change_files_do_nothing_in_Recent()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            var asked = new List<string>();
            h.Browser.AskName = (title, _, _) => asked.Add(title);
            h.Browser.AskNewItem = (_, _, _) => asked.Add("New");
            h.Browser.Choose = (title, _, _, _) => asked.Add(title);
            foreach (Key key in new[] { Key.F2, Key.R.WithCtrl, Key.N.WithCtrl, Key.C.WithAlt, Key.M.WithAlt, Key.Delete.WithShift, Key.F5, Key.A.WithCtrl })
            {
                Press(h, key);
            }

            yield return true;

            Assert.Empty(asked);
            Assert.Empty(h.Host.Jobs);
            Assert.True(h.Browser.Active.IsRecent);
            Assert.Equal(3, f.Recent.Files.Count);
        }
    }

    [Fact]
    public void F6_does_not_split_the_browser_in_Recent()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.F6);
            yield return true;

            Assert.Null(h.Browser.Other);
            Assert.True(h.Browser.Active.IsRecent);
        }
    }

    [Fact]
    public void The_menu_of_a_file_has_open_pin_and_remove_and_that_of_a_folder_has_show_and_pin_but_no_remove()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            var menus = new List<string[]>();
            h.Browser.ShowMenu = (_, groups) => menus.Add(groups.SelectMany(group => group).Select(command => command.Name).ToArray());
            Press(h, Key.F10.WithShift);
            Press(h, Key.CursorUp);
            Press(h, Key.F10.WithShift);
            yield return true;

            string[] file = menus[0];
            string[] folder = menus[1];
            Assert.Contains("Open", file);
            Assert.Contains("Open with…", file);
            Assert.Contains("Pin", file);
            Assert.Contains("Remove from list", file);
            Assert.Contains("Show folder", folder);
            Assert.Contains("Pin", folder);
            Assert.DoesNotContain("Remove from list", folder);
        }
    }

    [Fact]
    public void Ctrl_Enter_opens_the_file_with_an_editor_of_the_choice_and_ends_Recent()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.Enter.WithCtrl);
            yield return true;

            Assert.Equal(FileA(h), h.Host.OpenedWith.Single().Path);
            Assert.False(h.Browser.Active.IsRecent);
        }
    }

    [Fact]
    public void Refreshing_the_browser_makes_the_recent_files_again_and_keeps_the_cursor()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            string added = System.IO.Path.Combine(DocsOf(h), "d.txt");
            Touch(added);
            f.Recent.Add(added);
            h.Browser.Refresh();
            yield return true;

            Assert.Equal("Recent, 4 files", h.Browser.StatusLabel.Text);
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void The_find_row_is_not_shown_and_has_no_text_after_Recent_is_shown_or_ended()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.F.WithCtrl);
            Type(h, "a");
            yield return true;

            ShowRecent(h, f.Recent, f.Collapsed);
            yield return true;

            Assert.False(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Browser.FindField.Text);

            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsRecent);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Browser.FindField.Text);
        }
    }

    [Fact]
    public void The_hints_of_Recent_name_its_keys()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            yield return true;

            int last = f.H.App.Screen.Height - 1;
            Assert.Contains("Enter Open", Row(f.H, last));
            Assert.Contains("Space Pin", Row(f.H, last));
            Assert.Contains("Del Remove", Row(f.H, last));
            Assert.Contains("Esc Close", Row(f.H, last));
        }
    }
}
