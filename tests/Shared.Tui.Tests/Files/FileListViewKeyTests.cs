using System.Drawing;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Files;

/// <summary>The keys of the list: the cursor, opening, history, marks, type-ahead and the context key, and that the keys it does not use are left alone.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewKeyTests
{
    [Fact]
    public void Movement_keys_move_the_cursor_and_are_handled_at_the_first_and_last_row()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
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
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.Equal("a.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.Equal("b.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.End)),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Home)),
            () => Assert.True(Host.Key(view, Key.PageDown)),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Home.WithCtrl)),
            () => Assert.Equal("a.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.End.WithCtrl)),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.PageUp)),
            () => Assert.Equal("a.txt", view.Current!.Name));
    }

    [Fact]
    public void Keys_the_list_does_not_use_are_not_handled()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.False(Host.Key(view, Key.Delete)),
            () => Assert.False(Host.Key(view, Key.R.WithCtrl)),
            () => Assert.False(Host.Key(view, Key.N.WithCtrl)),
            () => Assert.False(Host.Key(view, Key.Esc)),
            () => Assert.False(Host.Key(view, Key.F5)),
            () => Assert.False(Host.Key(view, Key.CursorLeft.WithCtrl)),
            () => Assert.False(Host.Key(view, Key.CursorDown.WithCtrl)),
            () => Assert.False(Host.Key(view, Key.Space.WithShift)));

        Assert.Equal(temp.Root, view.Folder);
    }

    [Fact]
    public void Enter_opens_a_folder_and_raises_FileActivated_for_a_file()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        temp.AddFile("notes.txt");
        var activated = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.FileActivated += entry => activated.Add(entry.Name);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.Enter)),
            () => Assert.Equal(sub, view.Folder),
            () => view.Up(),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, Key.Enter)));

        Assert.Equal(["notes.txt"], activated);
        Assert.Equal(temp.Root, view.Folder);
    }

    [Fact]
    public void Right_opens_a_folder_and_does_nothing_on_a_file()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        temp.AddFile("notes.txt");
        var activated = new List<string>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.FileActivated += entry => activated.Add(entry.Name);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(temp.Root, view.Folder),
            () => Assert.True(Host.Key(view, Key.CursorUp)),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(sub, view.Folder));

        Assert.Empty(activated);
    }

    [Fact]
    public void Left_and_Alt_Up_go_up()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(sub),
            () => Assert.True(Host.Key(view, Key.CursorLeft)),
            () => Assert.Equal(temp.Root, view.Folder),
            () => view.Open(sub),
            () => Assert.True(Host.Key(view, Key.CursorUp.WithAlt)),
            () => Assert.Equal(temp.Root, view.Folder));
    }

    [Fact]
    public void Backspace_and_Alt_Left_go_back_and_Shift_Backspace_and_Alt_Right_go_forward()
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
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal(a, view.Folder),
            () => Assert.True(Host.Key(view, Key.CursorRight.WithAlt)),
            () => Assert.Equal(b, view.Folder),
            () => Assert.True(Host.Key(view, Key.CursorLeft.WithAlt)),
            () => Assert.Equal(a, view.Folder),
            () => Assert.True(Host.Key(view, Key.Backspace.WithShift)),
            () => Assert.Equal(b, view.Folder));
    }

    [Fact]
    public void Space_toggles_the_mark_of_the_cursor_row_and_Insert_toggles_it_and_moves_down()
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
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(["a.txt"], view.Selected.Select(e => e.Name)),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(0, view.MarkedCount),
            () => Assert.True(Host.Key(view, Key.InsertChar)),
            () => Assert.Equal(["a.txt"], view.Selected.Select(e => e.Name)),
            () => Assert.Equal("b.txt", view.Current!.Name));
    }

    [Fact]
    public void Ctrl_A_marks_every_entry()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(app, 80, 12, [view], () => view.Open(temp.Root), () => Assert.True(Host.Key(view, Key.A.WithCtrl)));

        Assert.Equal(2, view.MarkedCount);
    }

    [Fact]
    public void Typing_jumps_to_a_name_and_Space_is_never_part_of_the_prefix()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "alpha.txt", "beta.txt", "bravo.txt" })
        {
            temp.AddFile(name);
        }

        var clock = new TestClock(new DateTime(2026, 12, 13, 9, 0, 0));
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, clock: clock);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.B)),
            () => Assert.Equal("beta.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.True(Host.Key(view, Key.R)),
            () => Assert.Equal("bravo.txt", view.Current!.Name));
    }

    [Fact]
    public void A_typed_character_after_the_window_starts_a_new_prefix()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "alpha.txt", "beta.txt", "bravo.txt" })
        {
            temp.AddFile(name);
        }

        var clock = new TestClock(new DateTime(2026, 12, 13, 9, 0, 0));
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, clock: clock);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.B),
            () => clock.Advance(TimeSpan.FromSeconds(2)),
            () => Host.Key(view, Key.A),
            () => Assert.Equal("alpha.txt", view.Current!.Name));
    }

    [Fact]
    public void The_context_key_raises_ContextRequested_at_the_cursor_row()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
        temp.AddFile("b.txt");
        var points = new List<Point>();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.ContextRequested += points.Add;

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.True(Host.Key(view, PopoverMenu.DefaultKey)),
            () => Assert.False(Host.Key(view, Key.F10.WithShift)));

        Assert.Equal(Key.F10, PopoverMenu.DefaultKey);
        // The rows start on the second screen row, and the cursor is on the second row: the screen row 2.
        Assert.Equal([new Point(2, 2)], points);
    }

    [Fact]
    public void While_a_folder_loads_the_cursor_moves_but_Enter_Right_and_marks_do_nothing()
    {
        using var first = new TempFolder();
        first.AddFolder("sub");
        first.AddFile("a.txt");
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
            () => Assert.True(Host.Key(view, Key.CursorDown)),
            () => Assert.Equal("a.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(0, view.MarkedCount),
            () => Assert.True(Host.Key(view, Key.CursorRight)),
            () => Assert.Equal(first.Root, view.Folder),
            () => gate.Set(),
            () => queue.WaitForPost(),
            () => queue.Drain());
    }

    [Fact]
    public void Two_lists_side_by_side_are_independent()
    {
        using var left = new TempFolder();
        left.AddFile("l1.txt");
        left.AddFile("l2.txt");
        using var right = new TempFolder();
        right.AddFile("r1.txt");
        right.AddFile("r2.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView leftView = Make.View(app);
        FileListView rightView = Make.View(app);
        leftView.X = 0;
        leftView.Width = 40;
        rightView.X = 40;
        rightView.Width = 40;

        Host.Run(
            app,
            80,
            12,
            [leftView, rightView],
            () => leftView.Open(left.Root),
            () => rightView.Open(right.Root),
            () => Assert.True(Host.Key(leftView, Key.CursorDown)),
            () => Assert.Equal("l2.txt", leftView.Current!.Name),
            () => Assert.Equal("r1.txt", rightView.Current!.Name),
            () => Assert.Equal(0, rightView.MarkedCount));
    }
}
