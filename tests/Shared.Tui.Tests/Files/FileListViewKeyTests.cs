using System.Drawing;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Color = Terminal.Gui.Drawing.Color;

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
    public void Alt_Left_goes_back_and_Alt_Right_goes_forward_and_Backspace_and_Shift_Backspace_do_not()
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
            () => Assert.Equal(b, view.Folder),
            () => Assert.True(Host.Key(view, Key.CursorLeft.WithAlt)),
            () => Assert.Equal(a, view.Folder),
            () => Assert.False(Host.Key(view, Key.Backspace.WithShift)),
            () => Assert.Equal(a, view.Folder),
            () => Assert.True(Host.Key(view, Key.CursorRight.WithAlt)),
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

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Assert.True(Host.Key(view, Key.B)),
            () => Assert.Equal("beta.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Space)),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => Assert.True(Host.Key(view, Key.B)),
            () => Assert.True(Host.Key(view, Key.R)),
            () => Assert.Equal("bravo.txt", view.Current!.Name),
            () => Assert.Equal("br", view.TypedPrefix));
    }

    [Fact]
    public void Characters_extend_the_prefix_however_slowly_they_come_and_one_that_fits_no_name_is_ignored()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "apple.txt", "apricot.txt", "banana.txt" })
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
            () => Assert.True(Host.Key(view, Key.A)),
            () => clock.Advance(TimeSpan.FromHours(1)),
            () => Assert.True(Host.Key(view, Key.P)),
            () => Assert.True(Host.Key(view, Key.A)),
            () => Assert.Equal("ap", view.TypedPrefix),
            () => Assert.Equal("apple.txt", view.Current!.Name),
            () => clock.Advance(TimeSpan.FromHours(1)),
            () => Assert.True(Host.Key(view, Key.R)),
            () => Assert.Equal("apricot.txt", view.Current!.Name));
    }

    [Fact]
    public void Backspace_goes_to_the_first_match_of_the_shorter_prefix_from_the_anchor()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "ant.txt", "bar.txt", "baz.txt", "bed.txt" })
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
            () => Host.Key(view, Key.End),
            () => Host.Key(view, Key.B),
            () => Host.Key(view, Key.A),
            () => Assert.Equal("bar.txt", view.Current!.Name),

            // The anchor is where the prefix began.
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal("bed.txt", view.Current!.Name),

            // A move inside the matches puts it there.
            () => Host.Key(view, Key.A),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal("baz.txt", view.Current!.Name),
            () => Host.Key(view, Key.R),
            () => Assert.Equal("bar.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal("baz.txt", view.Current!.Name),

            // Removing the last character ends the prefix and leaves the cursor.
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => Assert.Equal("baz.txt", view.Current!.Name));
    }

    [Fact]
    public void Backspace_without_a_prefix_does_nothing()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        File.WriteAllText(Path.Combine(sub, "a.txt"), "a");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Open(sub),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal(sub, view.Folder),
            () => Assert.Equal("a.txt", view.Current!.Name));
    }

    [Fact]
    public void A_dot_finds_dotfiles_and_their_dot_is_not_skipped()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { ".gitignore", "alpha.txt", "go.mod" })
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
            () => Host.Key(view, Key.G),
            () => Assert.Equal("go.mod", view.Current!.Name),
            () => Assert.True(view.Cancel()),
            () => Host.Key(view, new Key('.')),
            () => Assert.Equal(".gitignore", view.Current!.Name));
    }

    [Fact]
    public void Ctrl_Down_and_Ctrl_Up_go_between_the_matches_and_wrap_round_and_are_left_alone_without_a_prefix()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "apple.txt", "banana.txt", "apricot.txt" })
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
            () => Assert.False(Host.Key(view, Key.CursorDown.WithCtrl)),
            () => Assert.False(Host.Key(view, Key.CursorUp.WithCtrl)),
            () => Host.Key(view, Key.A),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithCtrl)),
            () => Assert.Equal("apricot.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithCtrl)),
            () => Assert.Equal("apple.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorUp.WithCtrl)),
            () => Assert.Equal("apricot.txt", view.Current!.Name),
            () => Assert.Equal("a", view.TypedPrefix));
    }

    [Fact]
    public void A_cursor_move_inside_the_matches_keeps_the_prefix_and_one_out_of_them_ends_it()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "apple.txt", "apricot.txt", "banana.txt" })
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
            () => Host.Key(view, Key.A),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal("a", view.TypedPrefix),
            () => Host.Key(view, Key.CursorDown),
            () => Assert.Equal(string.Empty, view.TypedPrefix));
    }

    [Fact]
    public void Marking_in_any_way_ends_the_prefix()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "apple.txt", "apricot.txt", "avocado.txt" })
        {
            temp.AddFile(name);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var steps = new List<Action> { () => view.Open(temp.Root) };
        foreach (Action mark in new Action[]
        {
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.InsertChar),
            () => Host.Key(view, Key.A.WithCtrl),
            () => Host.Key(view, Key.CursorDown.WithShift),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 2),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 2),
        })
        {
            steps.Add(() => Host.Key(view, Key.Home));
            steps.Add(() => Host.Key(view, Key.A));
            steps.Add(() => Assert.Equal("a", view.TypedPrefix));
            steps.Add(mark);
            steps.Add(() => Assert.Equal(string.Empty, view.TypedPrefix));
        }

        Host.Run(app, 80, 12, [view], [.. steps]);
    }

    [Fact]
    public void Cancel_ends_the_prefix_first_and_leaves_the_marks()
    {
        using var temp = new TempFolder();
        temp.AddFile("apple.txt");
        temp.AddFile("banana.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.B),
            () => Assert.True(view.Cancel()),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => Assert.Equal(1, view.MarkedCount),
            () => Assert.False(view.Cancel()));
    }

    [Fact]
    public void Opening_a_folder_losing_the_focus_and_previewing_end_the_prefix_and_a_refresh_or_a_sort_keeps_it()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        temp.AddFile("salt.txt");
        temp.AddFile("apple.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        FileListView other = Make.View(app);
        view.Width = 40;
        other.X = 40;
        other.Width = 40;

        Host.Run(
            app,
            80,
            12,
            [view, other],
            () => view.Open(temp.Root),
            () => view.SetFocus(),
            () => Host.Key(view, Key.S),
            () => view.Refresh(),
            () => Assert.Equal("s", view.TypedPrefix),
            () => view.Sort(FolderSortColumn.Name, ascending: false),
            () => Assert.Equal("s", view.TypedPrefix),
            () => other.SetFocus(),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => view.SetFocus(),
            () => view.Sort(FolderSortColumn.Name, ascending: true),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.S),
            () => Assert.Equal("sub", view.Current!.Name),
            () => Host.Key(view, Key.Enter),
            () => Assert.Equal(sub, view.Folder),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => view.Open(temp.Root, "salt.txt"),
            () => Host.Key(view, Key.S),
            () => view.Open(sub),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => view.Open(temp.Root, "salt.txt"),
            () => Host.Key(view, Key.S),
            () => Assert.Equal("s", view.TypedPrefix),
            () => Host.Key(view, Key.CursorRight),
            () => Assert.Equal(string.Empty, view.TypedPrefix));
    }

    [Fact]
    public void The_typed_characters_are_highlighted_in_every_matching_name_until_the_prefix_ends()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "My Documents.txt", "my_data.txt", "my-desk.txt", "other.txt" })
        {
            temp.AddFile(name);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        List<TerminalScreen> screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.M),
            () => Host.Key(view, Key.Y),
            () => Host.Key(view, new Key('_')),
            () => Host.Key(view, Key.D),
            () => view.Cancel());

        TerminalScreen typed = screens[5];
        Color match = PickerColors.Match(typed.Normal.Background, app.Driver!.DefaultAttribute);
        foreach (string name in new[] { "My Documents", "my_data" })
        {
            Assert.All(Enumerable.Range(0, 4), at => Assert.Equal(match, Cell(typed, name, at).Foreground));
            Assert.All(Enumerable.Range(0, 4), at => Assert.Equal(TextStyle.Bold, Cell(typed, name, at).Style & TextStyle.Bold));
            Assert.NotEqual(match, Cell(typed, name, 4).Foreground);
        }

        Assert.NotEqual(match, Cell(typed, "my-desk", 0).Foreground);
        Assert.NotEqual(match, Cell(typed, "other", 0).Foreground);
        Assert.NotEqual(match, Cell(screens[6], "my_data", 0).Foreground);
    }

    [Fact]
    public void In_a_content_find_the_prefix_matches_file_and_folder_rows_and_highlights_the_last_part_of_their_names()
    {
        using var temp = new TempFolder();
        string nested = Path.Combine(temp.Root, "src", "Termex");
        Directory.CreateDirectory(nested);
        foreach (string name in new[] { "a1.txt", "a2.txt", "a3.txt" })
        {
            File.WriteAllText(Path.Combine(nested, name), "find me\n");
        }

        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 20);
        FileListView view = Make.View(app, post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        var query = new ContentQuery(new SearchQuery("find", CaseSensitive: false, WholeWord: false, Regex: false));

        List<TerminalScreen> screens = Host.Run(
            app,
            80,
            20,
            [view],
            () => view.Open(temp.Root),
            () => view.SearchContent(query),
            () => queue.DrainUntil(() => !view.IsSearchRunning),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.T),
            () => Assert.Equal(nested, view.Current!.FullPath),
            () => Assert.True(view.Cancel()),
            () => Host.Key(view, Key.A),
            () => Assert.Equal("a1.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.CursorDown.WithCtrl)),
            () => Assert.Equal("a2.txt", view.Current!.Name),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal(string.Empty, view.TypedPrefix),
            () => Assert.True(Host.Key(view, Key.Backspace)),
            () => Assert.Equal("a2.txt", view.Current!.Name),
            () => Assert.False(Host.Key(view, Key.Backspace.WithShift)));

        TerminalScreen folder = screens[5];
        Color match = PickerColors.Match(folder.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(match, Cell(folder, "src/Termex", 4).Foreground);
        Assert.NotEqual(match, Cell(folder, "src/Termex", 0).Foreground);

        TerminalScreen files = screens[8];
        Assert.All(new[] { "a1.txt", "a2.txt", "a3.txt" }, name => Assert.Equal(match, Cell(files, name, 0).Foreground));
        Assert.NotEqual(match, Cell(files, "a1.txt", 1).Foreground);
        Assert.True(view.IsSearching);
    }

    // The attribute of the cell some characters after the start of a text on the screen.
    private static Terminal.Gui.Drawing.Attribute Cell(TerminalScreen screen, string text, int at)
    {
        int row = screen.RowOf(text);
        return screen.Cells[row][screen.Text(row).IndexOf(text, StringComparison.Ordinal) + at].Attribute;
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
