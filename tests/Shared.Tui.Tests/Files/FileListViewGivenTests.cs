using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The Given mode of the find session: the rows the owner gives, how they are drawn and what the keys and the mouse do with them, the events they
/// raise, and how the session begins, ends and is replaced by a find or by a folder. The folders and files are real, and the details and the
/// searches read the disk.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewGivenTests
{
    private const int Width = 120;
    private const int Height = 35;

    // The folder of the tests: docs with a.txt, b.txt and c.txt in it, and top.txt in the root. Each file holds a line that a content search finds
    // nothing in, so a content search over the tree has no matches.
    private sealed class Tree : IDisposable
    {
        public Tree()
        {
            Temp = new TempFolder();
            Docs = Temp.AddFolder("docs");
            A = Write(Docs, "a.txt");
            B = Write(Docs, "b.txt");
            C = Write(Docs, "c.txt");
            Top = Write(Temp.Root, "top.txt");
        }

        public TempFolder Temp { get; }

        public string Root => Temp.Root;

        public string Docs { get; }

        public string A { get; }

        public string B { get; }

        public string C { get; }

        public string Top { get; }

        public void Dispose() => Temp.Dispose();

        private static string Write(string folder, string name)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, "text\n");
            return path;
        }
    }

    [Fact]
    public void ShowGiven_draws_the_rows_under_the_header_with_their_columns_and_begins_a_given_session()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  Name", screen.Text(0));
        Assert.DoesNotContain("▲", screen.Text(0));
        Assert.Contains("Modified", screen.Text(0));
        Assert.StartsWith("> ▾ docs", screen.Text(1));
        Assert.StartsWith("    a.txt", screen.Text(2));
        Assert.StartsWith("  top.txt", screen.Text(5));
        Assert.True(view.IsSearching);
        Assert.Equal(FindMode.Given, view.SearchMode);
        Assert.Equal(tree.Root, view.Folder);
        Assert.Equal(tree.Root, view.SearchScope);
        Assert.Equal(5, view.Entries.Count);
        Assert.Empty(view.CollapsedRows);
    }

    [Fact]
    public void Showing_the_rows_over_a_folder_with_marks_clears_the_marks_and_collapses_the_given_rows()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => Host.Key(view, Key.Space),
            () => Assert.Equal(1, view.MarkedCount),
            () => view.ShowGiven(TreeRows(tree), null, 0, [tree.Docs]));

        Assert.Equal(0, view.MarkedCount);
        Assert.Equal([tree.Docs], view.CollapsedRows);
        Assert.Equal(2, view.Entries.Count);
    }

    [Fact]
    public void A_later_ShowGiven_replaces_the_rows_keeps_the_cursor_on_keepPath_or_clamps_the_fallback_and_ignores_collapsed()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.ShowGiven(TreeRows(tree), tree.B, 0, [tree.Docs]),
            () => Assert.Equal(tree.B, view.Current!.FullPath),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Empty(view.CollapsedRows),
            () => view.ShowGiven(TreeRows(tree).Take(2).ToArray(), "missing", 9),
            () => Assert.Equal(2, view.Entries.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath));
    }

    [Fact]
    public void EndGiven_shows_the_folder_again_with_the_selection_it_had_and_does_nothing_outside_a_given_session()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => Host.Key(view, Key.CursorDown),
            () => view.EndGiven(),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => Assert.False(view.IsSearching),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => view.EndGiven());

        Assert.False(view.IsSearching);
        Assert.Equal(FindMode.Name, view.SearchMode);
        Assert.Equal(tree.Root, view.Folder);
        Assert.Equal(tree.Top, view.Current!.FullPath);
        Assert.Equal(2, view.Entries.Count);
    }

    [Fact]
    public void ShowGiven_right_after_EndGiven_keeps_the_new_session_when_the_load_that_ended_the_old_one_would_apply()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, grace: TimeSpan.Zero);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => Settle.Loading(view, queue),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () =>
            {
                // As the browser shows Recent again for another folder: the old session ends, and the new rows are given at once.
                view.EndGiven();
                view.ShowGiven(TreeRows(tree), null, 0);
            },

            // A load that is still pending is applied here, and it would end the new session.
            () => queue.DrainUntil(() => !view.IsLoading),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath));

        Assert.True(view.IsSearching);
        Assert.Equal(FindMode.Given, view.SearchMode);
        Assert.Equal(tree.Docs, view.Current!.FullPath);
    }

    [Fact]
    public void Enter_on_a_folder_row_raises_FolderActivated_and_never_narrows_and_Enter_on_a_file_raises_FileActivated()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        var folders = new List<string>();
        var files = new List<string>();
        view.FolderActivated += entry => folders.Add(entry.FullPath);
        view.FileActivated += entry => files.Add(entry.FullPath);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([tree.Docs], folders),
            () => view.Narrow(tree.Docs),
            () => Assert.Equal(tree.Root, view.SearchScope),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([tree.A], files),
            () => Host.Mouse(app, MouseFlags.LeftButtonDoubleClicked, 5, 1),
            () => Assert.Equal([tree.Docs, tree.Docs], folders),
            () => Assert.True(view.IsSearching));

        Assert.Equal(tree.Root, view.Folder);
        Assert.Equal(FindMode.Given, view.SearchMode);
    }

    [Fact]
    public void Left_and_Right_collapse_and_expand_a_directory_row_and_Right_on_a_file_asks_for_its_preview()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        var previews = new List<string>();
        view.PreviewRequested += entry => previews.Add(entry.FullPath);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(2, view.Entries.Count),
            () => Assert.Equal([tree.Docs], view.CollapsedRows),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Empty(view.CollapsedRows),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal([tree.A], previews),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    [Fact]
    public void With_expandAll_every_directory_row_is_expanded_and_Left_and_Right_neither_collapse_nor_expand_and_the_collapsed_rows_are_kept()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0, [tree.Docs], expandAll: true),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(tree.A, view.Current!.FullPath),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal([tree.Docs], view.CollapsedRows));

        // The directory row is drawn expanded, as it is shown, though it is in the collapsed rows.
        Assert.StartsWith("> ▾ docs", screens[^1].Text(1));
    }

    [Fact]
    public void A_collapsed_directory_row_is_drawn_with_the_collapsed_glyph()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0, [tree.Docs], expandAll: false));

        Assert.StartsWith("> ▸ docs", screens[^1].Text(1));
        Assert.Equal(2, view.Entries.Count);
    }

    [Fact]
    public void Up_Down_PageUp_PageDown_Home_and_End_move_the_cursor_and_Shift_does_not_mark()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.True(Host.Key(view, Key.End)),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.Home)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithShift)),
            () => Assert.Equal(tree.B, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.True(Host.Key(view, Key.PageDown)),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.PageUp)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void Alt_Left_Alt_Right_Alt_Up_and_Ctrl_D_are_handled_and_do_nothing()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.CursorLeft.WithAlt)),
            () => Assert.True(Host.Key(view, Key.CursorRight.WithAlt)),
            () => Assert.True(Host.Key(view, Key.CursorUp.WithAlt)),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath));

        Assert.False(view.CanScopeBack);
        Assert.False(view.CanScopeForward);
        Assert.Equal(tree.Root, view.Folder);
        Assert.Equal(FindMode.Given, view.SearchMode);
    }

    [Fact]
    public void Space_Insert_Delete_Backspace_printable_keys_and_Ctrl_A_are_left_to_the_owner_and_do_not_mark_or_type_ahead()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.False(Host.Key(view, Key.Space)),
            () => Assert.False(Host.Key(view, Key.InsertChar)),
            () => Assert.False(Host.Key(view, Key.Delete)),
            () => Assert.False(Host.Key(view, Key.Backspace)),
            () => Assert.False(Host.Key(view, Key.Backspace.WithShift)),
            () => Assert.False(Host.Key(view, new Key('t'))),
            () => Assert.False(Host.Key(view, Key.A.WithCtrl)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(0, view.MarkedCount),
            () => Assert.Equal(tree.Root, view.Folder),
            () => Assert.True(view.IsSearching));
    }

    [Fact]
    public void Ctrl_click_and_Shift_click_only_move_the_cursor_and_a_right_click_asks_for_the_context_without_marking()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        var contexts = new List<System.Drawing.Point>();
        view.ContextRequested += point => contexts.Add(point);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 3),
            () => Assert.Equal(tree.B, view.Current!.FullPath),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 4),
            () => Assert.Equal(tree.C, view.Current!.FullPath),
            () => Assert.Equal(0, view.MarkedCount),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 5, 3),
            () => Assert.Equal(0, view.MarkedCount),
            () => Assert.Equal(tree.B, view.Current!.FullPath));

        Assert.Single(contexts);
    }

    [Fact]
    public void A_left_click_on_a_header_does_not_sort_and_a_right_click_on_the_modified_header_raises_its_menu()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        var menus = new List<FileListColumnMenu>();
        view.HeaderContextRequested += (menu, _) => menus.Add(menu);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.File(tree.Docs, "b.txt"), 0, false, string.Empty, "b.txt", []),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 0, false, string.Empty, "a.txt", []),
        ];

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(rows, null, 0),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 3, 0),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, view.HeaderBounds(FileListColumnMenu.Size)!.Value.X + 1, 0),
            () => Assert.Equal(["top.txt", "b.txt", "a.txt"], view.Entries.Select(entry => entry.Name)),
            () => Assert.Equal(FolderSortColumn.Name, view.SortColumn),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, view.HeaderBounds(FileListColumnMenu.Modified)!.Value.X + 1, 0));

        Assert.Equal([FileListColumnMenu.Modified], menus);
    }

    [Fact]
    public void The_file_type_filter_does_not_apply_to_given_rows_and_Refresh_leaves_them_as_given()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.Filter = entry => entry.Name == "top.txt",
            () => Assert.Equal(5, view.Entries.Count),
            () => view.Refresh(),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(FindMode.Given, view.SearchMode));

        Assert.True(view.IsSearching);
    }

    [Fact]
    public void Given_rows_show_a_bullet_after_the_glyph_for_a_pinned_row_and_a_faint_row_is_faint_in_its_name_and_cells()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", [], Pinned: true),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", [], Faint: true),
        ];

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(rows, null, 0));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  ▾ • docs", screen.Text(2));
        Assert.Equal(PickerColors.Repo, screen.At("•").Foreground);
        Assert.Equal(TextStyle.Faint, screen.At("a.txt").Style & TextStyle.Faint);
        int typeColumn = screen.Text(3).LastIndexOf(".txt", StringComparison.Ordinal);
        Assert.True(typeColumn > 0);
        Assert.Equal(TextStyle.Faint, screen.Cells[3][typeColumn].Attribute.Style & TextStyle.Faint);
        Assert.Equal(TextStyle.None, screen.At("top.txt").Style & TextStyle.Faint);
    }

    [Fact]
    public void Matched_characters_of_a_given_row_are_bold_in_the_match_colour_as_in_a_name_find()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", []),
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", [0, 1]),
        ];

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(rows, null, 0));

        TerminalScreen screen = screens[^1];
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, screen.At("to").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("to").Style & TextStyle.Bold);
        Assert.Equal(TextStyle.None, screen.At("p.txt").Style & TextStyle.Bold);
    }

    [Fact]
    public void Columns_and_details_are_read_for_given_rows_and_a_missing_file_neither_throws_nor_leaves_the_list()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1), details: FileDetailsReader.Read);
        view.UseNerdIcons = true;
        string missing = Path.Combine(tree.Root, "gone.txt");
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.File(tree.Root, "gone.txt"), 0, false, string.Empty, "gone.txt", [], Faint: true),
        ];

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(rows, null, 0),
            () => queue.DrainUntil(() => view.Entries.All(entry => entry.Details is not null)));

        TerminalScreen screen = screens[^1];
        Assert.Contains("gone.txt", screen.Text(2));
        Assert.Contains("Modified", screen.Text(0));
        Assert.Equal(2, view.Entries.Count);
        Assert.Equal(missing, view.Entries[1].FullPath);
        Assert.NotNull(view.Entries[1].Details);
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void Opening_a_folder_or_going_back_or_up_ends_the_given_session()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Open(tree.Docs),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.Back(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(FindMode.Name, view.SearchMode),
            () => Assert.Equal(tree.Root, view.Folder),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.Forward(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Docs, view.Folder),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.Up(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    [Fact]
    public void A_name_find_that_replaces_a_given_session_starts_afresh_with_no_collapsed_rows_and_no_expandAll()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(PinnedTreeRows(tree), null, 0, [tree.Docs], expandAll: true),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(FindMode.Name, view.SearchMode),
            () => Assert.Empty(view.CollapsedRows),
            () => Assert.Equal(5, view.Entries.Count),

            // The results are ordered by their score, so the folder's row is moved to by its index, not assumed to be the first.
            () =>
            {
                int index = view.Entries.ToList().FindIndex(entry => entry.FullPath == tree.Docs);
                for (int i = 0; i < index; i++)
                {
                    Host.Key(view, Key.CursorDown);
                }

                Assert.Equal(tree.Docs, view.Current!.FullPath);
            },
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(2, view.Entries.Count),
            () => Assert.Equal([tree.Docs], view.CollapsedRows));

        Assert.True(view.IsSearching);
        Assert.Equal(tree.Root, view.SearchScope);
        Assert.Equal("txt", view.SearchTerms);
        Assert.DoesNotContain("•", screens[^1].Text(1));
        Assert.DoesNotContain("•", screens[^1].Text(2));
    }

    [Fact]
    public void A_content_find_that_replaces_a_given_session_is_a_new_find_with_no_bullets_or_given_rows()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(PinnedTreeRows(tree), null, 0, [tree.Docs]),
            () => view.SearchContent(new ContentQuery(new SearchQuery("zzz", CaseSensitive: false, WholeWord: false, Regex: false))),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Empty(view.CollapsedRows));

        Assert.Equal(FindMode.Content, view.SearchMode);
        Assert.NotNull(view.ContentQuery);
        Assert.Empty(view.Entries);
        Assert.DoesNotContain("•", screens[^1].Text(1));
    }

    [Fact]
    public void Cancel_does_not_end_a_given_session()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => Assert.False(view.Cancel()),
            () => Assert.True(view.IsSearching),
            () => Assert.Equal(FindMode.Given, view.SearchMode),
            () => Assert.Equal(5, view.Entries.Count));
    }

    [Fact]
    public void A_given_session_with_no_rows_shows_the_given_empty_text()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.GivenEmptyText = "No recent files.",
            () => view.ShowGiven([], null, 0));

        Assert.Contains("No recent files.", screens[^1].Text(1));
    }

    [Fact]
    public void A_given_session_with_no_rows_shows_the_usual_text_when_no_given_empty_text_is_set()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven([], null, 0));

        Assert.Contains("No matches.", screens[^1].Text(1));
    }

    [Fact]
    public void A_given_session_is_not_hidden_by_Ctrl_D_and_a_blank_search_ends_it()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.ShowGiven(TreeRows(tree), null, 0),
            () => view.HideCurrent(),
            () => Assert.Equal(5, view.Entries.Count),
            () => view.Search(string.Empty),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    // The tree's rows as the owner gives them, with the docs folder pinned.
    private static GivenRow[] PinnedTreeRows(Tree tree) =>
    [
        new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", [], Pinned: true),
        new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", []),
        new GivenRow(Entries.File(tree.Docs, "b.txt"), 1, false, string.Empty, "b.txt", []),
        new GivenRow(Entries.File(tree.Docs, "c.txt"), 1, false, string.Empty, "c.txt", []),
        new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
    ];

    // The tree's rows as the owner gives them: the docs folder with its files below it, then top.txt.
    private static GivenRow[] TreeRows(Tree tree) =>
    [
        new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", []),
        new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", []),
        new GivenRow(Entries.File(tree.Docs, "b.txt"), 1, false, string.Empty, "b.txt", []),
        new GivenRow(Entries.File(tree.Docs, "c.txt"), 1, false, string.Empty, "c.txt", []),
        new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
    ];
}
