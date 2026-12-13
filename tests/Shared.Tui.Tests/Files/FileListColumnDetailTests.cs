using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The columns for details, and the layout rules that let a column be dropped for the name: the need of the last shown column, and the
/// columns that are shown only while some entry has text in them. Pure: no application is started.
/// </summary>
public sealed class FileListColumnDetailTests
{
    private static readonly DateTime Modified = new(2026, 12, 12, 10, 30, 0);

    private static FileListColumn Column(string title, int min, int max, int nameWidthNeeded = FileListLayout.MinNameWidth, bool hideWhenEmpty = false) =>
        new(title, null, _ => string.Empty, false, min, max, null, nameWidthNeeded, hideWhenEmpty);

    private static FolderEntry File(string name, FileDetails? details = null) =>
        new(name, Path.Combine("/folder", name), false, false, 1, Modified) { Details = details };

    [Fact]
    public void A_column_is_dropped_while_the_name_would_be_narrower_than_the_last_shown_column_needs()
    {
        // Name 28 with both shown is under B's need of 32, so B goes; the name is then 39, which is over A's need of 20, so A stays.
        FileListColumn[] columns = [Column("A", 5, 5, 20), Column("B", 10, 10, 32)];

        FileListLayout.Result layout = FileListLayout.Compute(45, columns, [5, 10]);

        Assert.Equal(39, layout.NameWidth);
        Assert.Equal([new FileListLayout.Shown(0, 40, 5)], layout.Columns);
    }

    [Fact]
    public void A_name_of_exactly_the_need_keeps_the_column()
    {
        FileListColumn[] columns = [Column("A", 5, 5, 20), Column("B", 10, 10, 32)];

        FileListLayout.Result layout = FileListLayout.Compute(52, columns, [5, 10]);

        Assert.Equal(35, layout.NameWidth);
        Assert.Equal(2, layout.Columns.Count);
    }

    [Fact]
    public void Only_the_last_shown_column_is_checked_against_its_need()
    {
        // The name is 18 wide with both shown. The last column needs 10, so both stay, though the first would want 40.
        FileListColumn[] columns = [Column("A", 5, 5, 40), Column("B", 5, 5, 10)];

        FileListLayout.Result layout = FileListLayout.Compute(30, columns, [5, 5]);

        Assert.Equal(18, layout.NameWidth);
        Assert.Equal(2, layout.Columns.Count);
    }

    [Fact]
    public void Columns_that_are_not_present_are_left_out_and_take_no_width()
    {
        FileListColumn[] columns = [Column("A", 6, 6), Column("Hidden", 7, 7, hideWhenEmpty: true), Column("C", 4, 4)];

        FileListLayout.Result layout = FileListLayout.Compute(80, columns, [6, 7, 4], [true, false, true]);

        Assert.Equal(80 - 7 - 5, layout.NameWidth);
        Assert.Equal([new FileListLayout.Shown(0, 69, 6), new FileListLayout.Shown(2, 76, 4)], layout.Columns);
    }

    [Fact]
    public void A_presence_list_of_another_length_is_refused()
    {
        FileListColumn[] columns = [Column("A", 6, 6)];

        Assert.Throws<ArgumentException>(() => FileListLayout.Compute(80, columns, [6], [true, true]));
    }

    [Fact]
    public void The_permissions_column_is_ten_wide_the_owner_column_is_eight_to_seventeen_and_both_need_32_name_columns()
    {
        FileListColumn permissions = FileListColumns.Permissions();
        FileListColumn owner = FileListColumns.Owner();

        Assert.Equal((13, 13, 32, false), (permissions.MinWidth, permissions.MaxWidth, permissions.NameWidthNeeded, permissions.HideWhenEmpty));
        Assert.Equal((8, 17, 32, false), (owner.MinWidth, owner.MaxWidth, owner.NameWidthNeeded, owner.HideWhenEmpty));
        Assert.Null(permissions.Sort);
        Assert.Null(owner.Sort);
    }

    [Fact]
    public void The_permissions_and_owner_texts_are_the_details_or_empty_without_them()
    {
        FolderEntry detailed = File("a.txt", new FileDetails("-rwxr-x---", "alice:staff", null));
        FolderEntry bare = File("b.txt");

        Assert.Equal("- rwx r-x ---", FileListColumns.Permissions().Text(detailed));
        Assert.Equal("alice:staff", FileListColumns.Owner().Text(detailed));
        Assert.Equal(string.Empty, FileListColumns.Permissions().Text(bare));
        Assert.Equal(string.Empty, FileListColumns.Owner().Text(bare));
    }

    [Fact]
    public void The_blocked_column_says_blocked_in_the_missing_colour_and_hides_when_no_entry_is_blocked()
    {
        FileListColumn blocked = FileListColumns.Blocked();
        FolderEntry yes = File("download.zip", new FileDetails(null, null, true));
        FolderEntry no = File("local.txt", new FileDetails(null, null, false));
        FolderEntry unknown = File("unknown.txt");

        Assert.Equal("blocked", blocked.Text(yes));
        Assert.Equal(string.Empty, blocked.Text(no));
        Assert.Equal(string.Empty, blocked.Text(unknown));
        Assert.Equal((7, 7, 20, true), (blocked.MinWidth, blocked.MaxWidth, blocked.NameWidthNeeded, blocked.HideWhenEmpty));
        Assert.Equal(PickerColors.Missing, blocked.Foreground!(yes, new Color(0xFF, 0xFF, 0xFF)));
    }

    [Fact]
    public void For_this_system_the_standard_columns_come_first_then_the_platform_details_only()
    {
        string[] titles = FileListColumns.ForThisSystem().Select(column => column.Title).ToArray();

        string[] expected = OperatingSystem.IsLinux()
            ? ["Size", "Modified", "Type", "Mode", "Owner"]
            : OperatingSystem.IsWindows()
                ? ["Size", "Modified", "Type", "Blocked"]
                : ["Size", "Modified", "Type"];
        Assert.Equal(expected, titles);
    }

    [Fact]
    public void A_column_that_hides_when_empty_is_left_out_of_the_layout_when_no_entry_has_its_text()
    {
        FileListColumn blocked = FileListColumns.Blocked();
        FileListColumn owner = FileListColumns.Owner();
        IReadOnlyList<FileListColumn> columns = [owner, blocked];

        // The header of Blocked is 7 wide, which is not its text: with no entry blocked, it has no candidate row, so it is left out.
        FileListLayout.Result layout = FileListLayout.Compute(60, columns, [11, 7], [true, false]);

        Assert.DoesNotContain(layout.Columns, shown => columns[shown.Index].Title == "Blocked");
        Assert.Equal([new FileListLayout.Shown(0, 49, 11)], layout.Columns);
    }
}
