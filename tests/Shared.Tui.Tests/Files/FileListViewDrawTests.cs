using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests.Files;

/// <summary>What the list draws: the header, the gutter markers, the stripes, the name colours, the messages, and cutting of long names.</summary>
[Collection("Terminal GUI")]
public sealed class FileListViewDrawTests
{
    private static readonly DateTime Modified = new(2026, 12, 12, 10, 30, 0);

    [Fact]
    public void At_80_columns_the_header_and_the_rows_have_the_name_size_modified_and_type_columns()
    {
        using var temp = new TempFolder();
        temp.AddFolder("docs");
        temp.AddFile("notes.txt", 2048, Modified);
        temp.AddFile("tiny.bin", 12, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  Name ▲", screen.Text(0));
        // The size column is as wide as its widest text, here "2.0 KB", so it is 6 columns.
        Assert.True(screen.Text(0).Contains("│  Size│Modified        │Type"), screen.Text(0));
        Assert.True(screen.Text(1).Contains("/docs"), screen.Text(1));
        Assert.True(screen.Text(2).Contains("   notes.txt"), screen.Text(2));
        Assert.True(screen.Text(2).Contains("│2.0 KB│12/12/2026 10:30│.txt"), screen.Text(2));
        Assert.True(screen.Text(3).Contains("│  12 B│12/12/2026 10:30│.bin"), screen.Text(3));
    }

    [Fact]
    public void The_cursor_row_has_the_greater_than_mark_and_a_marked_row_has_the_star_and_both_can_be_on_one_row()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorDown));

        TerminalScreen screen = screens[^1];
        Assert.StartsWith("  Name", screen.Text(0));
        Assert.True(screen.Text(1).Contains("* a.txt"), screen.Text(1));
        Assert.StartsWith(">  b.txt", screen.Text(2));
    }

    [Fact]
    public void A_focused_cursor_name_is_a_block_of_the_repository_colour_and_an_unfocused_one_is_plain()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.SetFocus(),
            () => Host.Key(view, Key.CursorDown));

        Assert.Equal(SelectionColors.OnOwnColor(PickerColors.Repo, TextStyle.Bold, dimmed: false), screens[^1].At("b.txt"));
    }

    [Fact]
    public void An_unfocused_cursor_name_is_the_plain_repository_colour_not_a_block()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        FileListView other = Make.View(app);
        view.X = 0;
        view.Width = 40;
        other.X = 40;
        other.Width = 40;

        // The second list takes the focus, so the first list's cursor row is drawn without it.
        var screens = Host.Run(
            app,
            80,
            12,
            [view, other],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => other.SetFocus());

        Terminal.Gui.Drawing.Attribute name = screens[^1].At("b.txt");
        Assert.Equal(PickerColors.Repo, name.Foreground);
        Assert.NotEqual(SelectionColors.OnOwnColor(PickerColors.Repo, TextStyle.Bold, dimmed: false), name);
    }

    [Fact]
    public void A_marked_name_is_a_dimmed_block_and_an_unmarked_name_on_a_plain_row_is_the_repository_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        temp.AddFile("c.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorDown));

        Assert.Equal(SelectionColors.OnOwnColor(PickerColors.Repo, TextStyle.Bold, dimmed: true), screens[^1].At("a.txt"));
        Assert.Equal(PickerColors.Repo, screens[^1].At("c.txt").Foreground);
    }

    [Fact]
    public void Odd_rows_are_striped_and_the_cursor_row_keeps_the_background_of_its_row()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        temp.AddFile("c.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Color stripe = RowStripe.For(screen.Normal, app.Driver!.DefaultAttribute);
        Assert.Equal(screen.Normal.Background, screen.Cells[1][30].Attribute.Background);
        Assert.Equal(stripe, screen.Cells[2][30].Attribute.Background);
        Assert.Equal(screen.Normal.Background, screen.Cells[3][30].Attribute.Background);
        Assert.NotEqual(stripe, screen.Normal.Background);
    }

    [Fact]
    public void The_rows_reach_the_bottom_and_the_cursor_stays_in_view_when_the_height_changes()
    {
        using var temp = new TempFolder();
        for (int i = 10; i < 40; i++)
        {
            temp.AddFile($"f{i}.txt", 1, Modified);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root, "f30.txt"),
            () => Host.Key(view, Key.Home),
            () => Host.Key(view, Key.End),
            () => view.Height = 5);

        Assert.Contains("f30.txt", screens[1].Text(screens[1].RowOf("f30.txt")));
        Assert.Contains("f20.txt", screens[2].Text(11));
        Assert.Contains("f39.txt", screens[3].Text(11));
        Assert.Contains("f39.txt", screens[4].Text(4));
    }

    [Fact]
    public void A_folder_opened_before_the_first_layout_shows_the_selected_entry()
    {
        using var temp = new TempFolder();
        for (int i = 10; i < 40; i++)
        {
            temp.AddFile($"f{i}.txt", 1, Modified);
        }

        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.Open(temp.Root, "f38.txt");

        TerminalScreen screen = Host.Run(app, 80, 12, [view])[0];

        // The list is full: the last entry is on the last row.
        Assert.StartsWith(">  f38.txt", screen.Text(10));
        Assert.Contains("f39.txt", screen.Text(11));
    }

    [Fact]
    public void Control_characters_in_a_name_are_drawn_as_their_control_pictures()
    {
        using var temp = new TempFolder();
        temp.AddFile("a\u0001b.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.Contains("a␁b.txt", screens[^1].Text(1));
    }

    [Fact]
    public void A_long_name_is_cut_with_an_ellipsis_and_the_columns_stay_in_place()
    {
        using var temp = new TempFolder();
        temp.AddFile("a-very-long-file-name-that-keeps-going-and-going-and-going.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        string row = screens[^1].Text(1);
        Assert.True(row.Contains("a-very-long-file-name-that-keeps-going-and-go…│2.0 KB│12/12/2026 10:30│.txt"), row);
    }

    [Fact]
    public void A_wide_glyph_at_the_cut_is_not_split_and_the_row_stays_in_its_columns()
    {
        using var temp = new TempFolder();
        temp.AddFile("漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字.txt", 2048, Modified);
        using IApplication app = Host.Start(40, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 40, 12, [view], () => view.Open(temp.Root));

        string row = screens[^1].Text(1);
        Assert.True(row.EndsWith("│2.0 KB"), row);
        Assert.True(row.Contains("… │2.0 KB"), row);
    }

    [Fact]
    public void An_empty_folder_says_so_on_the_first_row_under_the_header()
    {
        using var temp = new TempFolder();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.Equal("This folder is empty.", screens[^1].Text(1).Trim());
    }

    [Fact]
    public void A_filter_that_hides_everything_says_no_matches()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Filter = _ => false);

        Assert.Equal("No matches.", screens[^1].Text(1).Trim());
    }

    [Fact]
    public void The_header_arrow_shows_the_sort_direction_on_the_sorted_column()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => view.Sort(FolderSortColumn.Size, ascending: false));

        Assert.Contains("Size ▼", screens[^1].Text(0));
        Assert.DoesNotContain("Name ▲", screens[^1].Text(0));
    }

    [Fact]
    public void The_header_is_drawn_in_the_header_colours()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root));

        Assert.Equal(AppLook.HeaderBackground, screens[^1].Cells[0][79].Attribute.Background);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(20)]
    [InlineData(8)]
    public void Narrow_widths_keep_the_name_and_drop_the_columns_that_do_not_fit(int width)
    {
        using var temp = new TempFolder();
        temp.AddFile("notes.txt", 2048, Modified);
        using IApplication app = Host.Start(width, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, width, 12, [view], () => view.Open(temp.Root));

        Assert.StartsWith("  Name", screens[^1].Text(0));
        Assert.True(screens[^1].Text(1).Contains("note"), screens[^1].Text(1));
    }

    [Fact]
    public void A_list_one_row_high_draws_only_the_header_and_does_not_fail()
    {
        using var temp = new TempFolder();
        temp.AddFile("notes.txt", 2048, Modified);
        using IApplication app = Host.Start(80, 1);
        FileListView view = Make.View(app);

        var screens = Host.Run(app, 80, 1, [view], () => view.Open(temp.Root));

        Assert.StartsWith("  Name", screens[^1].Text(0));
    }
}
