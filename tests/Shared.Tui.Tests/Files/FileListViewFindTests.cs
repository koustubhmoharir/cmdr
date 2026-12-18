using System.Text.RegularExpressions;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// A candidate source that gives the entries below the folder it is asked about, as a walk does, so that a search narrowed to a folder finds only
/// what is in it.
/// </summary>
internal sealed class FolderTreeSource : IFileCandidateSource
{
    private readonly FolderEntry[] _entries;

    public FolderTreeSource(params FolderEntry[] entries) => _entries = entries;

    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation) =>
        _entries.Where(entry => entry.FullPath.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
}

/// <summary>
/// The find session of a list: the tree of results (Left, Right, Enter on a folder, Ctrl+D), the scopes (Alt+Left and Alt+Right), the marks of a
/// folder row, and how the matches are drawn. The keys are the list's own, as the screen gives them.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewFindTests
{
    // The tree the tests search: docs and src/Lib hold three matches each, misc holds one, and the root holds one. The names have an x in them and the
    // folders do not, so the query "x" matches the names only.
    private sealed class Tree : IDisposable
    {
        public Tree()
        {
            Temp = new TempFolder();
            Docs = Path.Combine(Temp.Root, "docs");
            Lib = Path.Combine(Temp.Root, "src", "Lib");
            Misc = Path.Combine(Temp.Root, "misc");
            X1 = Entries.File(Docs, "x1.txt");
            X2 = Entries.File(Docs, "x2.txt");
            X3 = Entries.File(Docs, "x3.txt");
            X4 = Entries.File(Lib, "x4.txt");
            X5 = Entries.File(Lib, "x5.txt");
            X6 = Entries.File(Lib, "x6.txt");
            X7 = Entries.File(Misc, "x7.txt");
            X8 = Entries.File(Temp.Root, "x8.txt");
            Source = new FolderTreeSource(X1, X2, X3, X4, X5, X6, X7, X8);
        }

        public TempFolder Temp { get; }

        public string Docs { get; }

        public string Lib { get; }

        public string Misc { get; }

        public FolderEntry X1 { get; }

        public FolderEntry X2 { get; }

        public FolderEntry X3 { get; }

        public FolderEntry X4 { get; }

        public FolderEntry X5 { get; }

        public FolderEntry X6 { get; }

        public FolderEntry X7 { get; }

        public FolderEntry X8 { get; }

        public FolderTreeSource Source { get; }

        public string Root => Temp.Root;

        public void Dispose() => Temp.Dispose();
    }

    [Fact]
    public void Left_collapses_an_expanded_directory_row_and_Right_expands_it_and_the_folder_never_changes()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.Docs),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.DoesNotContain(view.Entries, entry => entry.Name == "x1.txt"),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Contains(view.Entries, entry => entry.FullPath == tree.X1.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(Path.GetDirectoryName(view.Current!.FullPath), tree.Docs));

        Assert.Equal(tree.Root, view.Folder);
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void Left_on_a_result_moves_to_its_directory_row_and_Right_on_a_file_asks_for_its_preview_and_the_folder_does_not_change()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        var previews = new List<string>();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.PreviewRequested += entry => previews.Add(entry.FullPath);

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.X2.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal([tree.X2.FullPath], previews),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(view.Current!.IsFolder));

        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void Enter_on_a_directory_row_narrows_the_search_to_it_with_the_same_words_and_Alt_Left_and_Alt_Right_go_between_the_scopes()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.Docs),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(tree.Docs, view.SearchScope),
            () => Assert.Equal("x", view.SearchTerms),
            () => Assert.Equal(["x1.txt", "x2.txt", "x3.txt"], view.Entries.Select(entry => entry.Name).Order()),
            () => Assert.True(Host.Key(view, Key.CursorLeft.WithAlt)),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(tree.Root, view.SearchScope),
            () => Assert.Contains(view.Entries, entry => entry.FullPath == tree.Docs),
            () => Assert.True(Host.Key(view, Key.CursorRight.WithAlt)),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(tree.Docs, view.SearchScope));

        Assert.Equal(tree.Root, view.Folder);
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void Ctrl_D_hides_a_folder_and_its_results_for_the_rest_of_the_find_and_does_nothing_on_a_file()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.Docs),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.DoesNotContain(view.Entries, entry => PathStartsWith(entry.FullPath, tree.Docs)),
            () => Assert.NotEqual(tree.Docs, view.Current!.FullPath),
            () => Assert.Contains(view.Entries, entry => entry.FullPath == tree.X7.FullPath),
            () => CursorTo(view, tree.X8.FullPath),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => Assert.Equal(tree.X8.FullPath, view.Current!.FullPath));

        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void Space_on_a_directory_row_marks_the_folder_so_that_the_folder_is_what_is_selected()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.Docs),
            () => Assert.True(Host.Key(view, Key.Space)));

        Assert.Equal(1, view.MarkedCount);
        FolderEntry selected = Assert.Single(view.Selected);
        Assert.Equal(tree.Docs, selected.FullPath);
        Assert.True(selected.IsFolder);
    }

    [Fact]
    public void A_directory_row_has_its_glyph_and_its_results_are_indented_below_it()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        string[] lines = Enumerable.Range(0, 35).Select(y => screens[^1].Text(y)).ToArray();
        Assert.Contains(lines, line => line.Contains("▾ docs"));
        Assert.Contains(lines, line => line.Contains("▾ src/Lib"));
        Assert.Contains(lines, line => line.Contains("  x1.txt"));
        Assert.Contains(lines, line => line.Contains("x7.txt") && line.Contains("misc/"));
    }

    [Fact]
    public void Matched_characters_are_bold_and_orange_and_the_directory_part_is_in_the_normal_foreground()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        TerminalScreen screen = screens[^1];
        Color folderColour = PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.NotEqual(folderColour, screen.At("misc/").Foreground);
        Assert.Equal(PickerColors.Name(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("7.txt").Foreground);
        Assert.Equal(PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("x7.txt").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("x7.txt").Style & TextStyle.Bold);
        Assert.Equal(TextStyle.None, screen.At("x7.txt").Style & TextStyle.Underline);
        Assert.Equal(TextStyle.None, screen.At("7.txt").Style & TextStyle.Underline);
    }

    // The candidates of a search in two stages: the first are given at once, then the search waits until the test opens the gate, and then gives the second.
    // The search of a name find scores a name by where its match is, so the stages are placed by their score: a name that starts with the query scores
    // highest, then one with the query after a separator, then one with it at a camel-case hump, which is the order the tests rely on.
    private static IEnumerable<FolderEntry> Staged(ManualResetEventSlim gate, FolderEntry[] first, FolderEntry[] second)
    {
        foreach (FolderEntry entry in first)
        {
            yield return entry;
        }

        if (!gate.Wait(TimeSpan.FromSeconds(10)))
        {
            throw new TimeoutException("The test did not open the gate for the second stage of the search.");
        }

        foreach (FolderEntry entry in second)
        {
            yield return entry;
        }
    }

    // A list that searches the two stages, and publishes the results as they are found, so that a test sees each stage in turn.
    private static FileListView StagedView(IApplication app, UiQueue queue, ManualResetEventSlim gate, FolderEntry[] first, FolderEntry[] second) =>
        Make.View(
            app,
            search: Search.Over(new EnumeratedSource(() => Staged(gate, first, second))),
            post: queue.Post,
            publishInterval: TimeSpan.FromMilliseconds(5));

    // The number of rows shown under a folder, which counts the items of its groups and of its folder's flattened rows.
    private static int RowsUnder(FileListView view, string folder) => view.Entries.Count(entry => PathStartsWith(entry.FullPath, folder));

    // The text of every row of a screen, the rows that are empty included.
    private static string[] LinesOf(TerminalScreen screen) => Enumerable.Range(0, screen.Cells.Count).Select(screen.Text).ToArray();

    [Fact]
    public void A_group_that_gains_another_group_of_its_folder_before_it_keeps_the_cursor_on_the_first_group_of_the_folder()
    {
        using var temp = new TempFolder();
        string docs = Path.Combine(temp.Root, "docs");
        var queue = new UiQueue();
        var gate = new ManualResetEventSlim(false);
        FolderEntry[] first = [Entries.File(docs, "aX1.txt"), Entries.File(docs, "aX2.txt"), Entries.File(docs, "aX3.txt")];
        FolderEntry[] second =
        [
            Entries.File(docs, "x4.txt"),
            Entries.File(docs, "x5.txt"),
            Entries.File(docs, "x6.txt"),
            Entries.File(Path.Combine(temp.Root, "misc"), "a-x7.txt"),
        ];
        using IApplication app = Host.Start(120, 35);
        FileListView view = StagedView(app, queue, gate, first, second);

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.DrainUntil(() => RowsUnder(view, docs) == 3),
            () => CursorTo(view, docs),
            () => gate.Set(),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The cursor is on the group that was first in the folder before, which is now the first group, with the items of the new group below it.
        string[] lines = LinesOf(screens[^1]);
        int row = Array.FindIndex(lines, line => line.StartsWith("> ▾ docs", StringComparison.Ordinal));
        Assert.True(row >= 0, string.Join("\n", lines));
        Assert.StartsWith("    x4.txt", lines[row + 1], StringComparison.Ordinal);
        Assert.StartsWith("    x5.txt", lines[row + 2], StringComparison.Ordinal);
        Assert.StartsWith("    x6.txt", lines[row + 3], StringComparison.Ordinal);
        Assert.Equal(docs, view.Current!.FullPath);
        Assert.True(view.Current.IsFolder);
    }

    [Fact]
    public void A_group_that_is_dissolved_by_a_better_result_of_another_folder_moves_the_cursor_to_the_first_item_of_its_folder()
    {
        using var temp = new TempFolder();
        string docs = Path.Combine(temp.Root, "docs");
        string first = Path.Combine(docs, "x1.txt");
        var queue = new UiQueue();
        var gate = new ManualResetEventSlim(false);
        FolderEntry[] firstStage = [Entries.File(docs, "x1.txt"), Entries.File(docs, "x2.txt"), Entries.File(docs, "aX3.txt")];
        FolderEntry[] secondStage = [Entries.File(Path.Combine(temp.Root, "misc"), "a-x7.txt")];
        using IApplication app = Host.Start(120, 35);
        FileListView view = StagedView(app, queue, gate, firstStage, secondStage);

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.DrainUntil(() => RowsUnder(view, docs) == 3),
            () => CursorTo(view, docs),
            () => gate.Set(),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The misc result sits between two of the folder's results, so the folder has no group, and the cursor goes to its first item in the same part.
        Assert.Equal(first, view.Current!.FullPath);
        Assert.False(view.Current.IsFolder);
        string[] lines = LinesOf(screens[^1]);
        Assert.Contains(lines, line => line.StartsWith("> docs/x1.txt ", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("▾ docs") || line.Contains("▸ docs"));
    }

    [Fact]
    public void An_item_under_the_cursor_that_moves_into_a_new_group_of_its_folder_keeps_the_cursor_on_the_item()
    {
        using var temp = new TempFolder();
        string docs = Path.Combine(temp.Root, "docs");
        string item = Path.Combine(docs, "x1.txt");
        var queue = new UiQueue();
        var gate = new ManualResetEventSlim(false);
        FolderEntry[] firstStage = [Entries.File(docs, "x1.txt"), Entries.File(docs, "x2.txt")];
        FolderEntry[] secondStage = [Entries.File(docs, "aX3.txt")];
        using IApplication app = Host.Start(120, 35);
        FileListView view = StagedView(app, queue, gate, firstStage, secondStage);

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.DrainUntil(() => RowsUnder(view, docs) == 2),
            () => CursorTo(view, item),
            () => gate.Set(),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        // The item is now under the group of its folder, one level deeper, and the cursor is still on it.
        Assert.Equal(item, view.Current!.FullPath);
        Assert.False(view.Current.IsFolder);
        string[] lines = LinesOf(screens[^1]);
        Assert.Contains(lines, line => line.Contains("  ▾ docs", StringComparison.Ordinal));
        Assert.Contains(lines, line => Regex.IsMatch(line, "^> +x1\\.txt "));
    }

    [Fact]
    public void Collapsing_the_second_of_two_groups_of_one_folder_leaves_the_first_open_and_each_group_keeps_its_own_rows()
    {
        using var temp = new TempFolder();
        string docs = Path.Combine(temp.Root, "docs");
        var queue = new UiQueue();
        var gate = new ManualResetEventSlim(false);
        FolderEntry[] first = [Entries.File(docs, "aX1.txt"), Entries.File(docs, "aX2.txt"), Entries.File(docs, "aX3.txt")];
        FolderEntry[] second =
        [
            Entries.File(docs, "x4.txt"),
            Entries.File(docs, "x5.txt"),
            Entries.File(docs, "x6.txt"),
            Entries.File(Path.Combine(temp.Root, "misc"), "a-x7.txt"),
        ];
        using IApplication app = Host.Start(120, 35);
        FileListView view = StagedView(app, queue, gate, first, second);

        var screens = Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.DrainUntil(() => RowsUnder(view, docs) == 3),
            () => CursorTo(view, docs),
            () => gate.Set(),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => MoveDown(view, 5),
            () => Assert.Equal(docs, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorLeft)));

        string[] lines = LinesOf(screens[^1]);
        int open = Array.FindIndex(lines, line => line.Contains("▾ docs", StringComparison.Ordinal));
        Assert.StartsWith("    x4.txt", lines[open + 1], StringComparison.Ordinal);
        Assert.StartsWith("    x5.txt", lines[open + 2], StringComparison.Ordinal);
        Assert.StartsWith("    x6.txt", lines[open + 3], StringComparison.Ordinal);
        Assert.StartsWith("  misc/a-x7.txt", lines[open + 4], StringComparison.Ordinal);
        int collapsed = Array.FindIndex(lines, line => line.Contains("▸ docs", StringComparison.Ordinal));
        Assert.Equal(open + 5, collapsed);
        Assert.Single(lines.Where(line => line.Contains("▸ docs", StringComparison.Ordinal)));
        Assert.Single(lines.Where(line => line.Contains("▾ docs", StringComparison.Ordinal)));
        Assert.DoesNotContain(lines, line => line.Contains("aX", StringComparison.Ordinal));
    }

    [Fact]
    public void A_directory_part_that_does_not_fit_is_cut_in_the_middle_and_the_name_is_shown_with_its_match_at_its_columns()
    {
        using var temp = new TempFolder();
        string deep = Path.Combine(temp.Root, "alpha-folder-one", "bravo-folder-two", "charlie-folder-three", "delta");
        var queue = new UiQueue();
        using IApplication app = Host.Start(40, 6);
        // The shorter name of the same folder ranks first, so the cursor is on it, and the row of x1.txt is an ordinary row, drawn in its own colours.
        FileListView view = Make.View(
            app,
            search: Search.Over(new EnumeratedSource(Entries.File(deep, "x0.txt"), Entries.File(deep, "x1.txt"))),
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            40,
            6,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        TerminalScreen screen = screens[^1];
        int row = screen.RowOf("x1.txt");
        string text = screen.Text(row);
        Assert.Equal("  alpha-folder…three/delta/x1.txt│", text);
        int column = text.IndexOf("x1.txt", StringComparison.Ordinal);
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, screen.Cells[row][column].Attribute.Foreground);
        Assert.NotEqual(match, screen.Cells[row][column + 1].Attribute.Foreground);
        Assert.NotEqual(match, screen.Cells[row][column - 1].Attribute.Foreground);
    }

    [Fact]
    public void A_name_that_does_not_fit_alone_is_cut_at_its_end_and_its_match_stays_on_its_first_character()
    {
        using var temp = new TempFolder();
        string folder = Path.Combine(temp.Root, "alpha");
        var queue = new UiQueue();
        using IApplication app = Host.Start(40, 6);
        // The short name ranks first and holds the cursor, so the long name's row is an ordinary row, drawn in its own colours.
        FileListView view = Make.View(
            app,
            search: Search.Over(
                new EnumeratedSource(Entries.File(folder, "x.txt"), Entries.File(folder, "x-a-name-much-longer-than-the-row-can-show-at-all.txt"))),
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            40,
            6,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        TerminalScreen screen = screens[^1];
        int row = screen.RowOf("x-a-name");
        string text = screen.Text(row);
        Assert.StartsWith("  x-a-name-much-longer-than-the-…", text, StringComparison.Ordinal);
        Color match = PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute);
        int column = text.IndexOf("x-a-name", StringComparison.Ordinal);
        Assert.Equal(match, screen.Cells[row][column].Attribute.Foreground);
        Assert.NotEqual(match, screen.Cells[row][column + 1].Attribute.Foreground);
    }

    [Fact]
    public void Up_on_the_first_row_raises_UpFromTop_and_Up_on_a_lower_row_only_moves_the_cursor()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        int raised = 0;
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.UpFromTop += () => raised++;
        string first = null!;

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Host.Key(view, Key.Home),
            () => first = view.Current!.FullPath,
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.Equal(1, raised),
            () => Assert.Equal(first, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.Equal(1, raised),
            () => Assert.Equal(first, view.Current!.FullPath));
    }

    [Fact]
    public void Up_with_no_rows_raises_UpFromTop_and_Shift_Up_does_not()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        int raised = 0;
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        view.UpFromTop += () => raised++;

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("zzz"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Empty(view.Entries),
            () => Assert.True(Host.Key(view, Key.CursorUp.WithShift)),
            () => Assert.Equal(0, raised),
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.Equal(1, raised));
    }

    [Fact]
    public void Collapse_all_collapses_every_row_that_has_rows_below_and_the_cursor_goes_to_the_folder_row_above_it()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.X1.FullPath),
            () => Assert.True(view.CanCollapseAll),
            () => Assert.False(view.IsAnyCollapsed),
            () => view.CollapseAll(),
            () => Assert.True(view.IsAnyCollapsed),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.False(Shows(view, tree.X1.FullPath)),
            () => Assert.False(Shows(view, tree.X4.FullPath)),

            // misc has one result, so its row is a file row with the folder in its name, and it is not a directory row to collapse.
            () => Assert.True(Shows(view, tree.X7.FullPath)),
            () => Assert.True(Shows(view, tree.X8.FullPath)),
            () => view.ExpandAll(),
            () => Assert.False(view.IsAnyCollapsed),
            () => Assert.Equal(tree.Docs, view.Current!.FullPath),
            () => Assert.True(Shows(view, tree.X1.FullPath)),
            () => Assert.True(Shows(view, tree.X4.FullPath)));
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void Toggle_collapse_all_expands_when_only_one_row_is_collapsed_and_collapses_all_when_none_is()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => CursorTo(view, tree.Docs),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.True(view.IsAnyCollapsed),
            () => view.ToggleCollapseAll(),
            () => Assert.False(view.IsAnyCollapsed),
            () => Assert.True(Shows(view, tree.X1.FullPath)),
            () => view.ToggleCollapseAll(),
            () => Assert.True(view.IsAnyCollapsed),
            () => Assert.False(Shows(view, tree.X1.FullPath)),
            () => Assert.False(Shows(view, tree.X4.FullPath)));
    }

    [Fact]
    public void Collapse_all_does_nothing_outside_a_find()
    {
        using var tree = new Tree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(120, 35);
        FileListView view = Make.View(app, search: Search.Over(tree.Source), post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        int count = 0;

        Host.Run(
            app,
            120,
            35,
            [view],
            () => view.Open(tree.Root),
            () => Settle.Loading(view, queue),
            () => count = view.Entries.Count,
            () => Assert.False(view.CanCollapseAll),
            () => Assert.False(view.IsAnyCollapsed),
            () => view.CollapseAll(),
            () => view.ToggleCollapseAll(),
            () => view.ExpandAll(),
            () => Assert.Equal(count, view.Entries.Count));
        Assert.False(view.IsSearching);
    }

    // Whether the list shows a row of a path, as an entry of its rows.
    private static bool Shows(FileListView view, string path) => view.Entries.Any(entry => entry?.FullPath == path);

    // Moves the cursor down a number of rows with the list's keys.
    private static void MoveDown(FileListView view, int rows)
    {
        for (int i = 0; i < rows; i++)
        {
            Assert.True(Host.Key(view, Key.CursorDown));
        }
    }

    // Moves the cursor to the row of a path: Home, then down until the row is reached.
    private static void CursorTo(FileListView view, string path)
    {
        Host.Key(view, Key.Home);
        for (int i = 0; i < 60 && view.Current?.FullPath != path; i++)
        {
            Host.Key(view, Key.CursorDown);
        }

        Assert.Equal(path, view.Current?.FullPath);
    }

    private static bool PathStartsWith(string path, string folder) => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
