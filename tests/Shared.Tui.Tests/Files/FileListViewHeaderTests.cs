using System.Drawing;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Shared.Tui.Tests.Files;

/// <summary>The header of the list: the menus of its columns on a right click, the clicks on its blank area, and changing the columns.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewHeaderTests
{
    private static readonly DateTime Modified = new(2026, 12, 12, 10, 30, 0);

    [Fact]
    public void A_right_click_on_the_size_header_raises_the_size_menu_with_the_cell_on_the_screen()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var raised = new List<(FileListColumnMenu Menu, Rectangle Bounds)>();
        view.HeaderContextRequested += (menu, bounds) => raised.Add((menu, bounds));
        Rectangle? cell = null;

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () =>
            {
                cell = view.HeaderBounds(FileListColumnMenu.Size);
                Host.Mouse(app, MouseFlags.RightButtonClicked, cell!.Value.X + 1, 0);
            });

        Assert.Single(raised);
        Assert.Equal((FileListColumnMenu.Size, cell!.Value), raised[0]);
        Assert.Equal(1, cell.Value.Height);
        Assert.Equal(0, cell.Value.Y);
    }

    [Fact]
    public void A_right_click_on_the_modified_header_raises_the_modified_menu()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var menus = new List<FileListColumnMenu>();
        view.HeaderContextRequested += (menu, _) => menus.Add(menu);

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, view.HeaderBounds(FileListColumnMenu.Modified)!.Value.X + 1, 0));

        Assert.Equal([FileListColumnMenu.Modified], menus);
    }

    [Fact]
    public void A_right_click_on_the_blank_right_of_the_columns_raises_nothing()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(120, 12);
        FileListView view = Make.View(app);
        var raised = new List<FileListColumnMenu>();
        view.HeaderContextRequested += (menu, _) => raised.Add(menu);
        int afterX = 0;

        Host.Run(
            app,
            120,
            12,
            [view],
            () => view.Open(temp.Root),
            () =>
            {
                // The blank right of the Modified column, which is 16 wide, is past its cell, and the far right is past every column.
                afterX = view.HeaderBounds(FileListColumnMenu.Modified)!.Value.X + 16 + 1;
                Host.Mouse(app, MouseFlags.RightButtonClicked, afterX, 0);
                Host.Mouse(app, MouseFlags.RightButtonClicked, 119, 0);
            });

        Assert.Empty(raised);
    }

    [Fact]
    public void A_right_click_on_the_name_header_raises_the_sort_menu_with_the_name_cell_on_the_screen()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var raised = new List<(FileListColumnMenu Menu, Rectangle Bounds)>();
        view.HeaderContextRequested += (menu, bounds) => raised.Add((menu, bounds));
        Rectangle? cell = null;

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () =>
            {
                cell = view.HeaderBounds(FileListColumnMenu.Sort);
                Host.Mouse(app, MouseFlags.RightButtonClicked, cell!.Value.X + 1, 0);
            });

        Assert.Single(raised);
        Assert.Equal((FileListColumnMenu.Sort, cell!.Value), raised[0]);
        Assert.Equal(new Rectangle(0, 0, cell.Value.Width, 1), cell.Value);
    }

    [Fact]
    public void A_right_click_on_the_name_header_raises_nothing_in_a_name_find_whose_rows_are_not_sorted()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 12);
        var queue = new UiQueue();
        FileListView view = Make.View(
            app,
            search: Search.Over(new FolderTreeSource(Entries.File(temp.Root, "a.txt"))),
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1));
        var raised = new List<FileListColumnMenu>();
        view.HeaderContextRequested += (menu, _) => raised.Add(menu);

        TerminalScreen screen = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Sort(FolderSortColumn.Type, ascending: true),
            () => view.Search("a"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => Host.Mouse(app, MouseFlags.RightButtonClicked, 1, 0))[^1];

        Assert.Empty(raised);
        Assert.True(view.IsSearching);
        Assert.StartsWith("  Name ", screen.Text(0));
        Assert.DoesNotContain("(Type)", screen.Text(0));
    }

    [Fact]
    public void SortBy_sorts_ascending_by_another_column_and_reverses_the_one_the_list_is_sorted_by()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        var states = new List<(FolderSortColumn Column, bool Ascending)>();

        Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => { view.SortBy(FolderSortColumn.Size); states.Add((view.SortColumn, view.SortAscending)); },
            () => { view.SortBy(FolderSortColumn.Size); states.Add((view.SortColumn, view.SortAscending)); },
            () => { view.SortBy(FolderSortColumn.Name); states.Add((view.SortColumn, view.SortAscending)); });

        Assert.Equal([(FolderSortColumn.Size, true), (FolderSortColumn.Size, false), (FolderSortColumn.Name, true)], states);
    }

    [Fact]
    public void A_left_click_on_the_blank_right_of_the_columns_does_not_sort()
    {
        using var temp = new TempFolder();
        temp.AddFile("b.txt", 1, Modified);
        temp.AddFile("a.txt", 2, Modified);
        using IApplication app = Host.Start(120, 12);
        FileListView view = Make.View(app);

        Host.Run(
            app,
            120,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Mouse(app, MouseFlags.LeftButtonClicked, 119, 0),

            // A click on the name's header would turn the ascending name sort around; the blank area leaves it as it is.
            () => Assert.True(view.SortAscending),
            () => Assert.Equal(FolderSortColumn.Name, view.SortColumn));
    }

    [Fact]
    public void A_column_that_is_not_shown_has_no_header_bounds()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 2048, Modified);
        using IApplication app = Host.Start(20, 12);
        FileListView view = Make.View(app);
        bool? hidden = null;

        Host.Run(app, 20, 12, [view], () => view.Open(temp.Root), () => hidden = view.HeaderBounds(FileListColumnMenu.Modified) is null);

        Assert.True(hidden);
    }

    [Fact]
    public void Changing_the_columns_keeps_the_cursor_and_the_marks()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        temp.AddFile("c.txt", 1, Modified);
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
            () => view.SetColumns([FileListColumns.Size()]),
            () =>
            {
                Assert.Equal("b.txt", view.Current!.Name);
                Assert.Equal(1, view.MarkedCount);
                Assert.Null(view.HeaderBounds(FileListColumnMenu.Modified));
            });
    }
}
