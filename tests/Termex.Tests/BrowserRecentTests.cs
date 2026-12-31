using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Termex.Tests;

/// <summary>
/// The name find of the browser through its keys, with the recent files it lists above the names it finds: the field and the list keys, the header that
/// names the cursor's row, the pin, the removal, the menu, the opening, the Esc steps, the file operations on recent and found rows, and the status and hints.
/// </summary>
public sealed partial class BrowserViewTests
{
    // The state a find test runs with: the browser, the recent list, the collapsed folders it keeps, and the store file the list is saved to.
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

    // Runs the body in a browser over the folder of SeedDocs, with the recent list of its three files, and the name find open. The host gives the list's
    // session for any folder. With inDocs, the browser lists docs first, so the groups' context is docs. The store is deleted with the test.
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

                // The most recent file is added last, so that the list holds a.txt first.
                RecentFiles recent = RecentFiles.Load(store);
                foreach (string file in new[] { FileC(h), FileB(h), FileA(h) }) recent.Add(file);
                var collapsed = new HashSet<string>(PathComparison.Comparer);
                h.Host.Recent = folder => new RecentSession(recent, folder, NoHome, _ => null, File.Exists, Directory.Exists, collapsed);
                Press(h, Key.F.WithCtrl);
                yield return true;
                foreach (bool tick in body(new RecentFixture(h, recent, collapsed, store))) yield return tick;
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    // The file names of the list, in order, as the rows show them: the recent files and the found files, without the folders.
    private static string[] FileNames(FileListView list) => list.Entries.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToArray();

    // The names of the files the search found, below its header. A recent file that the search also finds is not listed twice, so it is not here.
    private static string[] FoundFileNames(Harness h) => h.List.FoundEntries.Where(entry => !entry.IsFolder).Select(entry => entry.Name).ToArray();

    // Whether some row of the screen contains the text.
    private static bool ScreenHas(Harness h, string text) => Enumerable.Range(0, h.App.Screen.Height).Any(row => Row(h, row).Contains(text, StringComparison.Ordinal));

    // Takes the focus from the find's field to the list, as Tab does, so that the list's keys act on its rows. A list that has the focus is left as it is.
    private static void ToList(Harness h)
    {
        if (h.Browser.Active.FindField.HasFocus) Press(h, Key.Tab);
        Assert.True(h.List.HasFocus, "The list has the focus");
    }

    // Moves the cursor of the list to the named entry, up or down, with the list's keys. The focus is given to the list first.
    private static void RecentCursorTo(Harness h, string name)
    {
        ToList(h);
        int guard = 0;
        bool up = true;
        while (h.List.Current?.Name != name)
        {
            FolderEntry? before = h.List.Current;
            Press(h, up ? Key.CursorUp : Key.CursorDown);
            if (h.List.Current == before)
            {
                // The top is reached when Up does not move, and then the row is below it.
                up = false;
            }

            Assert.True(++guard < 100, $"The cursor reaches {name}");
        }
    }

    [Fact]
    public void Ctrl_F_lists_the_recent_files_with_the_cursor_on_the_most_recent_and_a_status_that_counts_them()
    {
        RecentScenario(Body, width: 160);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.True(h.Browser.Active.IsNameFind);
            Assert.Equal(FindMode.Name, h.List.SearchMode);
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
            Assert.Equal("Recent, 3 files", h.Browser.StatusLabel.Text);
            yield return true;

            Assert.True(h.Browser.FindRow.Visible);
            Assert.False(h.Path.Visible);
            Assert.True(h.Browser.Active.PreviewHeaderView.Visible);
            Assert.Contains(FileA(h), Row(h, 0));
        }
    }

    [Fact]
    public void The_recent_rows_are_the_files_under_their_folder_with_its_group_header_first()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            yield return true;

            // The group's header names the context, which is the browser's folder, and the docs folder is one level below it.
            Assert.Equal(["header", "docs", "a.txt", "b.txt", "c.txt"], h.List.GivenEntries.Select(entry => entry.IsFolder ? (entry.FullPath == h.Root ? "header" : Path.GetFileName(entry.FullPath)) : entry.Name));
        }
    }

    [Fact]
    public void Ctrl_F_while_the_find_is_open_takes_the_focus_to_its_field()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);

            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.True(h.Browser.Active.FindField.HasFocus);
            Assert.True(h.Browser.Active.IsNameFind);
        }
    }

    [Fact]
    public void While_the_find_is_open_the_header_names_the_cursor_row_and_Ctrl_L_closes_the_find_and_edits_the_path()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            yield return true;
            Assert.Equal(FileB(h), h.List.Current?.FullPath);
            Assert.Contains(FileB(h), Row(h, 0));

            Press(h, Key.L.WithCtrl);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.Path.Text);
        }
    }

    [Fact]
    public void Alt_F_from_the_name_find_shows_the_path_row_again_for_the_find_in_files()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.F.WithAlt);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.True(h.Path.Visible);
            Assert.True(h.Browser.ContentFind.Visible);
        }
    }

    [Fact]
    public void Typing_in_the_list_goes_to_the_field_and_the_results_are_the_matching_recent_files()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;

            Assert.True(h.Browser.Active.FindField.HasFocus);
            Assert.Equal("b", h.Browser.Active.FindField.Text);
            Assert.Equal(["b.txt"], FileNames(h.List));
            Assert.Equal("1 recent, 0 found", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void A_typed_word_with_results_lists_the_recent_row_then_the_found_header_and_the_found_files()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;

            // a.txt is a recent file, so it is the owner's row, and the search finds nothing else of that name.
            Assert.Equal(["a.txt"], FileNames(h.List));
            Assert.Empty(FoundFileNames(h));
            Assert.Equal("1 recent, 0 found", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void Down_in_the_field_keeps_the_cursor_and_gives_the_list_the_focus()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            int before = h.List.Entries.ToList().IndexOf(h.List.Current!);
            Assert.True(h.Browser.Active.FindField.HasFocus);
            Press(h, Key.CursorDown);
            yield return true;

            Assert.True(h.List.HasFocus);
            Assert.Equal(before, h.List.Entries.ToList().IndexOf(h.List.Current!));
        }
    }

    [Fact]
    public void Tab_in_the_field_gives_the_list_the_focus_without_moving_the_cursor()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            FolderEntry? before = h.List.Current;
            Press(h, Key.Tab);
            yield return true;

            Assert.True(h.List.HasFocus);
            Assert.Equal(before, h.List.Current);
        }
    }

    [Fact]
    public void Enter_in_the_field_opens_the_cursor_row_and_the_find_stays_when_it_has_text()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.Enter);
            yield return true;

            Assert.Equal([FileB(h)], h.Host.Opened);
            Assert.True(h.Browser.Active.IsNameFind);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Backspace_in_the_list_takes_the_last_character_of_the_field_and_keeps_the_focus_in_the_list()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "ab");
            Press(h, Key.CursorDown);
            Press(h, Key.Backspace);
            yield return true;

            Assert.Equal("a", h.Browser.Active.FindField.Text);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void A_printable_key_in_the_list_goes_to_the_end_of_the_field_and_takes_the_focus()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorDown);
            Type(h, "a");
            yield return true;

            Assert.True(h.Browser.Active.FindField.HasFocus);
            Assert.Equal("a", h.Browser.Active.FindField.Text);
        }
    }

    [Fact]
    public void Space_marks_the_cursor_row_in_the_find_and_does_not_type_into_the_field()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            ToList(h);
            Press(h, Key.Space);
            yield return true;

            Assert.Equal(1, h.List.MarkedCount);
            Assert.Equal(string.Empty, h.Browser.Active.FindField.Text);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Space_marks_a_found_file_as_it_marks_a_recent_file()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Touch(System.IO.Path.Combine(DocsOf(h), "d.txt"));
            Type(h, "d");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length > 0, "The found file")) yield return tick;

            ToList(h);
            CursorTo(h, "d.txt");
            ToList(h);
            Press(h, Key.Space);
            yield return true;

            Assert.Equal(1, h.List.MarkedCount);
            Assert.Equal("d", h.Browser.Active.FindField.Text);
        }
    }

    [Fact]
    public void Enter_on_a_recent_file_opens_it_and_the_empty_find_closes()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.Enter);
            yield return true;

            Assert.Equal([FileA(h)], h.Host.Opened);
            Assert.False(h.Browser.Active.IsNameFind);
            Assert.False(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Enter_on_a_recent_file_that_no_longer_exists_shows_the_error_and_the_find_stays()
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
            Assert.True(h.Browser.Active.IsNameFind);
        }
    }

    [Fact]
    public void Open_in_the_menu_with_several_marked_files_in_an_empty_find_opens_them_all()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            ToList(h);
            Press(h, Key.Space);
            yield return true;
            Assert.Equal(2, h.List.MarkedCount);

            // The first file closes the empty find, so the second is opened after the find is gone, and both are opened in order.
            RunCommand(h, "Open");
            yield return true;

            Assert.Equal(2, h.Host.Opened.Count);
            Assert.Equal(FileA(h), h.Host.Opened[0]);
            Assert.Equal(FileB(h), h.Host.Opened[1]);
        }
    }

    [Fact]
    public void Open_in_the_menu_with_several_marked_files_opens_none_when_one_of_them_is_missing()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            File.Delete(FileB(h));
            ToList(h);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            ToList(h);
            Press(h, Key.Space);
            RunCommand(h, "Open");
            yield return true;

            Assert.Empty(h.Host.Opened);
            Assert.Equal([$"File no longer exists: {FileB(h)}"], h.Host.Errors);
        }
    }

    [Fact]
    public void Enter_opens_only_the_cursor_file_when_files_are_marked_as_in_a_listing()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Enter);
            yield return true;

            Assert.Equal([FileB(h)], h.Host.Opened);
        }
    }

    [Fact]
    public void Enter_on_a_recent_folder_row_shows_that_folder_and_ends_the_find()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RecentCursorTo(h, Path.GetFileName(DocsOf(h)));
            Press(h, Key.Enter);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.Equal(DocsOf(h), h.List.Folder);
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void Enter_on_the_group_header_shows_its_folder_and_ends_the_find()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.Equal(DocsOf(h), h.List.Folder);
            ToList(h);
            yield return true;

            // The browser is in docs, so the group's folder is docs and its header is the first row, above the files.
            Press(h, Key.CursorUp);
            Assert.True(h.List.CurrentIsHeader);
            Press(h, Key.Enter);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.Equal(DocsOf(h), h.List.Folder);
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void Show_folder_from_the_menu_of_a_header_shows_its_folder_and_ends_the_find()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.CursorUp);
            Assert.True(h.List.CurrentIsHeader);
            RunCommand(h, "Show folder");
            yield return true;

            Assert.Equal(DocsOf(h), h.List.Folder);
            Assert.False(h.Browser.Active.IsNameFind);
        }
    }

    [Fact]
    public void Ctrl_B_on_a_recent_file_pins_it_saves_the_list_and_the_cursor_stays_on_it()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.True(f.Recent.IsPinned(FileA(h)));
            Assert.True(RecentFiles.Load(f.Store).IsPinned(FileA(h)));
            Assert.Equal(FileA(h), h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void Ctrl_B_on_a_folder_row_pins_the_folder()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RecentCursorTo(h, Path.GetFileName(DocsOf(h)));
            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.True(RecentFiles.Load(f.Store).IsPinned(DocsOf(h)));
        }
    }

    [Fact]
    public void Ctrl_B_on_a_header_does_nothing()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToHeader(h);
            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.Empty(f.Recent.Pinned);
            Assert.Empty(RecentFiles.Load(f.Store).Pinned);
        }
    }

    [Fact]
    public void Ctrl_B_on_a_found_file_adds_it_to_the_recent_files_and_pins_it()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            string added = System.IO.Path.Combine(DocsOf(h), "d.txt");
            Touch(added);
            Type(h, "d");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length > 0, "The found file")) yield return tick;

            CursorTo(h, "d.txt");
            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.Contains(added, f.Recent.Files);
            Assert.True(f.Recent.IsPinned(added));
            Assert.True(RecentFiles.Load(f.Store).IsPinned(added));
        }
    }

    [Fact]
    public void Ctrl_B_in_the_field_with_the_caret_at_the_end_pins_the_cursor_row()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.True(h.Browser.FindField.HasFocus);
            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.True(f.Recent.IsPinned(FileA(h)));
            Assert.True(h.Browser.FindField.HasFocus);
        }
    }

    [Fact]
    public void Ctrl_B_in_the_field_with_the_caret_in_the_middle_of_the_text_pins_the_cursor_row()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a.txt");
            Press(h, Key.CursorLeft);
            yield return true;
            Assert.Equal(FileA(h), h.List.Current?.FullPath);

            Press(h, Key.B.WithCtrl);
            yield return true;

            Assert.True(f.Recent.IsPinned(FileA(h)));
            Assert.Equal("a.txt", h.Browser.FindField.Text);
        }
    }

    [Fact]
    public void Alt_P_does_nothing_in_the_find()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.P.WithAlt);
            yield return true;

            Assert.Empty(f.Recent.Pinned);
            Assert.Empty(RecentFiles.Load(f.Store).Pinned);
        }
    }

    [Fact]
    public void Ctrl_X_in_the_list_removes_the_cursor_row_from_the_recent_files_and_repeats_on_the_next_row()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.X.WithCtrl);
            yield return true;

            Assert.DoesNotContain(FileA(h), f.Recent.Files);
            Assert.Equal(2, RecentFiles.Load(f.Store).Files.Count);
            Assert.Equal(2, h.List.GivenEntries.Count(entry => !entry.IsFolder));

            Press(h, Key.X.WithCtrl);
            yield return true;

            Assert.Single(f.Recent.Files);
            Assert.Single(RecentFiles.Load(f.Store).Files);
        }
    }

    [Fact]
    public void Ctrl_X_in_the_field_cuts_the_text_and_leaves_the_recent_files()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a.txt");
            Press(h, Key.Home.WithShift);
            yield return true;
            Press(h, Key.X.WithCtrl);
            yield return true;

            Assert.Equal(string.Empty, h.Browser.FindField.Text);
            Assert.True(h.Browser.FindField.HasFocus);
            Assert.Equal(3, f.Recent.Files.Count);
        }
    }

    [Fact]
    public void Ctrl_X_on_a_found_file_or_a_folder_does_nothing()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Touch(Path.Combine(DocsOf(h), "d.txt"));
            Type(h, "d");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length > 0, "The found file")) yield return tick;

            RecentCursorTo(h, "d.txt");
            Press(h, Key.X.WithCtrl);
            yield return true;
            Assert.Equal(3, f.Recent.Files.Count);
            Assert.Contains("d.txt", FoundFileNames(h));

            h.Browser.FindField.Text = "docs";
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && h.List.FoundEntries.Any(entry => entry.IsFolder && entry.Name == "docs"), "The found folder")) yield return tick;

            RecentCursorTo(h, "docs");
            Press(h, Key.X.WithCtrl);
            yield return true;
            Assert.Equal(3, f.Recent.Files.Count);
            Assert.Equal("docs", h.List.Current?.Name);
        }
    }

    [Fact]
    public void The_pin_and_remove_commands_name_their_keys_Ctrl_B_and_Ctrl_X()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            yield return true;

            IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
            Assert.Equal("^B", commands.Single(command => command.Name == "Pin").KeyText);
            Assert.Equal("^X", commands.Single(command => command.Name == "Remove from recent files").KeyText);
        }
    }

    [Fact]
    public void Alt_0_in_the_find_keeps_a_folder_collapsed_for_the_process_when_it_is_not_listed()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            string unlisted = Path.Combine(h.Root, "elsewhere");
            f.Collapsed.Add(unlisted);
            Assert.True(h.List.CanCollapseAll);

            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.True(h.List.IsAnyCollapsed);

            Press(h, Key.D0.WithAlt);
            yield return true;
            Assert.False(h.List.IsAnyCollapsed);
            Assert.Contains(unlisted, f.Collapsed);
        }
    }

    [Fact]
    public void Remove_from_recent_files_in_the_menu_removes_the_file_from_the_list_and_saves_it()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RunCommand(h, "Remove from recent files");
            yield return true;

            Assert.DoesNotContain(FileA(h), f.Recent.Files);
            Assert.DoesNotContain(FileA(h), RecentFiles.Load(f.Store).Files);
            Assert.Equal(FileC(h), h.List.Current?.FullPath);
            Assert.Equal("Recent, 2 files", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void The_menu_of_a_recent_file_has_pin_and_remove_and_that_of_a_folder_has_show_and_pin_but_no_remove()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            var menus = new List<string[]>();
            h.Browser.ShowMenu = (_, groups) => menus.Add(groups.SelectMany(group => group).Select(command => command.Name).ToArray());
            ToList(h);
            Press(h, Key.F10);
            RecentCursorTo(h, Path.GetFileName(DocsOf(h)));
            ToList(h);
            Press(h, Key.F10);
            yield return true;

            string[] file = menus[0];
            string[] folder = menus[1];
            Assert.Contains("Open", file);
            Assert.Contains("Pin", file);
            Assert.Contains("Remove from recent files", file);
            // In an empty find Enter shows a folder row already, so the menu does not repeat it: Show folder is for headers and for the find's words.
            Assert.DoesNotContain("Show folder", folder);
            Assert.Contains("Pin", folder);
            Assert.DoesNotContain("Remove from recent files", folder);
        }
    }

    [Fact]
    public void The_menu_of_a_header_offers_show_folder_and_no_pin_hide_rename_or_delete()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            var menus = new List<string[]>();
            h.Browser.ShowMenu = (_, groups) => menus.Add(groups.SelectMany(group => group).Select(command => command.Name).ToArray());
            ToList(h);
            Press(h, Key.CursorUp);
            Assert.True(h.List.CurrentIsHeader);
            ToList(h);
            Press(h, Key.F10);
            yield return true;

            string[] header = menus[0];
            Assert.Contains("Show folder", header);
            Assert.DoesNotContain("Pin", header);
            Assert.DoesNotContain("Unpin", header);
            Assert.DoesNotContain("Hide folder", header);
            Assert.DoesNotContain("Rename", header);
            Assert.DoesNotContain("Delete", header);
        }
    }

    [Fact]
    public void Ctrl_Enter_opens_the_file_with_an_editor_of_the_choice_and_the_empty_find_closes()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToList(h);
            Press(h, Key.Enter.WithCtrl);
            yield return true;

            Assert.Equal(FileA(h), h.Host.OpenedWith.Single().Path);
            Assert.False(h.Browser.Active.IsNameFind);
        }
    }

    [Fact]
    public void Esc_in_the_field_clears_its_text_and_keeps_the_find_open_with_the_focus_in_the_field()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.Esc);
            yield return true;

            Assert.Equal(string.Empty, h.Browser.Active.FindField.Text);
            Assert.True(h.Browser.Active.IsNameFind);
            Assert.True(h.Browser.Active.FindField.HasFocus);
        }
    }

    [Fact]
    public void Esc_twice_from_a_typed_find_ends_it_and_a_third_Esc_stays_in_the_browser()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            Press(h, Key.CursorDown);
            Press(h, Key.Esc);
            yield return true;

            Assert.True(h.Browser.Active.IsNameFind);
            Assert.Equal(string.Empty, h.Browser.Active.FindField.Text);

            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.Equal(0, h.Host.LeaveCount);

            Press(h, Key.Esc);
            yield return true;

            Assert.Equal(0, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Esc_in_the_list_with_an_empty_find_closes_it_and_the_list_has_the_focus()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.CursorDown);
            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Ctrl_L_closes_the_find_before_the_path_takes_the_focus()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Press(h, Key.L.WithCtrl);
            yield return true;

            Assert.False(h.Browser.Active.IsNameFind);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void The_keys_that_change_files_act_the_same_on_a_recent_row_and_on_a_found_row()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Touch(System.IO.Path.Combine(DocsOf(h), "d.txt"));
            Type(h, "d");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length > 0, "The found file")) yield return tick;

            // The rename asks for a name on a found row, and on a recent row of the next find, with the same keys.
            var asked = new List<string>();
            h.Browser.AskName = (title, _, done) => { asked.Add(title); done(null); };
            ToList(h);
            CursorTo(h, "d.txt");
            Press(h, Key.R.WithCtrl);
            Assert.Single(asked);

            Press(h, Key.Esc);
            Press(h, Key.Esc);
            Press(h, Key.F.WithCtrl);
            yield return true;

            ToList(h);
            CursorTo(h, "a.txt");
            Press(h, Key.F2);
            yield return true;

            Assert.Equal(2, asked.Count);
        }
    }

    [Fact]
    public void A_folder_in_both_the_recent_part_and_the_found_part_is_listed_in_each()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            // The three files are not recent files, so the search finds them in docs, which has a node of its own in the results, as it has in the owner's rows.
            foreach (string name in new[] { "tdoc1.txt", "tdoc2.txt", "tdoc3.txt" }) Touch(System.IO.Path.Combine(DocsOf(h), name));
            Type(h, "t");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length == 3, "The found files")) yield return tick;

            Assert.Contains(h.List.GivenEntries, entry => entry.IsFolder && entry.Name == "docs");
            Assert.Contains(h.List.FoundEntries, entry => entry.IsFolder && entry.Name == "docs");
        }
    }

    [Fact]
    public void A_recent_file_that_the_search_finds_is_listed_once()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;

            Assert.Single(FileNames(h.List), name => name == "b.txt");
        }
    }

    [Fact]
    public void Delete_on_a_recent_file_deletes_the_file_from_disk_after_the_choice()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            ToList(h);
            Press(h, Key.Delete);
            yield return true;

            // The recent list follows the job in the workspace, which the fake host does not run, so it is not checked here.
            Assert.False(File.Exists(FileA(h)));
            Assert.Single(h.Host.Jobs);
        }
    }

    [Fact]
    public void Rename_of_a_recent_file_tells_the_host_so_that_the_recent_list_follows()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            h.Browser.AskName = (_, _, done) => done("renamed.txt");
            ToList(h);
            Press(h, Key.F2);
            yield return true;

            Assert.Equal([(FileA(h), System.IO.Path.Combine(DocsOf(h), "renamed.txt"))], h.Host.Renames);
        }
    }

    [Fact]
    public void Rename_of_a_recent_file_that_no_longer_exists_shows_the_error_and_changes_nothing()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            File.Delete(FileA(h));
            bool asked = false;
            h.Browser.AskName = (_, _, _) => asked = true;
            ToList(h);
            Press(h, Key.F2);
            yield return true;

            Assert.False(asked);
            Assert.Equal([$"File no longer exists: {FileA(h)}"], h.Host.Errors);
            Assert.Empty(h.Host.Renames);
        }
    }

    [Fact]
    public void A_file_operation_on_several_entries_checks_them_all_before_any_is_touched()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            File.Delete(FileB(h));
            ToList(h);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            ToList(h);
            Press(h, Key.Space);
            ToList(h);
            Press(h, Key.Delete);
            yield return true;

            Assert.True(File.Exists(FileA(h)));
            Assert.Equal([$"File no longer exists: {FileB(h)}"], h.Host.Errors);
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void The_status_of_the_find_counts_the_recent_rows_and_the_found_files_and_names_their_scope()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;

            Assert.StartsWith("1 recent,", h.Browser.StatusLabel.Text);
            Assert.Contains("found", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void The_status_of_an_empty_find_counts_one_file_in_the_singular()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RunCommand(h, "Remove from recent files");
            RunCommand(h, "Remove from recent files");
            yield return true;

            Assert.Equal("Recent, 1 file", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void A_collapsed_folder_stays_collapsed_when_the_find_is_shown_again()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            RecentCursorTo(h, Path.GetFileName(DocsOf(h)));
            ToList(h);
            Press(h, Key.CursorLeft);
            yield return true;

            Assert.Contains(DocsOf(h), f.Collapsed);
            Press(h, Key.Esc);
            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.Contains(DocsOf(h), f.Collapsed);
        }
    }

    [Fact]
    public void Collapsing_a_row_keeps_the_cursor_on_it_while_the_results_arrive()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            // The word matches all three recent files, so docs has its node, and the collapse is made before the search has ended.
            Type(h, "t");
            yield return true;

            RecentCursorTo(h, Path.GetFileName(DocsOf(h)));
            Press(h, Key.CursorLeft);
            yield return true;

            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;
            Assert.Equal(Path.GetFileName(DocsOf(h)), h.List.Current?.Name);
            Assert.True(h.List.Current?.IsFolder);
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
    public void The_find_row_is_not_shown_and_has_no_text_after_the_find_is_ended()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a");
            yield return true;

            Press(h, Key.Esc);
            Press(h, Key.Esc);
            yield return true;

            Assert.False(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Browser.FindField.Text);
        }
    }

    [Fact]
    public void Narrowing_to_a_recent_folder_outside_the_pane_folder_lists_only_the_files_under_it()
    {
        RecentScenario(Body, inDocs: true);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "b");
            yield return true;

            Assert.Equal(["b.txt"], FileNames(h.List));
        }
    }

    [Fact]
    public void The_hints_of_the_find_name_its_keys_and_the_right_part_names_the_menu_without_the_find_key()
    {
        RecentScenario(Body, width: 120);

        IEnumerable<bool> Body(RecentFixture f)
        {
            yield return true;

            int last = f.H.App.Screen.Height - 1;
            Assert.StartsWith("^B Pin  Alt+0 Fold   ", Row(f.H, last), StringComparison.Ordinal);
            Assert.EndsWith("Alt+T Tabs", Row(f.H, last).TrimEnd());
            Assert.DoesNotContain("^F Find", Row(f.H, last));
        }
    }

    [Fact]
    public void The_hints_of_the_find_fit_in_80_columns()
    {
        RecentScenario(Body, width: 80);

        IEnumerable<bool> Body(RecentFixture f)
        {
            yield return true;

            int last = f.H.App.Screen.Height - 1;
            Assert.Matches("^\\^B Pin  Alt\\+0 Fold +F10 Item  ⇧F10 Folder  \\^P Commands  Alt\\+T Tabs$", Row(f.H, last).TrimEnd());
        }
    }

    [Fact]
    public void Two_panes_each_show_their_find_and_a_removal_in_one_refreshes_the_other_and_the_collapsed_folders_are_shared()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;

            // F6 splits the browser and the new pane is the active one, with no find of its own. The first pane keeps its find.
            Press(h, Key.F6);
            foreach (bool tick in WaitFor(() => h.Browser.Other is not null, "The second pane")) yield return tick;
            BrowserPane first = h.Browser.Other!;
            Assert.True(first.IsNameFind);
            Assert.False(h.Browser.Active.IsNameFind);

            // The find of the new pane lists the same recent files, and the cursor starts on the most recent one.
            foreach (bool tick in WaitFor(() => !h.Browser.Active.List.IsLoading && h.Browser.Active.List.Folder == h.Root, "The new pane's folder")) yield return tick;
            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(h.Browser.Active.IsNameFind);
            Assert.Equal(3, first.List.GivenEntries.Count(entry => !entry.IsFolder));

            // Removing a recent file in the active pane refreshes the first pane's rows too, since both panes read the same recent files.
            RunCommand(h, "Remove from recent files");
            yield return true;
            Assert.Equal(2, first.List.GivenEntries.Count(entry => !entry.IsFolder));
            Assert.DoesNotContain(FileA(h), f.Recent.Files);

            // The two files left in docs have no folder row, so the group's header is the row to collapse. Collapsing it in the active pane collapses it
            // for the first pane too, as the collapsed folders are one set for every pane.
            ToList(h);
            int guard = 0;
            while (!h.List.CurrentIsHeader)
            {
                Press(h, Key.CursorUp);
                Assert.True(++guard < 100, "The cursor reaches the group header");
            }

            Press(h, Key.CursorLeft);
            yield return true;
            Assert.Contains(h.Root, first.List.GivenCollapsed);
        }
    }

    [Fact]
    public void The_group_header_and_the_found_header_show_the_home_folder_as_tilde()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;

            // The browser's folder is the home folder here, so the headers name it as ~, as the tree does for any folder under home.
            h.Host.Recent = folder => new RecentSession(f.Recent, folder, h.Root, _ => null, File.Exists, Directory.Exists, f.Collapsed);
            Press(h, Key.Esc);
            Press(h, Key.F.WithCtrl);
            yield return true;

            Assert.True(ScreenHas(h, "Recent in ~"));
            Type(h, "t");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;
            Assert.True(ScreenHas(h, "Found in ~"));
        }
    }

    [Fact]
    public void Changing_the_file_type_updates_the_recent_rows_of_the_find()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Assert.Equal(3, h.List.GivenEntries.Count(entry => !entry.IsFolder));

            // The type shows no file, so no recent file is listed, and a group without a file has no rows at all; the list asks for its rows again.
            h.Browser.Active.SetFileType(new FileTypeFilter("None", _ => false));
            yield return true;
            Assert.Empty(h.List.GivenEntries);

            h.Browser.Active.SetFileType(null);
            yield return true;
            Assert.Equal(3, h.List.GivenEntries.Count(entry => !entry.IsFolder));
        }
    }

    [Fact]
    public void Deleting_a_broken_symlink_from_the_listing_works_on_Linux()
    {
        if (!OperatingSystem.IsLinux()) return;

        string link = string.Empty;
        Scenario(root =>
        {
            link = System.IO.Path.Combine(root, "dangling");
            File.CreateSymbolicLink(link, System.IO.Path.Combine(root, "missing"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            // The link is an entry of the listing even though its target is gone, and Delete removes the link itself.
            Assert.Contains("dangling", Names(h.List));
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            CursorTo(h, "dangling");
            Press(h, Key.Delete);
            yield return true;

            Assert.False(Path.Exists(link));
            Assert.DoesNotContain("dangling", Names(h.List));
        }
    }

    [Fact]
    public void The_recent_elsewhere_header_takes_no_action_from_any_key_in_an_empty_find_or_a_typed_one_and_the_pane_header_stays_blank()
    {
        ElsewhereScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            foreach (bool tick in HeaderKeys(h, "empty find")) yield return tick;

            Type(h, "x");
            foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning, "The search")) yield return tick;
            Assert.True(ScreenHas(h, "Recent elsewhere"));
            foreach (bool tick in HeaderKeys(h, "typed find")) yield return tick;
        }
    }

    [Fact]
    public void The_collapsed_recent_elsewhere_header_of_an_empty_find_is_still_collapsed_when_the_find_opens_again()
    {
        ElsewhereScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            ToHeader(h);
            Assert.NotEmpty(h.List.GivenEntries);
            Press(h, Key.CursorLeft);
            yield return true;
            Assert.Empty(h.List.GivenEntries);

            // The find closes with Esc and opens again with Ctrl+F: the header is still collapsed, so its files are still hidden.
            Press(h, Key.Esc);
            yield return true;
            Press(h, Key.F.WithCtrl);
            yield return true;
            ToHeader(h);
            Assert.True(ScreenHas(h, "Recent elsewhere"));
            Assert.Empty(h.List.GivenEntries);

            Press(h, Key.CursorRight);
            yield return true;
            Assert.NotEmpty(h.List.GivenEntries);
        }
    }

    // The keys that act on the Elsewhere header, which has no folder: each one leaves the header where it is, with no path shown as the cursor's, and the
    // header line of the pane blank. The keys that open a menu are closed with Esc, and the menu of the header has none of the commands of a file or folder.
    private static IEnumerable<bool> HeaderKeys(Harness h, string what)
    {
        // A confirmation is answered with its last button, Cancel, so that no dialog waits for the test. Ctrl+A marks the recent files, so it comes last: the
        // Delete before it has no marks to delete, and the files it marks are what a Delete after it would ask about.
        h.Browser.Choose = (_, _, choices, chosen) => chosen(choices.Length - 1);
        var menus = new List<string[]>();
        h.Browser.ShowMenu = (_, groups) => menus.Add(groups.SelectMany(group => group).Select(command => command.Name).ToArray());

        // The marks of an earlier sweep are cleared, so that Alt+C and Delete have nothing marked to act on, as they have not on the header.
        h.List.ClearMarks();
        ToHeader(h);
        Assert.True(h.List.CurrentIsHeader, $"The cursor is on the Elsewhere header in the {what}");
        Key[] keys =
        [
            Key.Enter,
            Key.Space,
            Key.InsertChar,
            Key.Delete,
            Key.F2,
            Key.B.WithCtrl,
            Key.X.WithCtrl,
            Key.D.WithCtrl,
            Key.Enter.WithCtrl,
            Key.CursorLeft,
            Key.CursorRight,
        ];
        foreach (Key key in keys)
        {
            Press(h, key);
            yield return true;
            if (key == Key.InsertChar)
            {
                // Insert marks the row and moves the cursor down, as it does on every row, so it is on the first file, and Up brings it back to the header.
                Assert.False(h.List.CurrentIsHeader, $"{key} in the {what}: the cursor moves down from the header");
                Press(h, Key.CursorUp);
                yield return true;
            }

            AssertElsewhereHeader(h, $"{key} in the {what}");
        }

        // Alt+C and Shift+F1 have nothing to copy on the header, so they do nothing, and F10 opens the context menu of the cursor's row, which is the header's.
        // The menus are recorded by their command names instead of shown, as a shown menu is a dialog that waits for the user.
        foreach (Key key in new[] { Key.C.WithAlt, Key.F1.WithShift, Key.F10 })
        {
            Press(h, key);
            yield return true;
            AssertElsewhereHeader(h, $"{key} in the {what}");
        }

        // The header has no item, so F10 shows no menu and says so. The folder menu has nothing of a file or a folder of the list either.
        Assert.Empty(menus);
        Assert.Contains("No item here. ⇧F10 shows the folder's commands.", h.Host.Info);
        Press(h, Key.F10.WithShift);
        yield return true;
        AssertElsewhereHeader(h, $"Shift+F10 in the {what}");
        Assert.NotEmpty(menus);
        foreach (string[] names in menus)
        {
            Assert.DoesNotContain("Open", names);
            Assert.DoesNotContain("Pin", names);
            Assert.DoesNotContain("Rename…", names);
            Assert.DoesNotContain("Delete", names);
            Assert.DoesNotContain("Show folder", names);
            Assert.DoesNotContain("Hide folder", names);
        }

        // Ctrl+A marks the files of the list and not the header, which has no file to mark. The sweep began with no marks, so the count is of these files alone.
        Press(h, Key.A.WithCtrl);
        yield return true;
        Assert.True(h.List.GivenEntries.Count > 0, $"The files are in the {what}");
        Assert.Equal(h.List.GivenEntries.Count, h.List.MarkedCount);
        AssertElsewhereHeader(h, $"Ctrl+A in the {what}");
    }

    // The header is the cursor's row, no path is the cursor's, the header line of the pane shows no path, and nothing of the header's files is in the row.
    private static void AssertElsewhereHeader(Harness h, string key)
    {
        Assert.True(h.List.CurrentIsHeader, $"{key}: the cursor stays on the Elsewhere header");
        Assert.Null(h.Browser.CurrentPath);
        Assert.True(ScreenHas(h, "Recent elsewhere"), $"{key}: the header is shown");
        string headerLine = Row(h, 0);
        Assert.DoesNotContain("x.txt", headerLine, StringComparison.Ordinal);
        Assert.DoesNotContain("other", headerLine, StringComparison.Ordinal);
    }

    // Takes the cursor to the Elsewhere header, which is the top row of the list, with the list's keys.
    private static void ToHeader(Harness h)
    {
        ToList(h);
        int guard = 0;
        while (!h.List.CurrentIsHeader)
        {
            Press(h, Key.CursorUp);
            Assert.True(++guard < 100, "The cursor reaches the Elsewhere header");
        }
    }

    // A browser over a proj folder, whose recent files are two files of a sibling folder, so that they are Elsewhere: outside the folder and outside home.
    // The find is opened with Ctrl+F, and the collapsed set is kept by the test as the session keeps it.
    private static void ElsewhereScenario(Func<RecentFixture, IEnumerable<bool>> body)
    {
        string store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-elsewhere-{Guid.NewGuid():N}.json");
        try
        {
            Scenario(root =>
            {
                Directory.CreateDirectory(System.IO.Path.Combine(root, "proj"));
                Directory.CreateDirectory(System.IO.Path.Combine(root, "other"));
                Touch(System.IO.Path.Combine(root, "other", "x.txt"));
                Touch(System.IO.Path.Combine(root, "other", "y.txt"));
            }, Begin);

            IEnumerable<bool> Begin(Harness h)
            {
                string proj = System.IO.Path.Combine(h.Root, "proj");
                h.List.Open(proj);
                foreach (bool tick in WaitFor(() => h.List.Folder == proj && !h.List.IsLoading, "The proj folder")) yield return tick;

                RecentFiles recent = RecentFiles.Load(store);
                foreach (string file in new[] { System.IO.Path.Combine(h.Root, "other", "y.txt"), System.IO.Path.Combine(h.Root, "other", "x.txt") }) recent.Add(file);
                var collapsed = new HashSet<string>(PathComparison.Comparer);
                h.Host.Recent = folder => new RecentSession(recent, folder, NoHome, _ => null, File.Exists, Directory.Exists, collapsed);
                Press(h, Key.F.WithCtrl);
                yield return true;
                foreach (bool tick in body(new RecentFixture(h, recent, collapsed, store))) yield return tick;
            }
        }
        finally
        {
            if (File.Exists(store)) File.Delete(store);
        }
    }

    [Fact]
    public void The_entry_of_a_recent_link_has_the_size_and_time_of_its_target()
    {
        if (OperatingSystem.IsWindows()) return;

        string root = NewFolder();
        try
        {
            string At(string name) => System.IO.Path.Combine(root, name);
            File.WriteAllText(At("target.txt"), "12345");
            File.SetLastWriteTime(At("target.txt"), new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local));
            File.CreateSymbolicLink(At("alias"), "target.txt");
            File.CreateSymbolicLink(At("broken"), "gone");

            FolderEntry alias = BrowserPane.RecentEntryOf(At("alias"), isFolder: false);
            FolderEntry broken = BrowserPane.RecentEntryOf(At("broken"), isFolder: false);
            FolderEntry missing = BrowserPane.RecentEntryOf(At("missing"), isFolder: false);

            Assert.Equal((EntryLink.Link, 5L, File.GetLastWriteTime(At("target.txt"))), (alias.Link, alias.Size, alias.Modified));
            Assert.Equal((EntryLink.Broken, null, null), (broken.Link, broken.Size, broken.Modified));
            Assert.Equal((EntryLink.None, null, null), (missing.Link, missing.Size, missing.Modified));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    // Pinning outside the name find: Ctrl+B for the cursor's entry and Ctrl+Shift+B for the folder.

    // A recent list in a store file that does not exist. The file is written only when a pin is toggled.
    private static RecentFiles NewStore() =>
        RecentFiles.Load(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-pins-{Guid.NewGuid():N}.json"));

    // The host gives this recent list, so that the pin commands are offered.
    private static void GiveStore(Harness h, RecentFiles store) =>
        h.Host.Recent = folder => new RecentSession(store, folder, NoHome, _ => null, File.Exists, Directory.Exists, []);

    // A browser over docs (a folder with a file), a.txt and b.txt, with a recent list. The store is deleted with the test.
    private static void ListPinScenario(Func<Harness, RecentFiles, IEnumerable<bool>> body, bool temporary = false)
    {
        RecentFiles store = NewStore();
        try
        {
            Scenario(
                root =>
                {
                    SeedDocs(root);
                    Touch(System.IO.Path.Combine(root, "a.txt"));
                    Touch(System.IO.Path.Combine(root, "b.txt"));
                },
                h =>
                {
                    GiveStore(h, store);
                    return body(h, store);
                },
                width: 100,
                height: 24,
                prepare: h => h.Browser.IsTemporary = temporary);
        }
        finally
        {
            if (File.Exists(store.StorePath)) File.Delete(store.StorePath);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_B_in_a_listing_pins_and_unpins_the_cursor_file_and_says_so(bool temporary)
    {
        ListPinScenario(Body, temporary);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            string file = System.IO.Path.Combine(h.Root, "a.txt");
            CursorTo(h, "a.txt");
            Press(h, Key.B.WithCtrl);
            yield return true;

            RecentFiles saved = RecentFiles.Load(store.StorePath);
            Assert.True(saved.IsPinned(file));
            Assert.Equal([file], saved.Files);
            Assert.Equal(["Pinned a.txt."], h.Host.Info);
            Assert.Equal(file, h.List.Current?.FullPath);

            Press(h, Key.B.WithCtrl);
            yield return true;

            saved = RecentFiles.Load(store.StorePath);
            Assert.Empty(saved.Pinned);
            Assert.Equal([file], saved.Files);
            Assert.Equal(["Pinned a.txt.", "Unpinned a.txt."], h.Host.Info);
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void Ctrl_B_in_a_listing_pins_the_cursor_folder_without_adding_it_to_the_files_and_leaves_the_marked_entries()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.Space);
            Press(h, Key.Home);
            CursorTo(h, "docs");
            Assert.Equal(1, h.List.MarkedCount);
            Press(h, Key.B.WithCtrl);
            yield return true;

            RecentFiles saved = RecentFiles.Load(store.StorePath);
            Assert.Equal([DocsOf(h)], saved.Pinned);
            Assert.Empty(saved.Files);
            Assert.Equal(1, h.List.MarkedCount);
            Assert.Equal(["Pinned docs."], h.Host.Info);

            Press(h, Key.B.WithCtrl);
            yield return true;

            saved = RecentFiles.Load(store.StorePath);
            Assert.Empty(saved.Pinned);
            Assert.Empty(saved.Files);
            Assert.Equal("Unpinned docs.", h.Host.Info[^1]);
        }
    }

    // The look of a character of the first of the list's rows that contains the text, at the offset into the text.
    private static Terminal.Gui.Drawing.Attribute ListCell(Harness h, string text, int offset = 0)
    {
        int top = h.List.ViewportToScreen(System.Drawing.Point.Empty).Y;
        int y = Enumerable.Range(top, h.App.Screen.Height - top).First(row => Row(h, row).Contains(text, StringComparison.Ordinal));
        return h.App.Driver!.Contents![y, Row(h, y).IndexOf(text, StringComparison.Ordinal) + offset].Attribute!.Value;
    }

    [Fact]
    public void Ctrl_B_on_a_folder_of_a_listing_shows_the_pinned_block_at_once_and_removes_it_again()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            CursorTo(h, "docs");
            yield return true;
            Terminal.Gui.Drawing.Attribute plain = ListCell(h, "docs");

            Press(h, Key.B.WithCtrl);
            foreach (bool tick in WaitFor(() => ListCell(h, "docs").Background == plain.Foreground, "The pinned block")) yield return tick;

            Press(h, Key.B.WithCtrl);
            foreach (bool tick in WaitFor(() => ListCell(h, "docs") == plain, "The plain name")) yield return tick;
        }
    }

    [Fact]
    public void A_pinned_folder_found_by_a_typed_name_find_has_the_pinned_block()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            store.Pin(DocsOf(h));
            Press(h, Key.F.WithCtrl);
            yield return true;
            Type(h, "doc");
            foreach (bool tick in WaitFor(
                () => !h.List.IsSearchRunning && h.List.FoundEntries.Any(entry => entry.FullPath == DocsOf(h)),
                "The found folder"))
            {
                yield return tick;
            }

            var defaults = h.App.Driver!.DefaultAttribute;
            var background = h.List.GetAttributeForRole(Terminal.Gui.Drawing.VisualRole.Normal).Background;
            var block = SelectionColors.OnOwnColor(PickerColors.FolderName(background, defaults), Terminal.Gui.Drawing.TextStyle.Bold, dimmed: false);

            // The last character of the name is not a matched one.
            foreach (bool tick in WaitFor(() => ScreenHas(h, "docs") && ListCell(h, "docs", 3) == block, "The pinned block")) yield return tick;
        }
    }

    [Fact]
    public void Ctrl_B_on_a_content_find_line_row_pins_the_row_file()
    {
        RecentFiles store = NewStore();
        try
        {
            Scenario(ContentTree, Body, width: 100, height: 24);
        }
        finally
        {
            if (File.Exists(store.StorePath)) File.Delete(store.StorePath);
        }

        IEnumerable<bool> Body(Harness h)
        {
            GiveStore(h, store);
            Press(h, Key.F.WithAlt);
            Type(h, "alpha");
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.ContentQuery is not null && !h.List.IsSearchRunning && h.List.MatchCount > 0, "The content search"))
            {
                yield return tick;
            }

            CursorTo(h, "a.txt");
            string file = h.List.Current!.FullPath;
            Press(h, Key.CursorDown);
            yield return true;

            // A line row has its file as its entry.
            Assert.True(h.List.HasFocus);
            Assert.Equal(file, h.List.Current?.FullPath);
            Press(h, Key.B.WithCtrl);
            yield return true;

            RecentFiles saved = RecentFiles.Load(store.StorePath);
            Assert.True(saved.IsPinned(file));
            Assert.Contains(file, saved.Files);
            Assert.Equal(["Pinned a.txt."], h.Host.Info);
        }
    }

    [Fact]
    public void Ctrl_B_in_a_field_of_the_content_find_or_the_location_pins_nothing_and_Ctrl_Shift_B_pins_the_folder_from_both()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            string name = System.IO.Path.GetFileName(h.Root);
            Press(h, Key.L.WithCtrl);
            Type(h, "abc");
            yield return true;
            Press(h, Key.B.WithCtrl);
            Press(h, Key.Home);
            Press(h, Key.B.WithCtrl);
            yield return true;
            Assert.Empty(store.Pinned);

            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;
            Assert.True(RecentFiles.Load(store.StorePath).IsPinned(h.Root));
            Assert.Equal([$"Pinned {name}."], h.Host.Info);
            Assert.True(h.Path.HasFocus);
            Assert.Equal("abc", h.Path.Text);

            Press(h, Key.F.WithAlt);
            Type(h, "al");
            Press(h, Key.B.WithCtrl);
            Press(h, Key.Home);
            Press(h, Key.B.WithCtrl);
            yield return true;
            Assert.Equal([h.Root], store.Pinned);
            Assert.Single(h.Host.Info);

            View? field = h.Browser.ContentFind.FocusedField;
            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;
            Assert.Empty(RecentFiles.Load(store.StorePath).Pinned);
            Assert.Equal($"Unpinned {name}.", h.Host.Info[^1]);
            Assert.NotNull(field);
            Assert.Same(field, h.Browser.ContentFind.FocusedField);
            Assert.Equal("al", h.Browser.ContentFind.SearchText);
        }
    }

    [Fact]
    public void Ctrl_Shift_B_pins_the_folder_from_the_list_and_names_a_root_by_its_whole_path()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;
            Assert.Equal([h.Root], RecentFiles.Load(store.StorePath).Pinned);
            Assert.Empty(store.Files);
            Assert.True(h.List.HasFocus);

            string top = System.IO.Path.GetPathRoot(h.Root)!;
            h.List.Open(top);
            foreach (bool tick in WaitFor(() => h.List.Folder == top && !h.List.IsLoading, "The root")) yield return tick;
            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;
            Assert.True(store.IsPinned(top));
            Assert.Equal($"Pinned {top}.", h.Host.Info[^1]);
        }
    }

    [Fact]
    public void Ctrl_Shift_B_in_the_name_find_pins_the_folder_and_leaves_the_field_and_the_row()
    {
        RecentScenario(Body);

        IEnumerable<bool> Body(RecentFixture f)
        {
            Harness h = f.H;
            Type(h, "a.txt");
            yield return true;
            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;

            Assert.Equal([h.Root], RecentFiles.Load(f.Store).Pinned);
            Assert.Equal([$"Pinned {System.IO.Path.GetFileName(h.Root)}."], h.Host.Info);
            Assert.True(h.Browser.FindField.HasFocus);
            Assert.Equal("a.txt", h.Browser.FindField.Text);

            // The cursor's row shows its pin, so there is no message for it.
            Press(h, Key.B.WithCtrl);
            yield return true;
            Assert.True(f.Recent.IsPinned(FileA(h)));
            Assert.Single(h.Host.Info);
        }
    }

    [Fact]
    public void The_menus_and_the_palette_name_the_pins_and_their_keys_pinned_and_unpinned()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            List<PaletteCommand> Shown(Key key)
            {
                var commands = new List<PaletteCommand>();
                h.Browser.ShowMenu = (_, groups) => commands.AddRange(groups.SelectMany(group => group));
                Press(h, key);
                return commands;
            }

            CursorTo(h, "a.txt");
            yield return true;

            foreach ((string item, string folder) in new[] { ("Pin", "Pin this folder"), ("Unpin", "Unpin this folder") })
            {
                Assert.Equal("^B", Shown(Key.F10).Single(command => command.Name == item).KeyText);
                List<PaletteCommand> menu = Shown(Key.F10.WithShift);
                int at = menu.FindIndex(command => command.Name == "Go to folder…") + 1;
                Assert.Equal((folder, "^Shift+B"), (menu[at].Name, menu[at].KeyText));

                IReadOnlyList<PaletteCommand> palette = PaletteOf(h);
                Assert.Equal("^B", palette.Single(command => command.Name == item && command.Section == "Item").KeyText);
                int go = palette.ToList().FindIndex(command => command.Name == "Go to folder…");
                Assert.Equal((folder, "Folder"), (palette[go + 1].Name, palette[go + 1].Section));

                // The first pass pins both, so that the second pass names them as pinned.
                if (item == "Pin")
                {
                    Shown(Key.F10).Single(command => command.Name == item).Execute!();
                    Shown(Key.F10.WithShift).Single(command => command.Name == folder).Execute!();
                }
            }

            // With marks the item command is still the cursor's.
            Press(h, Key.InsertChar);
            Press(h, Key.InsertChar);
            Assert.Equal(2, h.List.MarkedCount);
            Assert.Contains(Shown(Key.F10), command => command.Name is "Pin" or "Unpin");
            Assert.DoesNotContain("^B", Row(h, h.App.Screen.Height - 1));
            Assert.DoesNotContain("^⇧B", Row(h, h.App.Screen.Height - 1));
        }
    }

    [Fact]
    public void A_preview_has_no_pin_keys()
    {
        ListPinScenario(Body);

        IEnumerable<bool> Body(Harness h, RecentFiles store)
        {
            CursorTo(h, "a.txt");
            Press(h, Key.CursorRight);
            foreach (bool tick in WaitFor(() => h.Browser.Active.IsPreviewing, "The preview")) yield return tick;
            Press(h, Key.B.WithCtrl);
            Press(h, Key.B.WithCtrl.WithShift);
            yield return true;

            Assert.Empty(store.Pinned);
            Assert.Empty(h.Host.Info);
        }
    }

    [Fact]
    public void Without_a_store_the_pins_are_not_offered_and_the_keys_do_nothing()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 100, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            var names = new List<string>();
            h.Browser.ShowMenu = (_, groups) => names.AddRange(groups.SelectMany(group => group).Select(command => command.Name));
            yield return true;
            foreach (bool find in new[] { false, true })
            {
                if (find)
                {
                    // A found file, so that the find has a row to pin.
                    Press(h, Key.F.WithCtrl);
                    Type(h, "a");
                    foreach (bool tick in WaitFor(() => !h.List.IsSearchRunning && FoundFileNames(h).Length > 0, "The found file")) yield return tick;
                    RecentCursorTo(h, "a.txt");
                }

                Press(h, Key.B.WithCtrl);
                Press(h, Key.B.WithCtrl.WithShift);
                yield return true;
                Press(h, Key.F10);
                Press(h, Key.F10.WithShift);
                names.AddRange(PaletteOf(h).Select(command => command.Name));
            }

            Assert.DoesNotContain(names, name => name.StartsWith("Pin", StringComparison.Ordinal) || name.StartsWith("Unpin", StringComparison.Ordinal));
            Assert.Empty(h.Host.Info);
            Assert.Empty(h.Host.Errors);
        }
    }
}
