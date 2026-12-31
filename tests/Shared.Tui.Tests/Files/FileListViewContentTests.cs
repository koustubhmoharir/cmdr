using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The content mode of the find session: the file rows with their line rows, the drawing of the line rows, the keys on them, the events they raise,
/// the republish that keeps the cursor on its line, and the scopes, hidden folders and errors of the content search. The files are real and the
/// search is the real engine on them.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewContentTests
{
    private const int Width = 120;
    private const int Height = 35;

    // The tree of the row tests: docs holds three files that match (a directory row), misc one (flattened), and the root one. Each file has one
    // matching line, so every file row has a line row below it.
    private sealed class NestedTree : IDisposable
    {
        public NestedTree()
        {
            Temp = new TempFolder();
            Docs = Path.Combine(Temp.Root, "docs");
            Misc = Path.Combine(Temp.Root, "misc");
            Directory.CreateDirectory(Docs);
            Directory.CreateDirectory(Misc);
            A1 = Write(Docs, "a1.txt", "find one");
            A2 = Write(Docs, "a2.txt", "find two");
            A3 = Write(Docs, "a3.txt", "find three");
            M1 = Write(Misc, "m1.txt", "find m");
            Top = Write(Temp.Root, "top.txt", "find top");
        }

        public TempFolder Temp { get; }

        public string Root => Temp.Root;

        public string Docs { get; }

        public string Misc { get; }

        public string A1 { get; }

        public string A2 { get; }

        public string A3 { get; }

        public string M1 { get; }

        public string Top { get; }

        public void Dispose() => Temp.Dispose();

        private static string Write(string folder, string name, string line)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, line + "\n");
            return path;
        }
    }

    // The tree of the drawing tests: text.txt holds four lines that match, with a tab, a control character, a long line whose match is far to the
    // right, and a tenth line, so that the line numbers are two columns wide. zz.txt holds one line that matches.
    private sealed class TextTree : IDisposable
    {
        public static readonly string[] Lines =
        [
            "x\tfind here",
            "ab\u0001cd find",
            new string('b', 100) + " find",
            "nothing",
            "nothing",
            "nothing",
            "nothing",
            "nothing",
            "nothing",
            "end find",
        ];

        public TextTree()
        {
            Temp = new TempFolder();
            Text = Path.Combine(Temp.Root, "text.txt");
            File.WriteAllText(Text, string.Join('\n', Lines) + "\n");
            Zz = Path.Combine(Temp.Root, "zz.txt");
            File.WriteAllText(Zz, "zz find\n");
        }

        public TempFolder Temp { get; }

        public string Root => Temp.Root;

        public string Text { get; }

        public string Zz { get; }

        public void Dispose() => Temp.Dispose();
    }

    [Fact]
    public void Each_file_row_has_its_matching_lines_below_it_and_a_folder_of_three_files_is_a_directory_row()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("► ▾ docs", screen.Text(0));
        Assert.StartsWith("    a1.txt  1", screen.Text(1));
        Assert.Equal("      1 find one", screen.Text(2));
        Assert.StartsWith("    a2.txt  1", screen.Text(3));
        Assert.Equal("      1 find two", screen.Text(4));
        Assert.StartsWith("    a3.txt  1", screen.Text(5));
        Assert.Equal("      1 find three", screen.Text(6));
        Assert.StartsWith("  misc/m1.txt  1", screen.Text(7));
        Assert.Equal("    1 find m", screen.Text(8));
        Assert.StartsWith("  top.txt  1", screen.Text(9));
        Assert.Equal("    1 find top", screen.Text(10));
        Assert.Equal(11, view.Entries.Count);
        Assert.Equal(5, view.MatchCount);
        Assert.Equal(5, view.ContentStatus!.MatchedLines);
    }

    [Fact]
    public void Line_rows_draw_the_number_in_a_gutter_the_tab_and_control_marks_and_a_far_match_after_an_ellipsis()
    {
        using var tree = new TextTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Press(view, Key.CursorDown, 5),
            () => Assert.Equal("zz.txt", view.Current!.Name));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  text.txt  4", screen.Text(0));
        Assert.Equal("     1 x find here", screen.Text(1));
        Assert.Equal("     2 ab·cd find", screen.Text(2));
        Assert.Equal("     3 …" + new string('b', 35) + " find", screen.Text(3));
        Assert.Equal("    10 end find", screen.Text(4));
        Assert.StartsWith("► zz.txt  1", screen.Text(5));
        Assert.Equal("     1 zz find", screen.Text(6));
    }

    [Fact]
    public void Line_numbers_and_the_file_count_are_dim_and_the_matches_are_in_the_match_colour_on_their_exact_cells()
    {
        using var tree = new TextTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Press(view, Key.CursorDown, 5));

        TerminalScreen screen = screens[^1];
        Terminal.Gui.Drawing.Attribute bg = screen.Normal;
        Color match = PickerColors.Match(bg.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, screen.At("find here").Foreground);
        Assert.Equal(TextStyle.Bold, screen.At("find here").Style & TextStyle.Bold);
        Assert.Equal(TextStyle.None, screen.At("here").Style & TextStyle.Bold);
        Assert.Equal(PickerColors.Directory, screen.At("1 x find here").Foreground);
        Assert.Equal(PickerColors.Directory, screen.At("10 end find").Foreground);

        // The count of the file row after its name: "text.txt" then two spaces and the count.
        int countColumn = screen.Text(0).IndexOf("text.txt  4", StringComparison.Ordinal) + "text.txt  ".Length;
        Assert.Equal(PickerColors.Directory, screen.Cells[0][countColumn].Attribute.Foreground);
    }

    [Fact]
    public void Left_collapses_an_expanded_file_row_and_Right_expands_it_and_Right_on_it_then_moves_to_its_first_line()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var previews = new List<ContentLine>();
        view.LinePreviewRequested += (_, line) => previews.Add(line);

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal(tree.A1, view.Current!.FullPath),
            () => Assert.Equal(11, view.Entries.Count),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(10, view.Entries.Count),
            () => Assert.Equal(tree.A1, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(11, view.Entries.Count),
            () => Assert.Equal(tree.A1, view.Current!.FullPath),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Empty(previews));

        Assert.StartsWith("►     1 find one", screens[^1].Text(2));
        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void Left_on_a_line_row_moves_to_its_file_row_and_Right_on_a_line_row_raises_the_preview_at_that_line()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var previews = new List<(string Path, int Line, string Text)>();
        view.LinePreviewRequested += (entry, line) => previews.Add((entry.FullPath, line.LineNumber, line.Text));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.CursorRight),
            () => Assert.Empty(previews),
            () => Host.Key(view, Key.CursorRight),
            () => Assert.Equal([(tree.A1, 1, "find one")], previews),
            () => Host.Key(view, Key.CursorLeft),
            () => Assert.Equal(tree.A1, view.Current!.FullPath),
            () => Assert.Equal(11, view.Entries.Count));
    }

    [Fact]
    public void Typed_letters_jump_between_the_file_rows_and_never_to_a_line_row()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        // The rows: docs/, a1.txt, its line, a2.txt, its line, ... A line row carries its file's entry, so landing on a1's line row would leave
        // the cursor's entry on a1; Ctrl+Down must reach a2 instead.
        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, new Key('a')),
            () => Assert.Equal(tree.A1, view.Current!.FullPath),
            () => Host.Key(view, Key.CursorDown.WithCtrl),
            () => Assert.Equal(tree.A2, view.Current!.FullPath));
    }

    [Fact]
    public void Enter_on_a_line_row_raises_LineActivated_and_Enter_on_a_file_row_raises_FileActivated()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var files = new List<string>();
        var lines = new List<(string Path, int Line)>();
        view.FileActivated += entry => files.Add(entry.FullPath);
        view.LineActivated += (entry, line) => lines.Add((entry.FullPath, line.LineNumber));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([tree.A1], files),
            () => Assert.Empty(lines),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal([(tree.A1, 1)], lines),
            () => Assert.Equal([tree.A1], files));
    }

    [Fact]
    public void Space_on_a_line_row_marks_its_file_and_a_range_over_a_file_and_its_lines_selects_the_file_once()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.Equal(tree.A1, Assert.Single(view.Selected).FullPath));

        Assert.Equal(1, view.MarkedCount);
        Assert.Equal(tree.A1, Assert.Single(view.Selected).FullPath);
    }

    [Fact]
    public void A_marked_range_from_a_file_row_to_its_line_row_selects_the_file_once()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.CursorDown.WithShift));

        Assert.Equal(1, view.MarkedCount);
        Assert.Equal(tree.A1, Assert.Single(view.Selected).FullPath);
    }

    [Fact]
    public void The_cursor_stays_on_its_line_row_when_a_republish_adds_a_file_before_it()
    {
        using var tree = new TextTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var previews = new List<(string Path, int Line)>();
        view.LinePreviewRequested += (entry, line) => previews.Add((entry.FullPath, line.LineNumber));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Press(view, Key.CursorDown, 3),
            () => File.WriteAllText(Path.Combine(tree.Root, "a0.txt"), "find first\n"),
            () => view.Refresh(),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal("a0.txt", view.Entries[0].Name),
            () => Host.Key(view, Key.CursorRight),
            () => Assert.Equal([(tree.Text, 3)], previews));
    }

    [Fact]
    public void A_name_find_narrowed_to_a_folder_keeps_the_scope_when_it_switches_to_content()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FolderEntry docs = Entries.Folder(tree.Root, "docs");
        FileListView view = Make.View(
            app,
            search: Search.Over(new FolderTreeSource(
                docs,
                Entries.File(tree.Docs, "a1.txt"),
                Entries.File(tree.Docs, "a2.txt"),
                Entries.File(tree.Docs, "a3.txt"),
                Entries.File(tree.Misc, "m1.txt"),
                Entries.File(tree.Root, "top.txt"))),
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.Search("docs"),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(tree.Docs, view.SearchScope),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.Equal(FindMode.Content, view.SearchMode);
        Assert.Equal(tree.Docs, view.SearchScope);
        Assert.Equal(["a1.txt", "a1.txt", "a2.txt", "a2.txt", "a3.txt", "a3.txt"], view.Entries.Select(entry => entry.Name).Order());
        Assert.Equal("find", view.SearchTerms);
    }

    [Fact]
    public void Ctrl_D_on_a_directory_row_hides_its_files_and_their_lines_in_content_mode()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal((5, 5), (view.ContentFileCount, view.MatchCount)),
            () => Host.Key(view, Key.Home),
            () => Assert.True(Host.Key(view, Key.D.WithCtrl)),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.Equal((2, 2), (view.ContentFileCount, view.MatchCount));
        Assert.DoesNotContain(view.Entries, entry => PathStartsWith(entry.FullPath, tree.Docs));
        Assert.Contains(view.Entries, entry => entry.FullPath == tree.M1);
        Assert.Contains(view.Entries, entry => entry.FullPath == tree.Top);
        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void An_invalid_regex_shows_its_error_and_no_rows()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var pattern = new SearchQuery("(", CaseSensitive: false, WholeWord: false, Regex: true);
        Assert.Null(SearchPattern.Create(pattern, out string? expected));
        Assert.NotNull(expected);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(new ContentQuery(pattern)),
            () => Assert.False(view.IsSearchRunning));

        Assert.Equal(expected, view.Error);
        Assert.NotNull(view.Error);
        Assert.Empty(view.Entries);
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void A_blank_pattern_ends_the_content_search_as_a_blank_name_search_does()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => view.SearchContent(Query(string.Empty)));

        Assert.False(view.IsSearching);
        Assert.Equal(FindMode.Name, view.SearchMode);
        Assert.Null(view.ContentQuery);
        Assert.Null(view.ContentStatus);
        Assert.Equal(3, view.Entries.Count);
        Assert.Equal(tree.Root, view.Folder);
    }

    [Fact]
    public void A_capped_content_search_reports_that_it_is_truncated_and_keeps_the_lines_it_found()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = CappedView(app, queue, maxLines: 2);

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        Assert.True(view.IsSearchTruncated);
        Assert.NotNull(view.ContentStatus);
        Assert.True(view.ContentStatus.Truncated);
        Assert.True(view.ContentStatus.Finished);
        Assert.Equal(2, view.MatchCount);
    }

    // A list whose content search keeps at most the given number of lines, through the constructor's seam for the search.
    private static FileListView CappedView(IApplication app, UiQueue queue, int maxLines) => new(
        app,
        null,
        null,
        null,
        queue.Post,
        TimeSpan.FromSeconds(10),
        TimeSpan.FromDays(1),
        null,
        null,
        TimeSpan.Zero,
        (folder, query, excluded) => CappedRun(folder, query, excluded, maxLines))
    {
        UseNerdIcons = false,
    };

    private static (ContentSearchRun? Run, string? Error) CappedRun(string folder, ContentQuery query, IReadOnlyList<string> excluded, int maxLines)
    {
        ContentSearchRun? run = ContentSearch.Start(folder, query, new ContentSearchOptions { MaxLines = maxLines, ExcludedFolders = excluded }, out string? error);
        return (run, error);
    }

    [Fact]
    public void A_content_search_draws_no_header_and_its_first_result_is_on_the_top_row()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("► ▾ docs", screen.Text(0));
        Assert.StartsWith("    a1.txt  1", screen.Text(1));
        Assert.Equal("      1 find one", screen.Text(2));
        for (int y = 0; y < Height; y++)
        {
            Assert.DoesNotContain("│", screen.Text(y));
        }

        Assert.DoesNotContain("Modified", screen.Text(0));
        Assert.DoesNotContain("Size", screen.Text(0));
        Assert.Null(view.HeaderBounds(FileListColumnMenu.Modified));
        Assert.Null(view.HeaderBounds(FileListColumnMenu.Size));
    }

    [Fact]
    public void A_click_in_a_content_search_selects_the_row_under_it_on_the_top_row_too()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 5, 3),
            () => Assert.Equal(tree.A2, view.Current!.FullPath),
            () => Assert.Equal(3, view.CursorBounds!.Value.Y),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 5, 0),
            () => Assert.Equal(Path.Combine(tree.Root, "docs"), view.Current!.FullPath),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 5, 2),
            () => Assert.Equal(tree.A1, view.Current!.FullPath));
    }

    [Fact]
    public void Ending_the_content_search_brings_the_header_back_with_its_columns()
    {
        using var tree = new NestedTree();
        var queue = new UiQueue();
        using IApplication app = Host.Start(Width, Height);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        var screens = Host.Run(
            app,
            Width,
            Height,
            [view],
            () => view.Open(tree.Root),
            () => view.SearchContent(Query("find")),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => view.SearchContent(Query(string.Empty)));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  Name", screen.Text(0));
        Assert.Contains("│", screen.Text(0));
        Assert.Contains("Modified", screen.Text(0));
        Assert.Contains("docs", screen.Text(1));
        Assert.Equal(3, view.Entries.Count);
        Assert.NotNull(view.HeaderBounds(FileListColumnMenu.Modified));
    }

    // A content query for the text, case-insensitive, as a plain text.
    private static ContentQuery Query(string text) => new(new SearchQuery(text, CaseSensitive: false, WholeWord: false, Regex: false));

    // Presses a key the given number of times.
    private static void Press(FileListView view, Key key, int times)
    {
        for (int i = 0; i < times; i++)
        {
            Host.Key(view, key);
        }
    }

    private static bool PathStartsWith(string path, string folder) => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal);
}
