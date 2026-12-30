using System.Drawing;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>The mouse on the list: clicks on rows and the header, double clicks, marks with Ctrl and Shift, the context menu and the wheel.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewMouseTests
{
    // An x inside the Size column's header cell on the screen. The name's region is only as wide as its names need, so the column moves with them.
    private static int SizeHeaderX(FileListView view) => view.HeaderBounds(FileListColumnMenu.Size)!.Value.X + 1;

    [Fact]
    public void A_click_on_a_row_moves_the_cursor_to_that_row()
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
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 5, 3));

        Assert.Equal("c.txt", view.Current!.Name);
        Assert.Equal(0, view.MarkedCount);
    }

    [Fact]
    public void A_double_click_on_a_folder_opens_it()
    {
        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        temp.AddFile("a.txt");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.LeftButtonDoubleClicked, 5, 1));

        Assert.Equal(sub, view.Folder);
    }

    [Fact]
    public void A_double_click_on_a_file_raises_FileActivated()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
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
            () => Host.Mouse(app, MouseFlags.LeftButtonDoubleClicked, 5, 1));

        Assert.Equal(["a.txt"], activated);
    }

    [Fact]
    public void A_double_click_on_blank_space_below_the_rows_does_nothing()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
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
            () => Host.Mouse(app, MouseFlags.LeftButtonDoubleClicked, 5, 8));

        Assert.Empty(activated);
        Assert.Equal(temp.Root, view.Folder);
        Assert.Equal("a.txt", view.Current!.Name);
    }

    [Fact]
    public void Ctrl_click_toggles_the_mark_of_the_row_and_moves_the_cursor()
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
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 2),
            () => Assert.Equal(["b.txt"], view.Selected.Select(e => e.Name)),
            () => Assert.Equal("b.txt", view.Current!.Name),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 2),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void Shift_click_marks_the_rows_from_the_cursor_to_the_clicked_row()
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
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 3),
            () => Assert.Equal(["a.txt", "b.txt", "c.txt"], view.Selected.Select(e => e.Name)));
    }

    [Fact]
    public void A_list_that_cannot_mark_moves_the_cursor_and_marks_nothing_by_click_or_key()
    {
        using var temp = new TempFolder();
        foreach (string name in new[] { "a.txt", "b.txt", "c.txt", "d.txt" })
        {
            temp.AddFile(name);
        }

        using IApplication app = Host.Start(80, 12);
        var view = new FileListView(app) { CanMark = false };

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 2),
            () => Assert.Equal("b.txt", view.Current!.Name),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Shift, 5, 4),
            () => Assert.Equal("d.txt", view.Current!.Name),
            () => Assert.False(Host.Key(view, Key.Space)),
            () => Assert.False(Host.Key(view, Key.InsertChar)),
            () => Assert.False(Host.Key(view, Key.A.WithCtrl)),
            () => Host.Key(view, Key.Home.WithShift),
            () => Assert.Equal("a.txt", view.Current!.Name),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void Right_click_on_a_row_moves_the_cursor_and_raises_ContextRequested_at_that_row()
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
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 5, 2));

        Assert.Equal("b.txt", view.Current!.Name);
        Assert.Equal([new Point(2, 2)], points);
    }

    [Fact]
    public void Right_click_on_an_unmarked_row_clears_the_marks_but_on_a_marked_row_keeps_them()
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
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked | MouseFlags.Ctrl, 5, 1),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 5, 1),
            () => Assert.Equal(1, view.MarkedCount),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 5, 3),
            () => Assert.Equal(0, view.MarkedCount));
    }

    [Fact]
    public void Right_click_on_blank_space_raises_ContextRequested_at_the_mouse_position()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt");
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
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 30, 9));

        Assert.Equal([new Point(30, 9)], points);
    }

    [Fact]
    public void The_wheel_scrolls_by_three_rows_and_does_not_move_the_cursor()
    {
        using var temp = new TempFolder();
        for (int i = 0; i < 30; i++)
        {
            temp.AddFile($"f{i:00}.txt");
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.WheeledDown, 5, 5),
            () => Assert.Equal("f00.txt", view.Current!.Name));

        Assert.Contains("f03.txt", screens[^1].Text(1));
        Assert.DoesNotContain("f00.txt", screens[^1].Text(1));
    }

    [Fact]
    public void A_click_on_the_name_header_sorts_by_name_and_a_second_click_reverses_it()
    {
        using var temp = new TempFolder();
        temp.AddFile("b.txt", 1);
        temp.AddFile("a.txt", 2);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Sort(FolderSortColumn.Size, ascending: true),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 3, 0),
            () => Assert.Equal(FolderSortColumn.Name, view.SortColumn),
            () => Assert.True(view.SortAscending),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 3, 0),
            () => Assert.False(view.SortAscending));
    }

    [Fact]
    public void A_click_on_a_column_header_sorts_by_that_column()
    {
        using var temp = new TempFolder();
        temp.AddFile("b.txt", 1);
        temp.AddFile("a.txt", 2);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, SizeHeaderX(view), 0),
            () => Assert.Equal(FolderSortColumn.Size, view.SortColumn),
            () => Assert.Equal(["b.txt", "a.txt"], view.Entries.Select(e => e.Name)),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, SizeHeaderX(view), 0),
            () => Assert.Equal(["a.txt", "b.txt"], view.Entries.Select(e => e.Name)));
    }

    [Fact]
    public void A_click_on_a_column_without_a_sort_does_nothing()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2);
        temp.AddFile("b.txt", 1);
        var columns = new[]
        {
            new FileListColumn("Name", FolderSortColumn.Name, e => e.Name, false, 6, 10, null),
            new FileListColumn("Info", null, _ => "x", false, 6, 6, null),
        };
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app, columns: columns);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Sort(FolderSortColumn.Size, ascending: true),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 75, 0),
            () => Assert.Equal(FolderSortColumn.Size, view.SortColumn));
    }
}
