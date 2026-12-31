using System.Collections.Concurrent;
using System.Diagnostics;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The details a list reads after it shows the rows: which entries are read and in what order, how the results are published, and that a
/// result moves nothing, is kept for a search, and is dropped when it is late or the list is gone. The reads are held at gates, so no test sleeps.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewDetailsTests
{
    // A reader that gives each entry an owner named after it, and records the order and the count of its reads.
    private sealed class RecordingReader
    {
        public ConcurrentQueue<string> Order { get; } = new();
        public ConcurrentDictionary<string, int> Calls { get; } = new();

        public FileDetails Read(FolderEntry entry)
        {
            Order.Enqueue(entry.Name);
            Calls.AddOrUpdate(entry.Name, 1, (_, count) => count + 1);
            return new FileDetails("-rw-r--r--", $"owner-{entry.Name}", null);
        }
    }

    private static bool AllHaveDetails(FileListView view) => view.Entries.All(entry => entry.Details is not null);

    [Fact]
    public void Details_are_read_for_the_entries_in_the_order_shown_and_published_to_the_rows()
    {
        using var temp = new TempFolder();
        temp.AddFile("zeta.txt", 1);
        temp.AddFile("alpha.txt", 1);
        temp.AddFolder("docs");
        var reader = new RecordingReader();
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: queue.Post, details: reader.Read);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => queue.DrainUntil(() => AllHaveDetails(view)));

        Assert.Equal(["docs", "alpha.txt", "zeta.txt"], reader.Order.ToArray());
        Assert.Equal(["owner-docs", "owner-alpha.txt", "owner-zeta.txt"], view.Entries.Select(entry => entry.Details!.Owner));
    }

    [Fact]
    public void Details_move_neither_the_cursor_nor_the_marks_nor_the_sort()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1);
        temp.AddFile("b.txt", 1);
        temp.AddFile("c.txt", 1);
        var reader = new RecordingReader();
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        FileDetails Gated(FolderEntry entry)
        {
            gate.Wait();
            return reader.Read(entry);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: queue.Post, details: Gated);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorDown),
            () => view.Sort(FolderSortColumn.Name, ascending: false),
            () => gate.Set(),
            () => queue.DrainUntil(() => AllHaveDetails(view)));

        Assert.True(AllHaveDetails(view));
        Assert.Equal("b.txt", view.Current!.Name);
        Assert.Equal(["a.txt"], view.Selected.Select(entry => entry.Name));
        Assert.Equal(["c.txt", "b.txt", "a.txt"], view.Entries.Select(entry => entry.Name));
        Assert.Equal(FolderSortColumn.Name, view.SortColumn);
        Assert.False(view.SortAscending);
    }

    [Fact]
    public void Each_batch_of_details_raises_Changed_once_and_every_post_is_such_a_batch()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1);
        temp.AddFile("b.txt", 1);
        temp.AddFile("c.txt", 1);
        var reader = new RecordingReader();
        var queue = new UiQueue();
        int posts = 0;
        int changes = 0;
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: action =>
        {
            Interlocked.Increment(ref posts);
            queue.Post(action);
        }, details: reader.Read);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Changed += () => changes++,
            () => queue.DrainUntil(() => AllHaveDetails(view)));

        Assert.True(posts >= 1);
        Assert.Equal(posts, changes);
    }

    [Fact]
    public void Details_that_arrive_after_a_newer_listing_of_the_folder_are_dropped()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1);
        temp.AddFile("b.txt", 1);
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        int first = 0;
        FileDetails Stale(FolderEntry entry)
        {
            // The first read of the first listing is held. What it gives must not reach the second listing.
            if (Interlocked.Increment(ref first) == 1)
            {
                gate.Wait();
                return new FileDetails(null, "stale", null);
            }

            return new FileDetails(null, "fresh", null);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: queue.Post, details: Stale);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Open(temp.Root),
            () => queue.DrainUntil(() => AllHaveDetails(view)),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.Equal(["fresh", "fresh"], view.Entries.Select(entry => entry.Details!.Owner));
    }

    [Fact]
    public void Details_that_arrive_after_the_list_is_disposed_are_dropped_and_change_nothing()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1);
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        int changes = 0;
        FileDetails Gated(FolderEntry entry)
        {
            gate.Wait();
            return new FileDetails(null, "late", null);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: queue.Post, details: Gated);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Changed += () => changes++,
            () => view.Dispose(),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain());

        Assert.Equal(0, changes);
    }

    [Fact]
    public void A_search_that_publishes_again_keeps_the_details_of_results_it_already_had_and_reads_only_the_new_ones()
    {
        // The folder is empty, so the reads counted are the search's alone: the search's results name files that are not there.
        using var temp = new TempFolder();
        string first = Path.Combine(temp.Root, "first.txt");
        string second = Path.Combine(temp.Root, "second.txt");
        var reader = new RecordingReader();
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        IEnumerable<FolderEntry> Found()
        {
            yield return new FolderEntry("first.txt", first, false, false, 1, null);
            gate.Wait();
            yield return new FolderEntry("second.txt", second, false, false, 1, null);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, search: Search.Over(new EnumeratedSource(Found)), post: queue.Post, details: reader.Read, publishInterval: TimeSpan.FromMilliseconds(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => view.Entries.Count == 1 && view.Entries[0].Details is not null),
            () => gate.Set(),
            () => queue.DrainUntil(() => !view.IsSearchRunning && AllHaveDetails(view)));

        Assert.Equal(["first.txt", "second.txt"], view.Entries.Select(entry => entry.Name));
        Assert.Equal(1, reader.Calls["first.txt"]);
        Assert.Equal(1, reader.Calls["second.txt"]);
    }

    [Fact]
    public void Results_published_after_a_read_and_before_its_details_are_applied_do_not_read_the_entry_again()
    {
        using var temp = new TempFolder();
        string first = Path.Combine(temp.Root, "first.txt");
        string second = Path.Combine(temp.Root, "second.txt");
        var reader = new RecordingReader();
        var search = new ManualResetEventSlim(false);
        var read = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        int posts = 0;
        IEnumerable<FolderEntry> Found()
        {
            yield return new FolderEntry("first.txt", first, false, false, 1, null);
            search.Wait();
            yield return new FolderEntry("second.txt", second, false, false, 1, null);
        }

        FileDetails Gated(FolderEntry entry)
        {
            read.Wait();
            return reader.Read(entry);
        }

        // Nothing is drained while this waits, so the posts stay queued in the order they came.
        void AwaitPostAfter(ManualResetEventSlim gate)
        {
            int before = Volatile.Read(ref posts);
            gate.Set();
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref posts) > before, TimeSpan.FromSeconds(10)), "No post arrived.");
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: Search.Over(new EnumeratedSource(Found)),
            post: action =>
            {
                queue.Post(action);
                Interlocked.Increment(ref posts);
            },
            details: Gated,
            publishInterval: TimeSpan.FromMilliseconds(1));

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Search("txt"),
            () => queue.DrainUntil(() => view.Entries.Count == 1),
            () => AwaitPostAfter(search),
            () => AwaitPostAfter(read),
            () => queue.DrainUntil(() => !view.IsSearchRunning && view.Entries.Count == 2 && AllHaveDetails(view)));

        Assert.Equal(1, reader.Calls["first.txt"]);
        Assert.Equal(1, reader.Calls["second.txt"]);
    }

    [Fact]
    public void A_reader_that_throws_leaves_its_entry_without_details_and_the_others_are_still_read()
    {
        using var temp = new TempFolder();
        temp.AddFile("bad.txt", 1);
        temp.AddFile("good.txt", 1);
        var queue = new UiQueue();
        FileDetails Reader(FolderEntry entry) => entry.Name == "bad.txt"
            ? throw new InvalidOperationException("boom")
            : new FileDetails(null, "good", null);

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, post: queue.Post, details: Reader);

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root), () => queue.DrainUntil(() => AllHaveDetails(view)));

        Assert.Equal(new string?[] { null, "good" }, view.Entries.Select(entry => entry.Details!.Owner));
    }

    [Fact]
    public void A_listing_of_20000_entries_gets_its_details_in_few_batches_and_without_a_quadratic_wait()
    {
        using var temp = new TempFolder();
        var entries = new FolderEntry[20000];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = new FolderEntry($"file{i:D5}.txt", Path.Combine(temp.Root, $"file{i:D5}.txt"), false, false, i, null);
        }

        var queue = new UiQueue();
        int posts = 0;
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            read: (folder, _) => new FolderContents(folder, entries, null),
            post: action =>
            {
                Interlocked.Increment(ref posts);
                queue.Post(action);
            },
            details: entry => new FileDetails("-rw-r--r--", "owner", null));
        var watch = Stopwatch.StartNew();

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root), () => queue.DrainUntil(() => AllHaveDetails(view)));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"The details took {watch.Elapsed}.");
        Assert.True(posts <= 50, $"The details took {posts} batches.");
        Assert.Equal(20000, view.Entries.Count);
    }
}
