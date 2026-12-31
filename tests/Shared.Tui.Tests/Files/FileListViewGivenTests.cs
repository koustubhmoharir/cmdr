using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The rows a name find takes from its owner (<see cref="FileListView.GivenSource"/>): how they and their header are drawn, how the keys, the mouse and
/// the marks work over them, how the results are listed below them, what the owner is asked, and how the find begins, ends and is replaced. The folders
/// and files are real, and the searches read the disk.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewGivenTests
{
    private const int Width = 120;
    private const int Height = 35;

    // The label and the path of the owner's header above the results, and the text of its empty find.
    private const string FoundLabel = "Found in ";
    private const string HeaderPath = "~/src/cmdr";
    private const string EmptyText = "No recent files.";

    // The folder of the tests: docs with a.txt, b.txt and c.txt, which the owner gives, and d.txt, e.txt and f.txt, which only a search finds. top.txt is
    // in the root and given by the owner. Each file holds a line that a content search finds nothing in, so a content search over the tree has no matches.
    private sealed class Tree : IDisposable
    {
        public Tree()
        {
            Temp = new TempFolder();
            Docs = Temp.AddFolder("docs");
            A = Write(Docs, "a.txt");
            B = Write(Docs, "b.txt");
            C = Write(Docs, "c.txt");
            D = Write(Docs, "d.txt");
            E = Write(Docs, "e.txt");
            F = Write(Docs, "f.txt");
            Top = Write(Temp.Root, "top.txt");
        }

        public TempFolder Temp { get; }

        public string Root => Temp.Root;

        public string Docs { get; }

        public string A { get; }

        public string B { get; }

        public string C { get; }

        public string D { get; }

        public string E { get; }

        public string F { get; }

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
    public void An_empty_find_lists_the_owner_rows_with_their_columns_and_no_header_and_begins_on_the_first_file()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  Name", screen.Text(0));
        Assert.DoesNotContain("▲", screen.Text(0));
        Assert.Contains("Modified", screen.Text(0));
        Assert.StartsWith("  ▾ docs", screen.Text(1));
        Assert.StartsWith("►   a.txt", screen.Text(2));
        Assert.StartsWith("  top.txt", screen.Text(5));
        Assert.DoesNotContain(HeaderPath, screen.Text(6));
        Assert.True(view.IsSearching);
        Assert.Equal(FindMode.Name, view.SearchMode);
        Assert.Equal(string.Empty, view.SearchTerms);
        Assert.Equal(tree.Root, view.SearchScope);
        Assert.Equal(5, view.Entries.Count);
        Assert.Equal(tree.A, view.Current!.FullPath);
        Assert.Empty(view.GivenCollapsed);
    }

    [Fact]
    public void A_find_with_words_lists_the_owner_rows_then_the_header_then_the_results_one_level_deeper()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The owner's a.txt, b.txt, c.txt and top.txt are the results too, but the owner's row shows them, so only d, e and f are results. Their folder
        // has three of them, so it is a directory row below the header.
        TerminalScreen screen = screens[^1];
        Assert.Equal(10, view.Entries.Count);
        Assert.Equal(tree.Root, view.Entries[5].FullPath);
        Assert.Equal(tree.Docs, view.Entries[6].FullPath);
        Assert.Equal(3, view.MatchCount);
        Assert.Equal(tree.A, view.Current!.FullPath);
        Assert.StartsWith("  ▾ Found", screen.Text(6));
        Assert.StartsWith("    ▾ docs", screen.Text(7));
        Assert.Equal(new HashSet<string> { tree.D, tree.E, tree.F }, view.Entries.Skip(7).Select(entry => entry.FullPath).ToHashSet());
        Assert.StartsWith("      ", screen.Text(8));
        Assert.Equal("txt", view.SearchTerms);
    }

    [Fact]
    public void A_result_that_is_a_file_of_the_owner_is_left_out_and_not_counted_but_a_folder_result_is_not()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("doc"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // docs is found by its name. The owner gives docs too, as a directory row, which is not a file, so the result is listed as well.
        Assert.Equal(7, view.Entries.Count);
        Assert.Equal(tree.Docs, view.Entries[6].FullPath);
        Assert.Equal(1, view.MatchCount);
    }

    [Fact]
    public void The_header_shows_when_the_find_has_no_results()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("zzz"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.Equal(6, view.Entries.Count);
        Assert.Equal(tree.Root, view.Entries[5].FullPath);
        Assert.Equal(0, view.MatchCount);
        Assert.StartsWith("  ▾ Found in ~/src/cmdr", screens[^1].Text(6));
    }

    [Fact]
    public void Without_a_GivenSource_a_find_has_no_header_and_the_results_keep_their_depth()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The results are the seven files, with their folder as a directory row at the top level: no owner rows, no header.
        Assert.Equal(8, view.Entries.Count);
        Assert.Equal(7, view.MatchCount);
        Assert.DoesNotContain(view.Entries, entry => entry.FullPath == tree.Root);
    }

    [Fact]
    public void Same_folder_collapses_in_each_part_on_its_own_and_the_cursor_stays_in_its_part_as_results_arrive()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),

            // The owner's docs row collapses its own rows: the results' docs row is still expanded.
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(7, view.Entries.Count),
            () => Assert.Empty(view.GivenCollapsed),

            // The results' docs row collapses its own rows, and the owner's docs row stays collapsed.
            () => MoveTo(view, 3),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(4, view.Entries.Count),
            () => view.Refresh(),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.Equal(4, view.Entries.Count);
        Assert.Equal(tree.Docs, view.Current!.FullPath);
        Assert.StartsWith("  ▸ docs", screens[^1].Text(1));
        Assert.StartsWith("►   ▸ docs", screens[^1].Text(4));
        Assert.Empty(view.GivenCollapsed);
    }

    [Fact]
    public void A_row_that_leaves_its_part_goes_to_the_same_folder_in_the_other_part_on_refresh()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 0),
            () => view.GivenSource = Owner(tree, rows: [TreeRows(tree)[4]]),
            () => view.Refresh(),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The owner no longer gives docs, so the cursor goes to the results' docs row, the same folder in the other part. The owner's files of docs
        // are not given any more either, so they are results, and the owner gives top.txt alone: one row, the header, the folder and six files.
        Assert.Equal(9, view.Entries.Count);
        Assert.Equal(tree.Docs, view.Current!.FullPath);
        Assert.StartsWith("►   ▾ docs", screens[^1].Text(3));
    }

    [Fact]
    public void Collapsing_a_row_of_a_find_with_words_keeps_the_cursor_on_that_row_while_the_results_arrive()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);
        int expanded = 0;

        // The find with words keeps its own collapsed rows, so the owner's set is not changed; the rows below docs are the ones that go.
        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("b"),
            () => MoveTo(view, 0),
            () => expanded = view.Entries.Count,
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(view.Entries.Count < expanded),
            () => Assert.Empty(view.GivenCollapsed));
    }

    [Fact]
    public void Left_and_Right_collapse_the_owner_rows_of_an_empty_find_in_the_owner_set_and_Right_on_a_file_asks_for_its_preview()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);
        var previews = new List<string>();
        view.PreviewRequested += entry => previews.Add(entry.FullPath);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(2, view.Entries.Count),
            () => Assert.Equal([tree.Docs], view.GivenCollapsed),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Empty(view.GivenCollapsed),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal([tree.A], previews),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    [Fact]
    public void The_owner_set_of_collapsed_rows_is_kept_when_the_find_ends_and_a_find_with_words_keeps_its_own()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => view.EndFind(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(2, view.Entries.Count),
            () => view.Search(string.Empty),
            () => Assert.Equal(2, view.Entries.Count),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),

            // A find with words has its own collapsed rows, which start empty: the owner's docs row is expanded here.
            () => Assert.Equal(10, view.Entries.Count),
            () => Assert.Single(view.GivenCollapsed),
            () => view.Search(string.Empty),
            () => Assert.Equal(2, view.Entries.Count));

        Assert.Equal([tree.Docs], view.GivenCollapsed);
    }

    [Fact]
    public void Blank_words_after_words_begin_the_find_again_with_its_scope_and_its_collapsed_rows_cleared()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 6),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(7, view.Entries.Count),
            () => view.Narrow(tree.Docs),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(tree.Docs, view.SearchScope),
            () => view.Search(string.Empty),
            () => Assert.Equal(tree.Root, view.SearchScope),
            () => Assert.False(view.CanScopeBack),
            () => Assert.Equal(5, view.Entries.Count),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(10, view.Entries.Count));
    }

    [Fact]
    public void Blank_words_after_words_clear_the_folders_hidden_from_the_find()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 6),

            // Ctrl+D hides the results' docs folder, and with it its three results.
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(0, view.MatchCount),
            () => Assert.Equal(6, view.Entries.Count),
            () => view.Search(string.Empty),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(3, view.MatchCount),
            () => Assert.Equal(10, view.Entries.Count));
    }

    [Fact]
    public void The_owner_is_asked_for_its_rows_when_the_find_changes_and_not_as_results_arrive()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        var asked = new List<GivenRequest>();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree, asked: asked);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.Single(asked),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(2, asked.Count),
            () => Assert.Equal("txt", asked[^1].Terms),
            () => Assert.Equal(tree.Root, asked[^1].Scope),
            () => view.Refresh(),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(3, asked.Count),
            () => view.RefreshGiven(),
            () => Assert.Equal(4, asked.Count),
            () => view.Narrow(tree.Docs),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(5, asked.Count),
            () => Assert.Equal(tree.Docs, asked[^1].Scope),
            () => view.Filter = _ => true,
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(6, asked.Count),
            () => view.Search(string.Empty),
            () => Assert.Equal(7, asked.Count),
            () => Assert.Equal(tree.Root, asked[^1].Scope),
            () => Assert.Empty(asked[^1].Hidden));
    }

    [Fact]
    public void Ctrl_D_hides_a_folder_in_both_states_and_does_nothing_on_a_header_or_a_file()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        var asked = new List<GivenRequest>();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.GivenSource = Owner(tree, asked: asked);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Contains(tree.Docs, asked[^1].Hidden),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => MoveTo(view, 1),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Equal(2, asked.Count),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(3, asked.Count),
            () => Assert.Equal(6, view.Entries.Count),
            () => MoveTo(view, 5),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Equal(3, asked.Count),
            () => Assert.Equal(6, view.Entries.Count));
    }

    [Fact]
    public void Narrowing_to_a_folder_outside_the_folder_searches_there_and_ScopeBack_returns()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Docs),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => view.Narrow(tree.Root),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(tree.Root, view.SearchScope),
            () => Assert.True(view.CanScopeBack),
            () => Assert.Equal(tree.Docs, view.Folder),
            () => Assert.Contains(view.Entries, entry => entry.FullPath == tree.Top),
            () => view.ScopeBack(),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(tree.Docs, view.SearchScope),
            () => Assert.False(view.CanScopeBack));
    }

    [Fact]
    public void Enter_in_an_empty_find_raises_FolderActivated_on_a_folder_and_FileActivated_on_a_file_and_narrows_nothing()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);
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
            () => view.Search(string.Empty),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([tree.Docs], folders),
            () => MoveTo(view, 1),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([tree.A], files),
            () => Host.Mouse(app, MouseFlags.LeftButtonDoubleClicked, 5, 1),
            () => Assert.Equal([tree.Docs, tree.Docs], folders),
            () => Assert.True(view.IsSearching));

        Assert.Equal(tree.Root, view.SearchScope);
        Assert.False(view.CanScopeBack);
        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void Enter_in_a_find_with_words_narrows_to_a_folder_and_on_the_header_of_the_scope_it_does_nothing()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);
        var folders = new List<string>();
        view.FolderActivated += entry => folders.Add(entry.FullPath);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(tree.Docs, view.SearchScope),
            () => Assert.True(view.CanScopeBack),
            () => MoveTo(view, 5),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.False(view.IsSearchRunning),
            () => Assert.Equal(tree.Docs, view.SearchScope));

        Assert.Empty(folders);
        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void Backspace_and_letters_are_left_to_the_owner_in_a_name_find_and_a_content_find_uses_them()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.False(Host.Key(view, Key.Backspace)),
            () => Assert.False(Host.Key(view, Key.Backspace.WithShift)),
            () => Assert.False(Host.Key(view, new Key('t'))),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(1, view.MarkedCount),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.False(Host.Key(view, Key.Backspace)),
            () => Assert.False(Host.Key(view, new Key('t'))),
            () => Assert.Equal("txt", view.SearchTerms),
            () => view.SearchContent(new ContentQuery(new SearchQuery("zzz", CaseSensitive: false, WholeWord: false, Regex: false))),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.False(Host.Key(view, Key.Backspace.WithShift)),
            () => Assert.True(Host.Key(view, new Key('t'))));

        Assert.Equal(FindMode.Content, view.SearchMode);
    }

    [Fact]
    public void Space_marks_a_row_but_never_a_header_and_Ctrl_A_marks_the_rows_but_not_the_header_and_Selected_lists_a_folder_once()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 5),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(0, view.MarkedCount),
            () => Assert.Empty(view.Selected),
            () => MoveTo(view, 4),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal([tree.Top], view.Selected.Select(entry => entry.FullPath)),
            () => MoveTo(view, 5),
            () => Assert.True(Host.Key(view, Key.InsertChar)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.True(Host.Key(view, Key.A.WithCtrl)));

        Assert.Equal(8, view.MarkedCount);
        Assert.Equal(8, view.Selected.Count);
        Assert.DoesNotContain(view.Selected, entry => entry.FullPath == tree.Root);
        Assert.Equal(1, view.Selected.Count(entry => entry.FullPath == tree.Docs));
    }

    [Fact]
    public void Shift_movement_and_the_clicks_never_mark_a_header()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 4),

            // A run from top.txt over the header marks top.txt alone, then the results' docs folder too.
            () => Assert.True(Host.Key(view, Key.CursorDown.WithShift)),
            () => Assert.Equal(tree.Root, view.Current!.FullPath),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithShift)),
            () => Assert.Equal(2, view.MarkedCount),

            // Ctrl+click and Shift+click on the header move the cursor there and mark nothing.
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 6),
            () => Assert.Equal(2, view.MarkedCount),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 6),
            () => Assert.Equal(2, view.MarkedCount),

            // A Shift+click from the header to the fourth result below it marks the results, and not the header.
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 10),
            () => Assert.Equal(5, view.MarkedCount));

        Assert.DoesNotContain(view.Selected, entry => entry.FullPath == tree.Root);
    }

    [Fact]
    public void A_header_is_never_drawn_marked_and_a_folder_in_both_parts_is_drawn_marked_in_both()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 0),
            () => Assert.True(Host.Key(view, Key.Space)));

        // The mark is by path, so the owner's docs row and the results' docs row are both marked; the header is not.
        TerminalScreen screen = screens[^1];
        Assert.Equal('*', screen.Text(1)[1]);
        Assert.Equal('*', screen.Text(7)[1]);
        Assert.Equal(' ', screen.Text(6)[1]);
    }

    [Fact]
    public void A_find_that_starts_from_a_listing_starts_with_no_marks()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(1, view.MarkedCount),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void RefreshGiven_keeps_the_cursor_on_its_row_asks_again_and_searches_nothing_and_does_nothing_outside_a_name_find()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        var asked = new List<GivenRequest>();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree, asked: asked);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveTo(view, 1),
            () => view.RefreshGiven(),
            () => Assert.Equal(2, asked.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath),
            () => Assert.False(view.IsSearchRunning),
            () => Assert.Equal(3, view.MatchCount),
            () => view.EndFind(),
            () => view.RefreshGiven(),
            () => Assert.Equal(2, asked.Count));
    }

    [Fact]
    public void RefreshGiven_clamps_the_cursor_to_its_index_when_its_row_is_no_longer_given()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => MoveTo(view, 2),
            () => Assert.Equal(tree.B, view.Current!.FullPath),
            () => view.GivenSource = Owner(tree, rows: TreeRows(tree).Take(2).ToArray()),
            () => view.RefreshGiven(),
            () => Assert.Equal(2, view.Entries.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath));
    }

    [Fact]
    public void Cancel_in_an_empty_find_returns_false_and_the_find_goes_on()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.False(view.Cancel()),
            () => Assert.True(view.IsSearching),
            () => Assert.Equal(FindMode.Name, view.SearchMode),
            () => Assert.Equal(5, view.Entries.Count));
    }

    [Fact]
    public void An_empty_find_with_no_rows_shows_the_empty_text_the_owner_gives()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = _ => new GivenRows([], FoundLabel, HeaderPath, EmptyText);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        Assert.Contains(EmptyText, screens[^1].Text(1));
    }

    [Fact]
    public void A_faint_row_is_faint_in_its_name_and_cells()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", []),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", [], Faint: true),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Assert.Equal(TextStyle.Faint, screen.At("a.txt").Style & TextStyle.Faint);
        int typeColumn = screen.Text(3).LastIndexOf(".txt", StringComparison.Ordinal);
        Assert.True(typeColumn > 0);
        Assert.Equal(TextStyle.Faint, screen.Cells[3][typeColumn].Attribute.Style & TextStyle.Faint);
        Assert.Equal(TextStyle.None, screen.At("top.txt").Style & TextStyle.Faint);
    }

    [Fact]
    public void A_pinned_name_is_a_block_of_its_colour_on_any_row_and_a_marked_one_is_dimmed_unless_it_is_pinned()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", [], Pinned: true),
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", [], Pinned: true),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", []),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.End),
            () => Host.Key(view, Key.Space));

        TerminalScreen screen = screens[^1];
        Color file = PickerColors.Name(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Color folder = PickerColors.FolderName(screen.Normal.Background, app.Driver.DefaultAttribute);
        Assert.Equal(SelectionColors.OnOwnColor(file, TextStyle.Bold, dimmed: false), screen.At("top"));
        Assert.Equal(SelectionColors.OnOwnColor(folder, TextStyle.Bold, dimmed: false), screen.At("docs"));
        Assert.Equal(SelectionColors.OnOwnColor(file, TextStyle.Bold, dimmed: true), screen.At("a.txt"));
        Assert.StartsWith(" *top.txt", screen.Text(1));
        Assert.StartsWith("  ▾ docs", screen.Text(2));
        Assert.StartsWith("►*  a.txt", screen.Text(3));

        // The block is the name's only: the rest of the row is the row's own.
        Assert.Equal(screen.Normal.Background, screen.Cells[1][12].Attribute.Background);
    }

    [Fact]
    public void IsPinned_gives_the_block_to_the_folders_and_files_of_a_listing_and_of_a_name_find_but_not_to_a_header()
    {
        using var tree = new Tree();
        string zeta = tree.Temp.AddFolder("zeta");
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree, []);
        view.IsPinned = path => path == tree.Root || path == tree.Docs || path == zeta || path == tree.Top || path == tree.A;

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => view.Search("zeta"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        TerminalScreen listing = screens[1];
        Color file = PickerColors.Name(listing.Normal.Background, app.Driver!.DefaultAttribute);
        Color folder = PickerColors.FolderName(listing.Normal.Background, app.Driver.DefaultAttribute);
        Attribute fileBlock = SelectionColors.OnOwnColor(file, TextStyle.Bold, dimmed: false);
        Attribute folderBlock = SelectionColors.OnOwnColor(folder, TextStyle.Bold, dimmed: false);
        Assert.Equal(folderBlock, listing.At("docs"));
        Assert.Equal(folderBlock, listing.At("zeta"));
        Assert.Equal(fileBlock, listing.At("top"));

        // The run's folder row and a result in it; the header's folder is the searched one, which is pinned too.
        TerminalScreen run = screens[3];
        Assert.Equal(folderBlock, run.At("docs"));
        Assert.Equal(fileBlock, run.At("a."));
        Assert.Equal(folder, run.At("cmdr").Foreground);

        TerminalScreen result = screens[^1];
        Assert.Equal(folder, result.At("cmdr").Foreground);
        int row = Enumerable.Range(0, Height).Single(y => result.Text(y).Contains("zeta", StringComparison.Ordinal));

        // The whole name matched, so its block is of the match colour.
        Color match = PickerColors.Match(result.Normal.Background, app.Driver.DefaultAttribute);
        Attribute matchBlock = SelectionColors.OnOwnColor(match, TextStyle.Bold, dimmed: false);
        Assert.Equal(matchBlock, result.Cells[row][result.Text(row).IndexOf("zeta", StringComparison.Ordinal)].Attribute);
    }

    [Fact]
    public void IsPinned_gives_the_block_to_the_folder_and_file_rows_of_a_content_find_and_not_to_its_line_rows()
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
            () => view.SearchContent(new ContentQuery(new SearchQuery("text", CaseSensitive: false, WholeWord: false, Regex: false))),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () =>
            {
                view.IsPinned = path => path == tree.Docs || path == tree.Top;
                view.SetNeedsDraw();
            },
            () => { });

        TerminalScreen plain = screens[3];
        TerminalScreen pinned = screens[^1];
        Color file = PickerColors.Name(pinned.Normal.Background, app.Driver!.DefaultAttribute);
        Color folder = PickerColors.FolderName(pinned.Normal.Background, app.Driver.DefaultAttribute);
        Assert.Equal(SelectionColors.OnOwnColor(folder, TextStyle.Bold, dimmed: false), pinned.At("docs"));
        Assert.Equal(SelectionColors.OnOwnColor(file, TextStyle.Bold, dimmed: false), pinned.At("top"));
        int line = 1 + Enumerable.Range(0, Height).Single(y => pinned.Text(y).Contains("top.txt", StringComparison.Ordinal));
        Assert.Contains("1 text", pinned.Text(line));
        Assert.Equal(plain.Cells[line].Select(cell => cell.Attribute), pinned.Cells[line].Select(cell => cell.Attribute));
    }

    [Fact]
    public void Matched_characters_of_a_given_row_are_bold_in_the_match_colour_as_in_a_name_find()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", []),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", [0, 1]),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, screen.At("a.").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("a.").Style & TextStyle.Bold);
    }

    [Fact]
    public void A_file_row_draws_its_directory_part_in_the_normal_foreground_and_its_name_in_the_file_colour()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        // The first row holds the cursor, so that the row under test is drawn as the other rows are.
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 0, false, "sub/deep/", "a.txt", []),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Color parents = screen.At("sub/").Foreground;
        Assert.Equal(parents, screen.At("deep/").Foreground);
        Assert.NotEqual(PickerColors.Name(screen.Normal.Background, app.Driver!.DefaultAttribute), parents);
        Assert.Equal(PickerColors.Name(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("a.txt").Foreground);
    }

    [Fact]
    public void A_merged_directory_row_draws_its_parent_folders_in_the_normal_foreground_and_its_last_folder_in_the_folder_colour()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.Folder(tree.Root, "src/Termex"), 0, true, string.Empty, "src/Termex", []),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Color parents = screen.At("src/").Foreground;
        Assert.NotEqual(PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute), parents);
        Assert.Equal(PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("Termex").Foreground);
    }

    [Fact]
    public void A_match_in_the_directory_part_of_a_given_row_takes_the_match_colour_and_keeps_the_other_parts_as_they_are()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.File(tree.Docs, "a.txt"), 0, false, "sub/", "a.txt", [1, 2]),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, screen.At("ub").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("ub").Style & TextStyle.Bold);
        Assert.NotEqual(match, screen.At("sub/").Foreground);
        Assert.Equal(TextStyle.None, screen.At("sub/").Style & TextStyle.Bold);
    }

    [Fact]
    public void The_label_of_a_row_is_drawn_in_the_normal_foreground_and_is_not_matched_by_the_positions_of_the_name()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        GivenRow[] rows =
        [
            new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
            new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", [0], Label: "In "),
        ];
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        TerminalScreen screen = screens[^1];
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.NotEqual(PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("In ").Foreground);
        Assert.NotEqual(match, screen.At("In ").Foreground);
        Assert.Equal(match, screen.At("docs").Foreground);
    }

    [Fact]
    public void A_header_whose_path_does_not_fit_is_cut_in_the_middle_so_that_its_last_folder_stays_visible()
    {
        const int narrow = 60;
        const string path = "~/projects/a-long-folder-name/another-long-folder-name/one-more-long-folder-name/lastfolder";
        using var tree = new Tree();
        using IApplication app = Host.Start(narrow, Height);
        FileListView view = Make.View(app);
        view.GivenSource = _ => new GivenRows([], FoundLabel, path, EmptyText);

        var screens = Host.Run(app, narrow, Height, [view], () => view.Open(tree.Root), () => view.Search("zzz"));

        TerminalScreen screen = screens[^1];
        Assert.Matches("^► ▾ Found in ~/.*….*/lastfolder", screen.Text(1));

        // The cursor is on the header, whose folder keeps its colour on the band of the current row.
        Assert.Equal(PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("lastfolder").Foreground);
    }

    [Fact]
    public void The_header_of_a_find_with_words_draws_its_label_in_the_section_colour_in_bold_and_its_parent_folders_in_the_normal_foreground_and_its_last_folder_in_the_folder_colour()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post);
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("zzz"),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        TerminalScreen screen = screens[^1];
        Color folder = PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute);

        // The label is the section colour, bold; the parent folders of the path are in the normal foreground, and the last folder is the folder colour.
        Assert.Equal(PickerColors.Section, screen.At("Found in ").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("Found in ").Style & TextStyle.Bold);
        Assert.NotEqual(folder, screen.At("~/src/").Foreground);
        Assert.NotEqual(PickerColors.Section, screen.At("~/src/").Foreground);
        Assert.Equal(TextStyle.None, screen.At("~/src/").Style & TextStyle.Bold);
        Assert.Equal(folder, screen.At("cmdr").Foreground);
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
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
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
    public void Opening_a_folder_or_going_back_or_up_ends_the_find()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Open(tree.Docs),
            () => view.Search(string.Empty),
            () => view.Back(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(FindMode.Name, view.SearchMode),
            () => Assert.Equal(tree.Root, view.Folder),
            () => view.Search(string.Empty),
            () => view.Forward(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Docs, view.Folder),
            () => view.Search(string.Empty),
            () => view.Up(),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    [Fact]
    public void A_name_find_that_replaces_an_empty_find_is_a_find_with_words_and_the_owner_set_is_not_applied_to_it()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.GivenSource = Owner(tree);
        view.GivenCollapsed.Add(tree.Docs);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.Equal(2, view.Entries.Count),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(FindMode.Name, view.SearchMode),
            () => Assert.Equal(10, view.Entries.Count),
            () => Assert.Equal(tree.Root, view.SearchScope));

        Assert.Equal("txt", view.SearchTerms);
    }

    [Fact]
    public void A_content_find_that_replaces_an_empty_find_is_a_new_find_with_no_owner_rows_or_header()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.GivenSource = Owner(tree);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => view.SearchContent(new ContentQuery(new SearchQuery("zzz", CaseSensitive: false, WholeWord: false, Regex: false))),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.Equal(FindMode.Content, view.SearchMode);
        Assert.NotNull(view.ContentQuery);
        Assert.Empty(view.Entries);
        Assert.DoesNotContain(HeaderPath, screens[^1].Text(1));
    }

    [Fact]
    public void A_collapsed_directory_row_of_the_owner_is_drawn_with_the_collapsed_glyph()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);
        view.GivenCollapsed.Add(tree.Docs);

        var screens = Host.Run(app, Width, Height, [view], () => view.Open(tree.Root), () => view.Search(string.Empty));

        Assert.StartsWith("  ▸ docs", screens[^1].Text(1));
        Assert.Equal(2, view.Entries.Count);
    }

    [Fact]
    public void Up_Down_PageUp_PageDown_Home_and_End_move_the_cursor_and_Shift_marks_the_rows_it_passes()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.True(Host.Key(view, Key.End)),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.Home)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithShift)),
            () => Assert.Equal(tree.B, view.Current!.FullPath),
            () => Assert.Equal(2, view.MarkedCount),
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.True(Host.Key(view, Key.PageDown)),
            () => Assert.Equal(tree.Top, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.PageUp)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath));
    }

    [Fact]
    public void Alt_Left_Alt_Right_Alt_Up_and_Ctrl_D_on_a_file_are_handled_and_do_nothing()
    {
        using var tree = new Tree();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Assert.True(Host.Key(view, Key.CursorLeft.WithAlt)),
            () => Assert.True(Host.Key(view, Key.CursorRight.WithAlt)),
            () => Assert.True(Host.Key(view, Key.CursorUp.WithAlt)),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath));

        Assert.False(view.CanScopeBack);
        Assert.False(view.CanScopeForward);
        Assert.Equal(tree.Root, view.Folder);
        Assert.Equal(FindMode.Name, view.SearchMode);
    }

    [Fact]
    public void A_left_click_on_a_header_in_a_name_find_sorts_nothing_and_a_right_click_on_the_modified_header_raises_its_menu()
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
        view.GivenSource = Owner(tree, rows);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 3, 0),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, view.HeaderBounds(FileListColumnMenu.Size)!.Value.X + 1, 0),
            () => Assert.Equal(["top.txt", "b.txt", "a.txt"], view.Entries.Select(entry => entry.Name)),
            () => Assert.Equal(FolderSortColumn.Name, view.SortColumn),
            () => view.Sort(FolderSortColumn.Size, false),
            () => Assert.Equal(["top.txt", "b.txt", "a.txt"], view.Entries.Select(entry => entry.Name)),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, view.HeaderBounds(FileListColumnMenu.Modified)!.Value.X + 1, 0));

        Assert.DoesNotContain("▲", screens[^1].Text(0));
        Assert.Equal([FileListColumnMenu.Modified], menus);
    }

    [Fact]
    public void The_owner_rows_are_not_filtered_by_the_list_and_a_Filter_change_asks_the_owner_again()
    {
        using var tree = new Tree();
        var asked = new List<GivenRequest>();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app);
        view.GivenSource = Owner(tree, asked: asked);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search(string.Empty),
            () => view.Filter = entry => entry.Name == "top.txt",
            () => Assert.Equal(2, asked.Count),
            () => Assert.Equal(5, view.Entries.Count),
            () => view.Refresh(),
            () => Assert.Equal(3, asked.Count),
            () => Assert.Equal(5, view.Entries.Count),
            () => Assert.Equal(tree.A, view.Current!.FullPath),
            () => Assert.Equal(FindMode.Name, view.SearchMode));

        Assert.True(view.IsSearching);
    }

    [Fact]
    public void A_blank_search_without_a_GivenSource_ends_the_find_as_it_did()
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
            () => view.Search("txt"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => view.Search(string.Empty),
            () => Assert.False(view.IsSearching),
            () => Assert.Equal(tree.Root, view.Folder));
    }

    [Fact]
    public void EndFind_then_a_new_empty_find_right_after_the_ending_load_keeps_the_new_find()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, grace: TimeSpan.Zero);
        view.GivenSource = Owner(tree);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => Settle.Loading(view, queue),
            () => view.Search(string.Empty),
            () =>
            {
                // As the browser shows the find again for another folder: the old find ends, and the new one begins at once.
                view.EndFind();
                view.Search(string.Empty);
            },

            // A load that is still pending is applied here, and it would end the new find.
            () => queue.DrainUntil(() => !view.IsLoading),
            () => Assert.Equal(tree.A, view.Current!.FullPath));

        Assert.True(view.IsSearching);
        Assert.Equal(FindMode.Name, view.SearchMode);
    }

    // The owner's rows over the tree: the docs folder with its files a.txt, b.txt and c.txt below it, then top.txt, unless other rows are given. The
    // owner answers with the rows and the texts, and records each request when a list is given one.
    private static Func<GivenRequest, GivenRows> Owner(Tree tree, GivenRow[]? rows = null, List<GivenRequest>? asked = null) =>
        request =>
        {
            asked?.Add(request);
            return new GivenRows(rows ?? TreeRows(tree), FoundLabel, HeaderPath, EmptyText);
        };

    // The tree's rows as the owner gives them: the docs folder with its files below it, then top.txt.
    private static GivenRow[] TreeRows(Tree tree) =>
    [
        new GivenRow(Entries.Folder(tree.Root, "docs"), 0, true, string.Empty, "docs", []),
        new GivenRow(Entries.File(tree.Docs, "a.txt"), 1, false, string.Empty, "a.txt", []),
        new GivenRow(Entries.File(tree.Docs, "b.txt"), 1, false, string.Empty, "b.txt", []),
        new GivenRow(Entries.File(tree.Docs, "c.txt"), 1, false, string.Empty, "c.txt", []),
        new GivenRow(Entries.File(tree.Root, "top.txt"), 0, false, string.Empty, "top.txt", []),
    ];

    // Puts the cursor on a row by its index: Home, then Down as many times.
    private static void MoveTo(FileListView view, int row)
    {
        Host.Key(view, Key.Home);
        for (int i = 0; i < row; i++)
        {
            Host.Key(view, Key.CursorDown);
        }
    }
}
