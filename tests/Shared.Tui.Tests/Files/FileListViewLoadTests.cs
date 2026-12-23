using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>Reading folders: the order of the entries, the wait for a read, supersession, fallback for a missing folder, errors and history.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewLoadTests
{
    [Fact]
    public void Opening_a_folder_lists_its_folders_first_and_puts_the_cursor_on_the_first_row()
    {
        using var temp = new TempFolder();
        temp.AddFile("zeta.log", 10);
        temp.AddFile("alpha.txt", 1536);
        temp.AddFolder("docs");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.Equal(temp.Root, view.Folder);
        Assert.Equal(["docs", "alpha.txt", "zeta.log"], view.Entries.Select(e => e.Name));
        Assert.Equal("docs", view.Current!.Name);
    }

    [Fact]
    public void A_slow_read_keeps_the_old_folder_and_its_cursor_and_ignores_Enter_until_it_is_applied()
    {
        using var first = new TempFolder();
        first.AddFolder("sub");
        using var slow = new TempFolder();
        slow.AddFile("late.txt", 1);
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        FolderContents Read(string folder, CancellationToken cancellation)
        {
            if (folder == slow.Root)
            {
                gate.Wait();
            }

            return FolderListing.Read(folder, cancellation);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, Read, post: queue.Post, grace: TimeSpan.Zero);
        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(first.Root),
            () => Settle.Loading(view, queue),
            () => view.Open(slow.Root),
            () => Assert.True(view.IsLoading),
            () => Assert.Equal(first.Root, view.Folder),
            () => Assert.Equal("sub", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal(first.Root, view.Folder),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(slow.Root, view.Folder));

        Assert.False(view.IsLoading);
        Assert.Equal("late.txt", view.Current!.Name);
        Assert.Contains("late.txt", screens[^1].Text(1));
    }

    [Fact]
    public void A_newer_load_supersedes_an_older_one_and_the_older_result_is_never_applied()
    {
        using var first = new TempFolder();
        using var older = new TempFolder();
        older.AddFile("older.txt");
        using var newer = new TempFolder();
        newer.AddFile("newer.txt");
        var olderGate = new ManualResetEventSlim(false);
        var newerGate = new ManualResetEventSlim(false);
        var queue = new UiQueue();

        // The gated reads ignore cancellation, so that a superseded read still completes and posts its result: the list must refuse it.
        FolderContents Read(string folder, CancellationToken cancellation)
        {
            if (folder == older.Root)
            {
                olderGate.Wait();
                return FolderListing.Read(folder);
            }

            if (folder == newer.Root)
            {
                newerGate.Wait();
                return FolderListing.Read(folder);
            }

            return FolderListing.Read(folder, cancellation);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, Read, post: queue.Post, grace: TimeSpan.Zero);
        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(first.Root),
            () => Settle.Loading(view, queue),
            () => view.Open(older.Root),
            () => view.Open(newer.Root),
            () => olderGate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(first.Root, view.Folder),
            () => Assert.True(view.IsLoading),
            () => newerGate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(newer.Root, view.Folder),
            () => Assert.False(view.IsLoading));
    }

    [Fact]
    public void Cancel_stops_a_load_and_its_result_is_never_applied()
    {
        using var first = new TempFolder();
        using var slow = new TempFolder();
        slow.AddFile("late.txt");
        var gate = new ManualResetEventSlim(false);
        var entered = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        FolderContents Read(string folder, CancellationToken cancellation)
        {
            if (folder == slow.Root)
            {
                // The read signals that it has started, so that the cancel is not asked before the load is running.
                entered.Set();
                gate.Wait();
                return FolderListing.Read(folder);
            }

            return FolderListing.Read(folder, cancellation);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, Read, post: queue.Post, grace: TimeSpan.Zero);
        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(first.Root),
            () => Settle.Loading(view, queue),
            () => view.Open(slow.Root),
            () => Assert.True(entered.Wait(TimeSpan.FromSeconds(10)), "The slow read never started."),
            () => Assert.True(view.Cancel()),
            () => Assert.False(view.IsLoading),
            () => Assert.False(view.Cancel()),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(first.Root, view.Folder),
            () => Assert.False(view.IsLoading));
    }

    [Fact]
    public void A_result_that_arrives_after_dispose_is_never_applied()
    {
        using var first = new TempFolder();
        using var slow = new TempFolder();
        var gate = new ManualResetEventSlim(false);
        var queue = new UiQueue();
        FolderContents Read(string folder, CancellationToken cancellation)
        {
            if (folder == slow.Root)
            {
                gate.Wait();
                return FolderListing.Read(folder);
            }

            return FolderListing.Read(folder, cancellation);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, Read, post: queue.Post, grace: TimeSpan.Zero);
        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(first.Root),
            () => Settle.Loading(view, queue),
            () => view.Open(slow.Root),
            () => view.Dispose(),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Assert.Equal(first.Root, view.Folder));
    }

    [Fact]
    public void A_missing_folder_shows_the_nearest_folder_that_can_be_read_and_says_so()
    {
        using var temp = new TempFolder();
        string missing = Path.Combine(temp.Root, "gone", "deeper");
        var notices = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.Notice += notices.Add;

        Host.Run(app, 80, 12, [view], () => view.Open(missing));

        Assert.Equal(temp.Root, view.Folder);
        Assert.Equal([$"{missing} is unavailable; showing {temp.Root}."], notices);
        Assert.Null(view.Error);
    }

    [Fact]
    public void An_existing_folder_that_cannot_be_read_is_shown_empty_with_its_error_as_the_message()
    {
        using var temp = new TempFolder();
        temp.AddFile("hidden.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, (folder, _) => new FolderContents(folder, [], "Access to the folder is denied."));

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.Equal("Access to the folder is denied.", view.Error);
        Assert.Empty(view.Entries);
        Assert.Contains("Access to the folder is denied.", screens[^1].Text(1));
        Assert.Equal(PickerColors.Missing, screens[^1].At("Access to the folder is denied.").Foreground);
    }

    [Fact]
    public void Back_and_forward_go_through_the_folders_shown()
    {
        using var temp = new TempFolder();
        string a = temp.AddFolder("a");
        string b = temp.AddFolder("b");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(a),
            () => view.Open(b),
            () => Assert.True(view.CanGoBack),
            () => view.Back(),
            () => Assert.Equal(a, view.Folder),
            () => Assert.True(view.CanGoForward),
            () => view.Forward(),
            () => Assert.Equal(b, view.Folder),
            () => Assert.False(view.CanGoForward));
    }

    [Fact]
    public void Back_after_Up_returns_to_the_child_the_view_came_up_from()
    {
        using var temp = new TempFolder();
        string parent = temp.AddFolder("parent");
        string child = Path.Combine(parent, "child");
        Directory.CreateDirectory(child);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(child),
            () => view.Up(),
            () => Assert.Equal(parent, view.Folder),
            () => view.Back(),
            () => Assert.Equal(child, view.Folder));
    }

    [Fact]
    public void Back_with_no_history_goes_up_and_that_is_recorded_so_Back_returns()
    {
        using var temp = new TempFolder();
        string child = temp.AddFolder("child");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(child),
            () => Assert.False(view.CanGoBack),
            () => view.Back(),
            () => Assert.Equal(temp.Root, view.Folder),
            () => Assert.True(view.CanGoBack),
            () => view.Back(),
            () => Assert.Equal(child, view.Folder));
    }

    [Fact]
    public void Up_at_a_root_does_nothing()
    {
        string root = Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!;
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, (folder, _) => new FolderContents(folder, [], null));

        Host.Run(app, 80, 12, [view], () => view.Open(root), () => view.Up());

        Assert.Equal(root, view.Folder);
        Assert.False(view.CanGoBack);
    }

    [Fact]
    public void Opening_the_folder_already_shown_is_not_recorded_in_the_history()
    {
        using var temp = new TempFolder();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root), () => view.Open(temp.Root));

        Assert.False(view.CanGoBack);
    }

    [Fact]
    public void Every_change_of_the_state_raises_Changed()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        int changes = 0;
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.Changed += () => changes++;

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.True(changes > 0);
    }

    [Fact]
    public void A_folder_opened_with_a_separator_at_its_end_is_shown_without_it_and_a_root_keeps_it()
    {
        using var temp = new TempFolder();
        string root = Path.GetPathRoot(temp.Root)!;
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root + Path.DirectorySeparatorChar),
            () => Assert.Equal(temp.Root, view.Folder),
            () => view.Open(root),
            () => Assert.Equal(root, view.Folder));
    }
}
