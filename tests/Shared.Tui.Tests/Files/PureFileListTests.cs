using System.Globalization;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.FileServices;

namespace Shared.Tui.Tests.Files;

public sealed class ByteSizeTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1L, "1 B")]
    [InlineData(1023L, "1,023 B")]
    [InlineData(1024L, "1.0 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1048575L, "1.0 MB")]
    [InlineData(1048576L, "1.0 MB")]
    [InlineData(1073741824L, "1.0 GB")]
    [InlineData(1099511627776L, "1.0 TB")]
    [InlineData(1125899906842624L, "1.0 PB")]
    [InlineData(1152921504606846976L, "1.0 EB")]
    [InlineData(long.MaxValue, "8.0 EB")]
    public void Formats_in_the_largest_binary_unit_with_one_decimal(long bytes, string expected)
    {
        Assert.Equal(expected, ByteSize.Format(bytes, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_value_that_rounds_to_1024_moves_to_the_next_unit()
    {
        // 1,048,545 bytes is 1,023.97 KB, which would read "1024.0 KB": it is "1.0 MB" instead.
        Assert.Equal("1.0 MB", ByteSize.Format(1048545, CultureInfo.InvariantCulture));

        // 1,048,514 bytes is 1,023.94 KB, which still rounds to 1,023.9 and so stays in KB.
        Assert.Equal("1023.9 KB", ByteSize.Format(1048514, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_digit_grouping_and_decimal_separator_follow_the_culture()
    {
        var german = new CultureInfo("de-DE");

        Assert.Equal("1.023 B", ByteSize.Format(1023, german));
        Assert.Equal("1,5 KB", ByteSize.Format(1536, german));
    }

    [Fact]
    public void A_negative_size_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteSize.Format(-1, CultureInfo.InvariantCulture));
    }
}

public sealed class FolderHistoryTests
{
    [Fact]
    public void An_empty_history_has_nowhere_to_go_and_does_not_change()
    {
        var history = new FolderHistory();

        Assert.Null(history.PeekBack);
        Assert.Null(history.PeekForward);
        Assert.Null(history.MoveBack("/a"));
        Assert.Null(history.MoveForward("/a"));
        Assert.Null(history.PeekBack);
        Assert.Null(history.PeekForward);
    }

    [Fact]
    public void Back_returns_the_folder_visited_and_puts_the_current_one_on_the_forward_stack()
    {
        var history = new FolderHistory();
        history.Visit("/a");

        Assert.Equal("/a", history.PeekBack);
        Assert.Equal("/a", history.MoveBack("/b"));
        Assert.Null(history.PeekBack);
        Assert.Equal("/b", history.PeekForward);
        Assert.Equal("/b", history.MoveForward("/a"));
        Assert.Equal("/a", history.PeekBack);
    }

    [Fact]
    public void A_visit_does_not_push_the_same_folder_twice_in_a_row()
    {
        var history = new FolderHistory();
        history.Visit("/a");
        history.Visit("/a/");

        Assert.Equal("/a", history.MoveBack("/b"));
        Assert.Null(history.PeekBack);
    }

    [Fact]
    public void A_visit_clears_the_forward_folders()
    {
        var history = new FolderHistory();
        history.Visit("/a");
        history.MoveBack("/b");
        Assert.Equal("/b", history.PeekForward);

        history.Visit("/c");

        Assert.Null(history.PeekForward);
    }

    [Fact]
    public void A_trailing_separator_is_not_a_different_folder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "x");
        var history = new FolderHistory();
        history.Visit(folder + Path.DirectorySeparatorChar);

        history.Visit(folder);

        Assert.Equal(folder + Path.DirectorySeparatorChar, history.MoveBack("/y"));
        Assert.Null(history.PeekBack);
    }
}

public sealed class FileListLayoutTests
{
    // Three columns with fixed widths: size 6, modified 16, type 6. The widths do not depend on the culture, so the numbers below are exact.
    private static readonly int[] StandardWidths = [6, 16, 6];
    private static readonly IReadOnlyList<FileListColumn> Standard = [Column("Size", 6, 10), Column("Modified", 16, 16), Column("Type", 6, 12)];

    private static FileListColumn Column(string title, int min, int max) => new(title, null, _ => string.Empty, false, min, max, null);

    [Fact]
    public void Name_takes_the_width_the_columns_leave_and_each_column_has_a_separator_before_it()
    {
        FileListLayout.Result layout = FileListLayout.Compute(80, Standard, StandardWidths);

        // 80 - (7 + 17 + 7) = 49 for the name, then a separator and the column, three times.
        Assert.Equal(49, layout.NameWidth);
        Assert.Equal([(0, 50, 6), (1, 57, 16), (2, 74, 6)], layout.Columns.Select(c => (c.Index, c.X, c.Width)));
        Assert.Equal(79, layout.Columns[2].X + layout.Columns[2].Width - 1);
    }

    [Fact]
    public void Each_width_is_held_between_its_minimum_and_maximum()
    {
        IReadOnlyList<FileListColumn> columns =
        [
            new("A", null, _ => "", false, 6, 9, null),
            new("B", null, _ => "", false, 6, 9, null),
        ];

        FileListLayout.Result layout = FileListLayout.Compute(80, columns, [3, 50]);

        Assert.Equal([6, 9], layout.Columns.Select(c => c.Width));
    }

    [Fact]
    public void Columns_are_dropped_from_the_last_until_the_name_has_twenty_columns()
    {
        // At 40 columns the name would get 40 - 33 = 7. Type goes: 14. Modified goes: 33. Only Size is left.
        FileListLayout.Result layout = FileListLayout.Compute(40, Standard, StandardWidths);

        Assert.Equal(33, layout.NameWidth);
        Assert.Equal([0], layout.Columns.Select(c => c.Index));
    }

    [Fact]
    public void Dropping_stops_as_soon_as_the_name_has_twenty_columns()
    {
        // At 47 columns all three would leave 16, so Type goes, and the name gets 47 - 24 = 23.
        FileListLayout.Result layout = FileListLayout.Compute(47, Standard, StandardWidths);

        Assert.Equal(23, layout.NameWidth);
        Assert.Equal([0, 1], layout.Columns.Select(c => c.Index));
    }

    [Fact]
    public void A_name_of_exactly_twenty_columns_keeps_every_column()
    {
        // 51 - (7 + 17 + 7) = 20.
        FileListLayout.Result layout = FileListLayout.Compute(51, Standard, StandardWidths);

        Assert.Equal(20, layout.NameWidth);
        Assert.Equal([0, 1, 2], layout.Columns.Select(c => c.Index));
    }

    [Fact]
    public void At_eight_columns_the_name_alone_shows_with_the_whole_width()
    {
        FileListLayout.Result layout = FileListLayout.Compute(8, Standard, StandardWidths);

        Assert.Equal(8, layout.NameWidth);
        Assert.Empty(layout.Columns);
    }

    [Fact]
    public void A_width_of_zero_or_less_gives_no_name_and_no_columns()
    {
        FileListLayout.Result layout = FileListLayout.Compute(-3, Standard, StandardWidths);

        Assert.Equal(0, layout.NameWidth);
        Assert.Empty(layout.Columns);
    }

    [Fact]
    public void The_widest_texts_must_be_one_for_each_column()
    {
        Assert.Throws<ArgumentException>(() => FileListLayout.Compute(80, Standard, [6]));
    }

    [Fact]
    public void A_wanted_name_width_leaves_the_spare_width_blank_at_the_right()
    {
        FileListLayout.Result layout = FileListLayout.Compute(80, Standard, StandardWidths, wantedName: 30);

        Assert.Equal(30, layout.NameWidth);
        Assert.Equal([(0, 31, 6), (1, 38, 16), (2, 55, 6)], layout.Columns.Select(c => (c.Index, c.X, c.Width)));
    }

    [Fact]
    public void A_wanted_name_width_is_held_between_the_minimum_and_the_room_the_columns_leave()
    {
        Assert.Equal(FileListLayout.MinNameWidth, FileListLayout.Compute(80, Standard, StandardWidths, wantedName: 5).NameWidth);
        Assert.Equal(49, FileListLayout.Compute(80, Standard, StandardWidths, wantedName: 100).NameWidth);
    }

    [Fact]
    public void With_no_column_shown_the_name_takes_the_whole_width_whatever_is_wanted()
    {
        Assert.Equal(8, FileListLayout.Compute(8, Standard, StandardWidths, wantedName: 30).NameWidth);
    }
}

public sealed class NameTypeAheadTests
{
    private static readonly DateTime Start = new(2026, 12, 13, 9, 0, 0);

    private static FolderEntry[] Names(params string[] names) =>
        names.Select(name => new FolderEntry(name, "/x/" + name, false, false, 0, null)).ToArray();

    [Fact]
    public void A_prefix_matches_case_insensitively_from_the_cursor_on()
    {
        FolderEntry[] entries = Names("alpha", "Beta", "bravo", "gamma");

        Assert.Equal(1, new NameTypeAhead().Type(entries, 0, "B", Start));
    }

    [Fact]
    public void The_search_wraps_round_to_the_top()
    {
        FolderEntry[] entries = Names("alpha", "beta", "gamma");

        Assert.Equal(0, new NameTypeAhead().Type(entries, 2, "a", Start));
    }

    [Fact]
    public void Leading_dots_are_ignored_on_the_names_and_on_the_typed_text()
    {
        FolderEntry[] entries = Names("alpha", ".gitignore", "zeta");

        Assert.Equal(1, new NameTypeAhead().Type(entries, 0, "g", Start));
    }

    [Fact]
    public void A_row_that_matches_keeps_the_cursor_on_it()
    {
        FolderEntry[] entries = Names("apple", "apricot", "banana");

        Assert.Equal(1, new NameTypeAhead().Type(entries, 1, "a", Start));
    }

    [Fact]
    public void Characters_within_the_window_extend_the_prefix()
    {
        FolderEntry[] entries = Names("apple", "apricot", "banana");
        var typeAhead = new NameTypeAhead();

        Assert.Equal(0, typeAhead.Type(entries, 2, "a", Start));
        Assert.Equal(0, typeAhead.Type(entries, 0, "p", Start + TimeSpan.FromMilliseconds(400)));
        Assert.Equal(1, typeAhead.Type(entries, 0, "r", Start + TimeSpan.FromMilliseconds(800)));
    }

    [Fact]
    public void The_window_is_500_milliseconds_and_a_later_character_starts_a_new_prefix()
    {
        FolderEntry[] entries = Names("apple", "banana", "cherry");
        var typeAhead = new NameTypeAhead();
        Assert.Equal(0, typeAhead.Type(entries, 2, "a", Start));

        Assert.Equal(1, typeAhead.Type(entries, 0, "b", Start + TimeSpan.FromMilliseconds(501)));
    }

    [Fact]
    public void The_same_letter_again_cycles_through_the_matches_and_wraps_round()
    {
        FolderEntry[] entries = Names("apple", "banana", "apricot", "avocado");
        var typeAhead = new NameTypeAhead();

        Assert.Equal(0, typeAhead.Type(entries, 0, "a", Start));
        Assert.Equal(2, typeAhead.Type(entries, 0, "a", Start + TimeSpan.FromMilliseconds(100)));
        Assert.Equal(3, typeAhead.Type(entries, 2, "a", Start + TimeSpan.FromMilliseconds(200)));
        Assert.Equal(0, typeAhead.Type(entries, 3, "a", Start + TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void A_character_that_matches_nothing_is_ignored_and_the_prefix_stays()
    {
        FolderEntry[] entries = Names("apple", "banana");
        var typeAhead = new NameTypeAhead();
        Assert.Equal(0, typeAhead.Type(entries, 0, "a", Start));

        Assert.Null(typeAhead.Type(entries, 0, "z", Start + TimeSpan.FromMilliseconds(100)));
        Assert.Equal(0, typeAhead.Type(entries, 0, "p", Start + TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void A_dot_alone_matches_nothing_and_is_ignored()
    {
        FolderEntry[] entries = Names(".config", "apple");
        var typeAhead = new NameTypeAhead();

        Assert.Null(typeAhead.Type(entries, 1, ".", Start));
        Assert.Equal(0, typeAhead.Type(entries, 1, "c", Start));
    }

    [Fact]
    public void No_rows_match_nothing()
    {
        Assert.Null(new NameTypeAhead().Type([], 0, "a", Start));
    }
}

public sealed class FileListColumnsTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0);
    private static readonly Color Normal = new(0x20, 0x40, 0x60);

    [Fact]
    public void Size_is_right_aligned_in_the_culture_s_bytes_format_and_empty_for_a_folder_or_an_unknown_size()
    {
        FileListColumn size = FileListColumns.Size();

        Assert.True(size.RightAligned);
        Assert.Equal(FolderSortColumn.Size, size.Sort);
        Assert.Equal(ByteSize.Format(1536, CultureInfo.CurrentCulture), size.Text(Entries.File("/x", "a.bin", 1536)));
        Assert.Equal(string.Empty, size.Text(Entries.Folder("/x", "docs")));
        Assert.Equal(string.Empty, size.Text(new FolderEntry("b", "/x/b", false, false, null, null)));
    }

    [Fact]
    public void The_type_is_the_extension_and_a_folder_is_marked_as_one()
    {
        FileListColumn type = FileListColumns.Type();

        Assert.Equal(".txt", type.Text(Entries.File("/x", "notes.txt")));
        Assert.Equal(string.Empty, type.Text(Entries.File("/x", "Makefile")));
        Assert.Equal("<Folder>", type.Text(Entries.Folder("/x", "docs")));
    }

    [Fact]
    public void The_type_colour_is_the_one_the_system_gives_a_file_and_none_for_a_folder()
    {
        FileListColumn type = FileListColumns.Type();
        var provider = new FileSystemColorProvider();

        Color? colour = type.Foreground!(Entries.File("/x", "Program.cs"), Normal);

        Assert.Equal(provider.GetColor(new System.IO.Abstractions.FileSystem().FileInfo.New("/x/Program.cs")), colour);
        Assert.Null(type.Foreground!(Entries.Folder("/x", "docs"), Normal));
    }

    [Fact]
    public void The_modified_time_is_in_the_short_format_and_as_wide_as_the_dialog_column()
    {
        FileListColumn modified = FileListColumns.Modified(() => Now);
        var when = new DateTime(2026, 12, 1, 14, 30, 0);

        IReadOnlyList<ModifiedRun> automatic = ModifiedText.Split(ModifiedText.Pattern(null, CultureInfo.CurrentCulture));
        Assert.Equal(ModifiedText.Format(when, automatic, CultureInfo.CurrentCulture), modified.Text(Entries.File("/x", "a", 0, when)));
        Assert.Equal(string.Empty, modified.Text(Entries.File("/x", "a", 0, null)));
        Assert.Equal(modified.MinWidth, modified.MaxWidth);
        Assert.Equal(ModifiedText.Width(null, CultureInfo.CurrentCulture), modified.MinWidth);
    }

    [Fact]
    public void A_modified_time_within_a_day_uses_the_recently_modified_colour()
    {
        Assert.Equal((Color?)AppLook.RecentlyModified, FileListColumns.AgeColor(Now.AddHours(-12), Normal, Now));
    }

    [Fact]
    public void A_time_in_the_future_counts_as_recent()
    {
        Assert.Equal((Color?)AppLook.RecentlyModified, FileListColumns.AgeColor(Now.AddHours(1), Normal, Now));
    }

    [Fact]
    public void A_time_of_a_few_days_is_two_thirds_of_the_way_to_the_recent_colour()
    {
        Assert.Equal((Color?)Mix(Normal, AppLook.RecentlyModified, 2, 3), FileListColumns.AgeColor(Now.AddDays(-3), Normal, Now));
    }

    [Fact]
    public void A_time_of_a_few_weeks_is_a_third_of_the_way_and_an_older_one_is_normal()
    {
        Assert.Equal((Color?)Mix(Normal, AppLook.RecentlyModified, 1, 3), FileListColumns.AgeColor(Now.AddDays(-20), Normal, Now));
        Assert.Null(FileListColumns.AgeColor(Now.AddDays(-60), Normal, Now));
        Assert.Null(FileListColumns.AgeColor(null, Normal, Now));
    }

    [Fact]
    public void The_standard_columns_are_size_modified_and_type_in_that_order()
    {
        Assert.Equal(["Size", "Modified", "Type"], FileListColumns.Standard().Select(c => c.Title));
    }

    private static Color Mix(Color from, Color to, int numerator, int denominator) => new(
        (int)Math.Round(from.R + (to.R - from.R) * (double)numerator / denominator, MidpointRounding.AwayFromZero),
        (int)Math.Round(from.G + (to.G - from.G) * (double)numerator / denominator, MidpointRounding.AwayFromZero),
        (int)Math.Round(from.B + (to.B - from.B) * (double)numerator / denominator, MidpointRounding.AwayFromZero));
}
