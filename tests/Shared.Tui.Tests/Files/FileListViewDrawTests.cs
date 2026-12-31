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

    // The colour of a name on the screen's normal background, as the list draws it.
    private static Color NameColour(IApplication app, TerminalScreen screen) =>
        PickerColors.Name(screen.Normal.Background, app.Driver!.DefaultAttribute);

    [Fact]
    public void At_80_columns_the_header_and_the_rows_have_the_name_size_and_modified_columns()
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
        // The size column is as wide as its widest text, here "2.0 KB", so it is 6 columns. There is no type column after the modified one.
        Assert.True(screen.Text(0).Contains("│  Size│Modified"), screen.Text(0));
        Assert.DoesNotContain("Type", screen.Text(0));
        Assert.True(screen.Text(1).StartsWith("► docs "), screen.Text(1));
        Assert.True(screen.Text(2).StartsWith("  notes.txt "), screen.Text(2));
        Assert.True(screen.Text(2).Contains("│2.0 KB│2026-12-12 10:30"), screen.Text(2));
        // "12 B" is followed by a blank, so its digits end in the column of the "2.0 KB" digits.
        Assert.True(screen.Text(3).Contains("│ 12 B │2026-12-12 10:30"), screen.Text(3));
    }

    [Fact]
    public void The_cursor_row_has_the_arrow_and_a_marked_row_has_the_star_and_both_can_be_on_one_row()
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
        Assert.True(screen.Text(1).StartsWith(" *a.txt "), screen.Text(1));
        Assert.StartsWith("► b.txt", screen.Text(2));
    }

    [Fact]
    public void The_cursor_name_is_bold_in_its_colour_on_the_band_and_the_arrow_is_solid_only_with_the_focus()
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
            () => Host.Key(view, Key.CursorDown),
            () => view.CanFocus = false);

        Color band = ListRowStyle.CursorBand(screens[^1].Normal, app.Driver!.DefaultAttribute);
        foreach ((TerminalScreen screen, string arrow) in new[] { (screens[^2], "►"), (screens[^1], ">") })
        {
            Assert.Equal(new Terminal.Gui.Drawing.Attribute(NameColour(app, screen), band, TextStyle.Bold), screen.At("b.txt"));
            Assert.StartsWith(arrow + " b.txt", screen.Text(2));
            Assert.Equal(ListRowStyle.Arrow(band), screen.Cells[2][0].Attribute);
        }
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
        Assert.Equal(NameColour(app, screens[^1]), name.Foreground);
        Assert.NotEqual(SelectionColors.OnOwnColor(NameColour(app, screens[^1]), TextStyle.Bold, dimmed: false), name);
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

        Assert.Equal(SelectionColors.OnOwnColor(NameColour(app, screens[^1]), TextStyle.Bold, dimmed: true), screens[^1].At("a.txt"));
        Assert.Equal(NameColour(app, screens[^1]), screens[^1].At("c.txt").Foreground);
    }

    // The colour of an extension of a category on the screen's normal background, as the list draws it.
    private static Color CategoryColour(IApplication app, TerminalScreen screen, FileCategory category) =>
        FileCategoryColors.Of(category, screen.Normal.Background, app.Driver!.DefaultAttribute)!.Value;

    // Opens the folder in the list, with the focus on the other list beside it, so that the list's cursor row is drawn as an unfocused one: a plain
    // name, not a block (see ListRowStyle.Name). Returns the screen.
    private static TerminalScreen Unfocused(IApplication app, FileListView view, FileListView other, string folder)
    {
        view.X = 0;
        view.Width = 40;
        other.X = 40;
        other.Width = 40;
        return Host.Run(app, 80, 12, [view, other], () => view.Open(folder), () => other.SetFocus())[^1];
    }

    [Fact]
    public void A_file_extension_is_in_its_category_colour_and_the_stem_is_in_the_name_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("aaa.txt", 1, Modified);
        temp.AddFile("zebra.cs", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Assert.Equal(CategoryColour(app, screen, FileCategory.Code), screen.At(".cs").Foreground);
        Assert.Equal(NameColour(app, screen), screen.At("zebra").Foreground);
    }

    [Fact]
    public void An_extension_no_category_lists_and_a_dotfile_are_all_in_the_name_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("aaa.qqq", 1, Modified);
        temp.AddFile("zebra.qqq", 1, Modified);
        temp.AddFile(".gitignore", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        FileListView other = Make.View(app);

        // The focus goes to the other list, so the cursor's row of this one is not a block.
        TerminalScreen screen = Unfocused(app, view, other, temp.Root);

        Assert.Equal(NameColour(app, screen), screen.At(".qqq").Foreground);
        Assert.Equal(NameColour(app, screen), screen.At("zebra").Foreground);
        Assert.Equal(NameColour(app, screen), screen.At(".gitignore").Foreground);
    }

    [Fact]
    public void A_folder_named_like_a_file_is_all_in_the_folder_colour()
    {
        using var temp = new TempFolder();
        temp.AddFolder("zebra.cs");
        temp.AddFile("aaa.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        FileListView other = Make.View(app);

        // Folders come first, so the folder is the cursor's row unless the focus is elsewhere.
        TerminalScreen screen = Unfocused(app, view, other, temp.Root);

        Color folder = PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute);
        Assert.Equal(folder, screen.At("zebra").Foreground);
        Assert.Equal(folder, screen.At(".cs").Foreground);
    }

    [Fact]
    public void On_the_cursor_row_the_extension_keeps_its_category_colour_on_the_band()
    {
        using var temp = new TempFolder();
        temp.AddFile("aaa.txt", 1, Modified);
        temp.AddFile("zebra.cs", 1, Modified);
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

        TerminalScreen screen = screens[^1];
        Color band = ListRowStyle.CursorBand(screen.Normal, app.Driver!.DefaultAttribute);
        Assert.Equal(new Terminal.Gui.Drawing.Attribute(CategoryColour(app, screen, FileCategory.Code), band, TextStyle.Bold), screen.At(".cs"));
        Assert.Equal(new Terminal.Gui.Drawing.Attribute(NameColour(app, screen), band, TextStyle.Bold), screen.At("zebra"));
    }

    [Fact]
    public void A_marked_extension_is_a_dimmed_block_of_its_category_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("aaa.txt", 1, Modified);
        temp.AddFile("zebra.cs", 1, Modified);
        temp.AddFile("zzz.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        var screens = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => Host.Key(view, Key.CursorDown),
            () => Host.Key(view, Key.Space),
            () => Host.Key(view, Key.CursorDown));

        TerminalScreen screen = screens[^1];
        Assert.Equal(SelectionColors.OnOwnColor(CategoryColour(app, screen, FileCategory.Code), TextStyle.Bold, dimmed: true), screen.At(".cs"));
        Assert.Equal(SelectionColors.OnOwnColor(NameColour(app, screen), TextStyle.Bold, dimmed: true), screen.At("zebra"));
    }

    [Fact]
    public void A_matched_character_in_an_extension_is_in_the_match_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("zebra.cs", 1, Modified);
        temp.AddFile("aaa.txt", 1, Modified);
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(
            app,
            search: Search.Over(new FolderTreeSource(Entries.File(temp.Root, "zebra.cs"), Entries.File(temp.Root, "aaa.txt"))),
            post: queue.Post,
            publishInterval: TimeSpan.FromDays(1));
        FileListView other = Make.View(app);
        view.Width = 40;
        other.X = 40;
        other.Width = 40;

        TerminalScreen screen = Host.Run(
            app,
            80,
            12,
            [view, other],
            () => view.Open(temp.Root),
            () => view.Search("cs"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => other.SetFocus())[^1];

        Assert.Equal(PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("cs").Foreground);
    }

    [Theory]
    [InlineData(true, "▲")]
    [InlineData(false, "▼")]
    public void The_name_header_says_it_is_sorted_by_type_in_brackets_with_the_arrow_of_its_direction(bool ascending, string arrow)
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root), () => view.Sort(FolderSortColumn.Type, ascending))[^1];

        Assert.StartsWith($"  Name (Type) {arrow}", screen.Text(0));
    }

    [Fact]
    public void Odd_rows_are_striped_and_the_cursor_row_has_a_band_of_its_own_across_it()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        temp.AddFile("c.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Color stripe = RowStripe.For(screen.Normal, app.Driver!.DefaultAttribute);
        Color band = ListRowStyle.CursorBand(screen.Normal, app.Driver.DefaultAttribute);
        Assert.All(new[] { 0, 1, 2, 30, 79 }, x => Assert.Equal(band, screen.Cells[1][x].Attribute.Background));
        Assert.NotEqual(stripe, band);
        Assert.NotEqual(screen.Normal.Background, band);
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
        Assert.StartsWith("► f38.txt", screen.Text(10));
        Assert.Contains("f39.txt", screen.Text(11));
    }

    [Fact]
    public void Control_characters_in_a_name_are_drawn_as_their_control_pictures()
    {
        // Windows does not allow control characters in a file name, so there is no such name to draw there.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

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
        Assert.True(row.Contains("a-very-long-file-name-that-keeps-going-and-going-and-…│2.0 KB│2026-12-12 10:30"), row);
    }

    [Fact]
    public void A_wide_glyph_at_the_cut_is_not_split_and_the_row_stays_in_its_columns()
    {
        using var temp = new TempFolder();
        temp.AddFile("a漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字漢字.txt", 2048, Modified);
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

    [Fact]
    public void Without_icons_a_folder_is_its_bare_name_in_the_folder_colour_and_a_file_lines_up_with_it()
    {
        using var temp = new TempFolder();
        temp.AddFolder("docs");
        temp.AddFolder("other");
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);
        view.UseNerdIcons = false;

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Assert.StartsWith("► docs ", screen.Text(1));
        Assert.StartsWith("  other ", screen.Text(2));
        Assert.StartsWith("  a.txt ", screen.Text(3));
        Assert.Equal(PickerColors.FolderName(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("other").Foreground);
        Assert.Equal(NameColour(app, screen), screen.At("a.txt").Foreground);
    }

    [Fact]
    public void The_date_of_a_modified_time_takes_its_age_colour_and_the_time_of_day_its_own_colour()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        var clock = new TestClock(new DateTime(2026, 12, 12, 12, 0, 0));
        FileListView view = Make.View(app, clock: clock);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Assert.Equal(new Color(0xFF, 0x9A, 0x3C), screen.At("2026-12-12").Foreground);
        Assert.Equal(new Color(0x6F, 0xB3, 0xB8), screen.At("10:30").Foreground);
    }

    [Fact]
    public void On_the_cursor_row_the_date_is_not_bold_and_the_time_and_the_rest_of_the_row_are()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        temp.AddFile("b.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        var clock = new TestClock(new DateTime(2026, 12, 12, 12, 0, 0));
        FileListView view = Make.View(app, clock: clock);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        int cursor = screen.RowOf("a.txt");
        int other = screen.RowOf("b.txt");
        int date = screen.Text(cursor).IndexOf("2026-12-12", StringComparison.Ordinal);
        int time = screen.Text(cursor).IndexOf("10:30", StringComparison.Ordinal);
        Assert.True(date >= 0 && time >= 0, screen.Text(cursor));
        Assert.Equal(TextStyle.None, screen.Cells[cursor][date].Attribute.Style & TextStyle.Bold);
        Assert.Equal(TextStyle.Bold, screen.Cells[cursor][time].Attribute.Style & TextStyle.Bold);
        Assert.Equal(TextStyle.Bold, screen.Cells[cursor][screen.Text(cursor).IndexOf("a.txt", StringComparison.Ordinal)].Attribute.Style & TextStyle.Bold);

        // The date keeps the colour of the same age on another row, which is not bold.
        int otherDate = screen.Text(other).IndexOf("2026-12-12", StringComparison.Ordinal);
        Assert.Equal(screen.Cells[other][otherDate].Attribute.Foreground, screen.Cells[cursor][date].Attribute.Foreground);
    }

    [Fact]
    public void Each_permissions_group_is_drawn_in_its_combination_colour_and_a_special_bit_apart()
    {
        using var temp = new TempFolder();
        temp.AddFile("a.txt", 1, Modified);
        using IApplication app = Host.Start(80, 12);
        var queue = new UiQueue();
        FileListView view = Make.View(
            app,
            post: queue.Post,
            columns: [FileListColumns.Permissions()],
            details: _ => new FileDetails("-rwsr-x---", "alice:staff", null));

        TerminalScreen screen = Host.Run(
            app,
            80,
            12,
            [view],
            () => view.Open(temp.Root),
            () => queue.DrainUntil(() => view.Entries.All(entry => entry.Details is not null)))[^1];

        int row = screen.RowOf("a.txt");
        int at = screen.Text(row).IndexOf("- rws r-x ---", StringComparison.Ordinal);
        Assert.True(at >= 0, screen.Text(row));
        Assert.Equal(ModeColors.ForGroup(true, true, true), screen.Cells[row][at + 2].Attribute.Foreground);
        Assert.Equal(ModeColors.Special, screen.Cells[row][at + 4].Attribute.Foreground);
        Assert.Equal(ModeColors.ForGroup(true, false, true), screen.Cells[row][at + 6].Attribute.Foreground);
        Assert.Equal(ModeColors.ForGroup(false, false, false), screen.Cells[row][at + 10].Attribute.Foreground);
    }

    // The underlined text of the screen's row that holds the name.
    private static string Underlined(TerminalScreen screen, int row) => string.Concat(
        screen.Cells[row].Where(cell => cell.Attribute.Style.HasFlag(TextStyle.Underline)).Select(cell => cell.Grapheme));

    private static int RowOf(TerminalScreen screen, string text) =>
        Enumerable.Range(0, screen.Cells.Count).First(row => screen.Text(row).Contains(text, StringComparison.Ordinal));

    [Fact]
    public void A_links_name_is_underlined_and_a_broken_links_is_in_the_missing_colour()
    {
        if (OperatingSystem.IsWindows()) return;

        using var temp = new TempFolder();
        temp.AddFolder("docs");
        temp.AddFile("plain.txt", 1, Modified);
        Directory.CreateSymbolicLink(Path.Combine(temp.Root, "shortcut"), "docs");
        File.CreateSymbolicLink(Path.Combine(temp.Root, "alias.txt"), "plain.txt");
        File.CreateSymbolicLink(Path.Combine(temp.Root, "dangling.md"), "gone.md");
        using IApplication app = Host.Start(80, 12);
        FileListView view = Make.View(app);

        TerminalScreen screen = Host.Run(app, 80, 12, [view], () => view.Open(temp.Root))[^1];

        Assert.Equal("shortcut", Underlined(screen, RowOf(screen, "shortcut")));
        Assert.Equal("alias.txt", Underlined(screen, RowOf(screen, "alias.txt")));
        Assert.Equal("dangling.md", Underlined(screen, RowOf(screen, "dangling.md")));
        Assert.Equal(string.Empty, Underlined(screen, RowOf(screen, "plain.txt")));
        Assert.Equal(string.Empty, Underlined(screen, RowOf(screen, "docs")));
        Assert.Equal(PickerColors.Missing, screen.At("dangling").Foreground);
        Assert.Equal(PickerColors.Missing, screen.At(".md").Foreground);
        Assert.Equal(NameColour(app, screen), screen.At("alias").Foreground);
    }

    [Fact]
    public void In_a_find_a_links_last_part_is_underlined_and_its_matched_characters_keep_the_match_colour()
    {
        if (OperatingSystem.IsWindows()) return;

        using var temp = new TempFolder();
        string sub = temp.AddFolder("sub");
        File.CreateSymbolicLink(Path.Combine(sub, "dangling.cs"), "gone.cs");
        var queue = new UiQueue();
        using IApplication app = Host.Start(80, 12);
        FolderEntry link = FolderListing.Read(sub).Entries.Single();
        FileListView view = Make.View(app, search: Search.Over(new EnumeratedSource(link)), post: queue.Post, publishInterval: TimeSpan.FromDays(1));
        FileListView other = Make.View(app);
        view.Width = 40;
        other.X = 40;
        other.Width = 40;

        TerminalScreen screen = Host.Run(
            app,
            80,
            12,
            [view, other],
            () => view.Open(temp.Root),
            () => view.Search("cs"),
            () => queue.WaitForPost(),
            () => queue.Drain(),
            () => other.SetFocus())[^1];

        int row = RowOf(screen, "dangling.cs");
        Assert.Equal("dangling.cs", Underlined(screen, row));
        Assert.Equal(PickerColors.Missing, screen.At("dangling").Foreground);
        Assert.Equal(PickerColors.Match(screen.Normal.Background, app.Driver!.DefaultAttribute), screen.At("cs").Foreground);
    }
}
