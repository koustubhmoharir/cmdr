using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>The cursor and the marks: the selection memory per folder, the cursor through a refresh, sort and filter, and the marks.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewSelectionTests
{
    [Fact]
    public void Opening_with_a_name_puts_the_cursor_on_that_entry()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root, "b.txt"));

        Assert.Equal("b.txt", view.Current!.Name);
    }

    [Fact]
    public void Coming_back_to_a_folder_puts_the_cursor_on_the_entry_it_was_left_on()
    {
        using var temp = new TempFolder();
        temp.AddFolder("sub");
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        string sub = Path.Combine(temp.Root, "sub");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal("b.txt", view.Current!.Name),
            () => view.Open(sub),
            () => view.Back(),
            () => Assert.Equal("b.txt", view.Current!.Name));
    }

    [Fact]
    public void When_the_remembered_entry_is_gone_its_row_index_is_used_clamped()
    {
        using var temp = new TempFolder();
        temp.AddFolder("child");
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        temp.AddFile("d.txt");
        string child = Path.Combine(temp.Root, "child");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.End),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => view.Open(child),
            () => File.Delete(Path.Combine(temp.Root, "d.txt")),
            () => view.Back(),
            () => Assert.Equal(4, view.Entries.Count),
            () => Assert.Equal("c.txt", view.Current!.Name));
    }

    [Fact]
    public void Arriving_from_a_child_with_no_memory_selects_that_child()
    {
        using var temp = new TempFolder();
        temp.AddFolder("alpha");
        temp.AddFolder("sub");
        string sub = Path.Combine(temp.Root, "sub");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(app, 80, 12, [view], () => view.Open(sub), () => view.Up());

        Assert.Equal(temp.Root, view.Folder);
        Assert.Equal("sub", view.Current!.Name);
    }

    [Fact]
    public void The_scroll_offset_is_restored_and_the_cursor_is_kept_on_the_screen()
    {
        using var temp = new TempFolder();
        for (int i = 0; i < 30; i++)
        {
            temp.AddFile($"f{i:00}.txt");
        }

        using var other = new TempFolder();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Repeat(view, Key.CursorDown, 25),
            () => view.Open(other.Root),
            () => view.Back(),
            () => Assert.Equal("f25.txt", view.Current!.Name));

        // The cursor's row is on the screen below the header.
        Assert.InRange(screens[^1].RowOf("f25.txt"), 1, 11);
    }

    [Fact]
    public void An_explicit_name_beats_the_remembered_entry()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        using var other = new TempFolder();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Repeat(view, Key.CursorDown, 2),
            () => view.Open(other.Root),
            () => view.Open(temp.Root, "a.txt"),
            () => Assert.Equal("a.txt", view.Current!.Name));
    }

    [Fact]
    public void A_refresh_keeps_the_cursor_on_its_entry_when_a_new_entry_sorts_before_it()
    {
        using var temp = new TempFolder();
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => temp.AddFile("a.txt"),
            () => view.Refresh(),
            () => Assert.Equal("c.txt", view.Current!.Name));
    }

    [Fact]
    public void A_refresh_after_the_cursor_entry_vanished_gives_the_same_row_index_clamped()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        temp.AddFile("d.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Repeat(view, Key.CursorDown, 2),
            () => File.Delete(Path.Combine(temp.Root, "c.txt")),
            () => view.Refresh(),
            () => Assert.Equal("d.txt", view.Current!.Name));
    }

    [Fact]
    public void A_sort_keeps_the_cursor_on_its_entry()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 5);
        temp.AddFile("b.txt", 1);
        temp.AddFile("c.txt", 3);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => view.Sort(FolderSortColumn.Size, ascending: true),
            () => Assert.Equal("b.txt", view.Current!.Name),
            () => Assert.Equal(["b.txt", "c.txt", "a.txt"], view.Entries.Select(e => e.Name)));
    }

    [Fact]
    public void A_filter_that_hides_the_cursor_entry_puts_the_cursor_on_the_first_row()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Repeat(view, Key.CursorDown, 2),
            () => view.Filter = entry => entry.Name != "c.txt",
            () => Assert.Equal("a.txt", view.Current!.Name));
    }

    [Fact]
    public void Marks_survive_a_sort_and_a_refresh()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.Space),
            () => view.Sort(FolderSortColumn.Name, ascending: false),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.Equal(["b.txt"], view.Selected.Select(e => e.Name)),
            () => view.Refresh(),
            () => Assert.Equal(["b.txt"], view.Selected.Select(e => e.Name)));
    }

    [Fact]
    public void Selected_is_the_marked_entries_and_leaves_out_the_cursor_when_something_is_marked()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        temp.AddFile("c.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Repeat(view, Key.CursorDown, 2),
            () => Assert.Equal(["a.txt"], view.Selected.Select(e => e.Name)),
            () => view.ClearMarks(),
            () => Assert.Equal(["c.txt"], view.Selected.Select(e => e.Name)));
    }

    [Fact]
    public void A_marked_entry_that_a_filter_hides_loses_its_mark()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => view.Filter = entry => entry.Name != "a.txt",
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void Changing_folder_clears_the_marks()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        using var other = new TempFolder();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => view.Open(other.Root),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void A_shift_run_grows_and_shrinks_replacing_its_own_marks_and_keeps_the_marks_it_started_with()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt", "e.txt" })
        {
            temp.AddFile(name);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Repeat(view, Key.CursorDown, 4),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorUp.WithShift),
            () => Assert.Equal(["d.txt", "e.txt"], view.Selected.Select(e => e.Name)),
            () => Host.Key(view, Key.CursorUp.WithShift),
            () => Assert.Equal(["c.txt", "d.txt", "e.txt"], view.Selected.Select(e => e.Name)),
            () => Host.Key(view, Key.CursorDown.WithShift),
            () => Assert.Equal(["d.txt", "e.txt"], view.Selected.Select(e => e.Name)),
            () => Host.Key(view, Key.CursorDown.WithShift),
            () => Assert.Equal(["e.txt"], view.Selected.Select(e => e.Name)),
            () => Host.Key(view, Key.CursorDown.WithShift),
            () => Assert.Equal(["e.txt"], view.Selected.Select(e => e.Name)));
    }

    [Fact]
    public void A_plain_move_keeps_the_marks()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal(1, view.MarkedCount));
    }

    /// <summary>Presses a key a number of times, in the step that calls it.</summary>
    internal static void Repeat(FileListView view, Key key, int times)
    {
        for (int i = 0; i < times; i++)
        {
            Host.Key(view, key);
        }
    }

    [Fact]
    public void Back_to_a_deleted_folder_is_tried_once_and_then_goes_further_back()
    {
        using var temp = new TempFolder();
        string first = temp.AddFolder("first");
        string gone = temp.AddFolder("gone");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var notices = new List<string>();
        view.Notice += notices.Add;

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(first),
            () => view.Open(gone),
            () => view.Open(temp.Root),
            () => Directory.Delete(gone),
            () => view.Back(),
            () => Assert.Equal(temp.Root, view.Folder),
            () => view.Back());

        Assert.Single(notices);
        Assert.Equal(first, view.Folder);
    }
}
