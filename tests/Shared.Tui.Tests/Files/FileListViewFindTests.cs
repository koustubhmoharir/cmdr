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
