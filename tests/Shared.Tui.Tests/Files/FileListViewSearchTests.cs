using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// A candidate source that gives its entries one at a time, and waits between them, so a test decides when each result is published. Built for a
/// single run: the search function returns the same run each time.
/// </summary>
internal sealed class GatedSearch : IFileCandidateSource
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly FolderEntry[] _items;
    private readonly ManualResetEventSlim _start = new(false);
    private readonly ManualResetEventSlim _started = new(false);
    private readonly ManualResetEventSlim _finished = new(false);
    private readonly ManualResetEventSlim[] _reached;
    private readonly ManualResetEventSlim[] _proceed;

    public GatedSearch(params FolderEntry[] items)
    {
        _items = items;
        _reached = Enumerable.Range(0, items.Length).Select(_ => new ManualResetEventSlim(false)).ToArray();
        _proceed = Enumerable.Range(0, items.Length).Select(_ => new ManualResetEventSlim(false)).ToArray();
    }

    /// <summary>The search function to give the list.</summary>
    public Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> Function => Search.Over(this);

    /// <summary>The entries, given one at a time as the test releases them.</summary>
    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation) =>
        Run();

    /// <summary>Waits until the search has begun, so that it is running.</summary>
    public void WaitStarted() => Wait(_started);

    /// <summary>Lets the search begin reading its results.</summary>
    public void Start() => _start.Set();

    /// <summary>Waits until the first result has been handed over.</summary>
    public void WaitReachedFirst() => Wait(_reached[0]);

    /// <summary>Lets the search go on after result <paramref name="index"/>.</summary>
    public void Proceed(int index) => _proceed[index].Set();

    /// <summary>Waits until the search has yielded its last result.</summary>
    public void WaitFinished() => Wait(_finished);

    private IEnumerable<FolderEntry> Run()
    {
        _started.Set();
        Wait(_start);
        for (int i = 0; i < _items.Length; i++)
        {
            _reached[i].Set();
            yield return _items[i];
            Wait(_proceed[i]);
        }

        _finished.Set();
    }

    private static void Wait(ManualResetEventSlim gate)
    {
        if (!gate.Wait(Limit))
        {
            Assert.Fail("The search was not released in time.");
        }
    }
}

/// <summary>Searching below a folder: the publishing of results, the cursor during a search, and ending it.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewSearchTests
{
    [Fact]
    public void Results_are_published_while_the_search_waits_and_the_cursor_follows_its_entry_once_the_user_moves_it()
    {
        using var temp = new TempFolder();
        string root = temp.Root;
        var search = new GatedSearch(Entries.File(root, "zeta.txt"), Entries.File(root, "beta.txt"), Entries.File(root, "alpha.txt"));
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: search.Function, post: queue.Post, publishInterval: TimeSpan.FromMilliseconds(1));

        // By score, "alpha" has the "a" at the start of its name, and "beta" and "zeta" tie, so "beta" comes first.
        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(root),
            () => view.Search("a"),
            () => search.Start(),

            // The search is held after its first result: it is shown although no other result has come.
            () => queue.DrainUntil(() => view.Entries.Count == 1),
            () => Assert.Equal("zeta.txt", view.Current!.Name),
            () => search.Proceed(0),
            () => queue.DrainUntil(() => view.Entries.Count == 2),
            () => Assert.Equal(["beta.txt", "zeta.txt"], view.Entries.Select(e => e.Name)),
            () => Assert.Equal("beta.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => search.Proceed(1),
            () => queue.DrainUntil(() => view.Entries.Count == 3),
            () => Assert.Equal(["alpha.txt", "beta.txt", "zeta.txt"], view.Entries.Select(e => e.Name)),
            () => Assert.Equal("zeta.txt", view.Current!.Name),
            () => Assert.True(view.Cancel()),
            () => search.Proceed(2));
    }

    [Fact]
    public void A_refresh_during_a_search_keeps_the_rows_and_the_marks_until_the_new_results_are_complete()
    {
        using var temp = new TempFolder();
        string root = temp.Root;
        FolderEntry[] results = [Entries.File(root, "a1.txt"), Entries.File(root, "b1.txt")];
        var second = new GatedSearch(results);
        int runs = 0;
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: (folder, terms, excluded, filter) => runs++ == 0 ? Fixed(results)(folder, terms, excluded, filter) : second.Function(folder, terms, excluded, filter),
            post: queue.Post,
            publishInterval: TimeSpan.FromMilliseconds(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(root),
            () => view.Search("1"),
            () => queue.DrainUntil(() => view.Entries.Count == 2),
            () => Assert.True(Host.Key(view, Key.A.WithCtrl)),
            () => queue.Drain(),
            () => view.Refresh(),
            () => second.Start(),
            () => second.WaitReachedFirst(),
            () => queue.Drain(),
            () => Assert.Equal(2, view.Entries.Count),
            () => second.Proceed(0),
            () => second.Proceed(1),
            () => second.WaitFinished(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(2, view.MarkedCount));
    }

    [Fact]
    public void Cancelling_the_slow_read_that_ends_a_search_leaves_the_search_shown()
    {
        using var temp = new TempFolder();
        string root = temp.Root;
        using var gate = new ManualResetEventSlim(true);
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            read: (folder, _) =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return new FolderContents(folder, [Entries.File(folder, "listed.txt")], null);
            },
            search: Fixed(Entries.File(root, "n1.txt")),
            post: queue.Post,
            grace: TimeSpan.FromMilliseconds(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(root),
            () => queue.DrainUntil(() => view.Entries.Count == 1),
            () => view.Search("n"),
            () => queue.DrainUntil(() => view.Entries is [{ Name: "n1.txt" }]),
            () => gate.Reset(),
            () => view.Search(""),
            () => Assert.True(view.IsLoading),
            () => Assert.True(view.Cancel()),
            () => gate.Set(),
            () => Assert.True(view.IsSearching),
            () => Assert.Equal("n", view.SearchTerms),
            () => Assert.Equal("n1.txt", view.Current!.Name));
    }

    [Fact]
    public void While_a_search_has_no_results_yet_the_list_says_so_and_then_no_matches()
    {
        using var temp = new TempFolder();
        var search = new GatedSearch();
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: search.Function, post: queue.Post);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("zz"),
            () => search.WaitStarted(),
            () => search.Start(),
            () => search.WaitFinished(),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.Contains("Searching…", screens[2].Text(1));
        Assert.Contains("No matches.", screens[^1].Text(1));
        Assert.False(view.IsSearchTruncated);
    }

    [Fact]
    public void A_refresh_during_a_search_keeps_the_cursor_on_its_entry_when_it_is_found_again()
    {
        using var temp = new TempFolder();
        string root = temp.Root;
        var results = new[] { Entries.File(root, "a1.txt"), Entries.File(root, "b1.txt"), Entries.File(root, "c1.txt") };
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(results), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(root),
            () => view.Search("1"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal("a1.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => view.Refresh(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal("b1.txt", view.Current!.Name));
    }

    [Fact]
    public void Enter_on_a_folder_result_narrows_the_search_to_it_and_stays_in_the_find()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        temp.AddFile("notes.txt");
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(Entries.Folder(temp.Root, "sub"), Entries.File(temp.Root, "notes.txt")), post: queue.Post);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("s"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal("sub", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.Equal(temp.Root, view.Folder);
        Assert.Equal(sub, view.SearchScope);
        Assert.True(view.IsSearching);
        Assert.Equal("s", view.SearchTerms);
        Assert.True(view.CanScopeBack);
    }

    [Fact]
    public void Enter_on_a_file_result_raises_FileActivated_and_the_search_goes_on()
    {
        using var temp = new TempFolder();
        FolderEntry notes = Entries.File(temp.Root, "notes.txt");
        var activated = new List<string>();
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(notes), post: queue.Post);
        view.FileActivated += entry => activated.Add(entry.Name);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("n"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.True(Host.Key(view, Key.Enter)));

        Assert.Equal(["notes.txt"], activated);
        Assert.True(view.IsSearching);
    }

    [Fact]
    public void The_name_of_a_result_is_its_path_below_the_folder()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(Entries.File(sub, "x.txt")), post: queue.Post);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("x"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.Contains(Path.Combine("sub", "x.txt"), screens[^1].Text(1));
    }

    [Fact]
    public void A_search_that_reaches_the_result_limit_is_truncated()
    {
        using var temp = new TempFolder();
        // One more match than the search keeps, so that it reports that the results are truncated.
        FolderEntry[] results = Enumerable.Range(0, FolderSearch.DefaultMaxResults + 1)
            .Select(i => Entries.File(temp.Root, $"f{i}.txt"))
            .ToArray();
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(results), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("f"),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.True(view.IsSearchTruncated);
    }

    [Fact]
    public void Blank_search_ends_the_search_and_restores_the_cursor_the_folder_had_when_it_started()
    {
        using var temp = new TempFolder();
        temp.AddFile("r1.txt");
        temp.AddFile("r2.txt");
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(Entries.File(temp.Root, "r1.txt")), post: queue.Post);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => view.Search("1"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => view.Search("   "),
            () => Assert.Equal(["r1.txt", "r2.txt"], view.Entries.Select(e => e.Name)),
            () => Assert.Equal("r2.txt", view.Current!.Name));

        Assert.False(view.IsSearching);
        Assert.Equal(string.Empty, view.SearchTerms);
    }

    [Fact]
    public void Changing_the_filter_during_a_search_runs_it_again_with_the_filter()
    {
        using var temp = new TempFolder();
        var results = new[] { Entries.File(temp.Root, "a1.txt"), Entries.File(temp.Root, "b1.txt"), Entries.File(temp.Root, "c1.txt") };
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Fixed(results), post: queue.Post, publishInterval: TimeSpan.FromDays(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("1"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => view.Filter = entry => entry.Name != "a1.txt",
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(["b1.txt", "c1.txt"], view.Entries.Select(e => e.Name)));
    }

    [Fact]
    public void Words_typed_in_quick_succession_start_one_search_for_the_last_words_once_the_delay_has_passed()
    {
        using var temp = new TempFolder();
        var results = new[] { Entries.File(temp.Root, "abc.txt"), Entries.File(temp.Root, "other.txt") };
        var queue = new UiQueue();
        var started = new List<string>();
        Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> answer = Fixed(results);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: (folder, terms, excluded, filter) =>
            {
                started.Add(terms);
                return answer(folder, terms, excluded, filter);
            },
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1),
            searchDelay: TimeSpan.FromMilliseconds(200));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("a"),
            () => view.Search("ab"),
            () => view.Search("abc"),

            // Nothing starts at once, but the search shows as running.
            () => Assert.Empty(started),
            () => Assert.True(view.IsSearchRunning),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(["abc"], started),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(["abc.txt"], view.Entries.Select(e => e.Name)));

        Assert.Equal(["abc"], started);
    }

    [Fact]
    public void Blank_words_during_the_search_delay_cancel_the_pending_search()
    {
        using var temp = new TempFolder();
        var results = new[] { Entries.File(temp.Root, "abc.txt") };
        var queue = new UiQueue();
        var started = new List<string>();
        Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> answer = Fixed(results);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: (folder, terms, excluded, filter) =>
            {
                started.Add(terms);
                return answer(folder, terms, excluded, filter);
            },
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1),
            searchDelay: TimeSpan.FromMilliseconds(200));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("a"),
            () => view.Search(""),
            () => Assert.False(view.IsSearching),

            // Long enough for the delay to pass, if the search were still pending.
            () => Thread.Sleep(TimeSpan.FromMilliseconds(500)),
            () => queue.Drain(),
            () => Assert.Empty(started),
            () => Assert.False(view.IsSearchRunning));
    }

    [Fact]
    public void A_refresh_during_the_search_delay_runs_the_search_at_once()
    {
        using var temp = new TempFolder();
        var results = new[] { Entries.File(temp.Root, "abc.txt") };
        var queue = new UiQueue();
        var started = new List<string>();
        Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> answer = Fixed(results);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: (folder, terms, excluded, filter) =>
            {
                started.Add(terms);
                return answer(folder, terms, excluded, filter);
            },
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1),
            searchDelay: TimeSpan.FromMilliseconds(200));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("ab"),
            () => Assert.Empty(started),
            () => view.Refresh(),
            () => Assert.Equal(["ab"], started),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Assert.Equal(["abc.txt"], view.Entries.Select(e => e.Name)));

        Assert.Equal(["ab"], started);
    }

    /// <summary>A search that answers from a list, the way the real one does: by the fuzzy match of the words, and with the filter applied.</summary>
    private static Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> Fixed(params FolderEntry[] results) =>
        Search.Over(new EnumeratedSource(results));
}
