using System.Globalization;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Tests.Files;

/// <summary>The fixed units of the Size column, the permissions in both formats, and their colours.</summary>
public sealed class FileListFormatTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly CultureInfo German = new("de-DE");

    [Theory]
    [InlineData(0L, SizeFormat.Bytes, "0")]
    [InlineData(1L, SizeFormat.Bytes, "1")]
    [InlineData(1234567L, SizeFormat.Bytes, "1,234,567")]
    [InlineData(5497558138880L, SizeFormat.Bytes, "5,497,558,138,880")]
    [InlineData(0L, SizeFormat.Kilobytes, "0")]
    [InlineData(1L, SizeFormat.Kilobytes, "<0.1")]
    [InlineData(1536L, SizeFormat.Kilobytes, "1.5")]
    [InlineData(1L, SizeFormat.Megabytes, "<0.01")]
    [InlineData(1048576L * 3, SizeFormat.Megabytes, "3.00")]
    [InlineData(5497558138880L, SizeFormat.Gigabytes, "5,120.00")]
    public void A_fixed_unit_is_the_number_alone_with_the_culture_s_grouping(long bytes, SizeFormat unit, string expected)
    {
        Assert.Equal(expected, ByteSize.Number(bytes, unit, Invariant));
    }

    [Fact]
    public void A_fixed_unit_follows_the_culture_s_separators()
    {
        Assert.Equal("1.234.567", ByteSize.Number(1234567, SizeFormat.Bytes, German));
        Assert.Equal("1,5", ByteSize.Number(1536, SizeFormat.Kilobytes, German));
        Assert.Equal("<0,1", ByteSize.Number(1, SizeFormat.Kilobytes, German));
    }

    [Fact]
    public void Automatic_has_no_fixed_unit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ByteSize.Number(1, SizeFormat.Automatic, Invariant));
    }

    [Theory]
    [InlineData(SizeFormat.Automatic, "Size", 10)]
    [InlineData(SizeFormat.Bytes, "Size B", 25)]
    [InlineData(SizeFormat.Kilobytes, "Size KB", 23)]
    [InlineData(SizeFormat.Megabytes, "Size MB", 20)]
    [InlineData(SizeFormat.Gigabytes, "Size GB", 16)]
    public void The_size_column_names_its_unit_and_is_wide_enough_for_the_largest_number(SizeFormat format, string title, int maxWidth)
    {
        FileListColumn size = FileListColumns.Size(format);

        Assert.Equal(title, size.Title);
        Assert.Equal(maxWidth, size.MaxWidth);
    }

    [Theory]
    [InlineData("-rw-r--r--", "- rw- r-- r--")]
    [InlineData("-rwsr-xr-x", "- rws r-x r-x")]
    [InlineData("drwxrwxrwt", "d rwx rwx rwt")]
    public void The_text_format_has_a_blank_after_the_type_letter_and_between_the_groups(string permissions, string expected)
    {
        Assert.Equal(expected, ModeText.Text(permissions, ModeFormat.Text));
    }

    [Theory]
    [InlineData("-rw-r--r--", "644")]
    [InlineData("-rwsr-xr-x", "4755")]
    [InlineData("-rwSr-xr-x", "4655")]
    [InlineData("-rwxr-sr-x", "2755")]
    [InlineData("drwxrwxrwt", "1777")]
    [InlineData("drwxrwxrwT", "1776")]
    [InlineData("-rwxr-x---", "750")]
    public void The_numeric_format_is_the_octal_groups_with_a_leading_digit_for_a_special_bit(string permissions, string expected)
    {
        Assert.Equal(expected, ModeText.Text(permissions, ModeFormat.Numeric));
    }

    [Fact]
    public void Text_of_another_length_is_shown_as_it_is()
    {
        Assert.Equal("abc", ModeText.Text("abc", ModeFormat.Numeric));
        Assert.Equal([new FileListPart("abc", null)], ModeText.Parts("abc", ModeFormat.Text));
    }

    [Fact]
    public void The_permissions_column_takes_the_width_of_its_format()
    {
        Assert.Equal((13, 13), (FileListColumns.Permissions(ModeFormat.Text).MinWidth, FileListColumns.Permissions(ModeFormat.Text).MaxWidth));
        Assert.Equal((4, 4), (FileListColumns.Permissions(ModeFormat.Numeric).MinWidth, FileListColumns.Permissions(ModeFormat.Numeric).MaxWidth));
    }

    [Fact]
    public void Eight_read_write_execute_combinations_have_eight_distinct_colours()
    {
        var colours = new HashSet<Color>();
        for (int bits = 0; bits < 8; bits++)
        {
            colours.Add(ModeColors.ForGroup((bits & 4) != 0, (bits & 2) != 0, (bits & 1) != 0));
        }

        Assert.Equal(8, colours.Count);
    }

    [Theory]
    [InlineData("-r--r--r--", ModeFormat.Text)]
    [InlineData("-r--r--r--", ModeFormat.Numeric)]
    public void A_group_has_the_same_colour_in_every_position(string permissions, ModeFormat format)
    {
        Color read = ModeColors.ForGroup(true, false, false);

        IReadOnlyList<FileListPart> parts = ModeText.Parts(permissions, format);

        Assert.Equal(3, parts.Count(part => part.Text is "r" or "4" && part.Foreground == read));
    }

    [Theory]
    [InlineData("-rw-rwxr--", false, ModeFormat.Numeric)]
    [InlineData("-rw-rwxr--", false, ModeFormat.Text)]
    [InlineData("drwxrw-r--", true, ModeFormat.Numeric)]
    [InlineData("drwxrw-r--", true, ModeFormat.Text)]
    public void Only_the_usual_group_of_a_file_or_a_folder_has_the_colour_of_its_name(string permissions, bool isFolder, ModeFormat format)
    {
        var name = new Color(1, 2, 3);

        IReadOnlyList<FileListPart> parts = ModeText.Parts(permissions, format, isFolder, name);

        // The digits or letters of each group, without the type letter and the blanks.
        Color?[] colours = parts.Where(part => part.Foreground is not null).Select(part => part.Foreground).ToArray();
        int size = colours.Length / 3;
        Assert.All(colours[..size], colour => Assert.Equal(name, colour));
        Assert.All(colours[size..(2 * size)], colour => Assert.Equal(ModeColors.ForGroup(true, true, !isFolder), colour));
        Assert.All(colours[(2 * size)..], colour => Assert.Equal(ModeColors.ForGroup(true, false, false), colour));
    }

    [Fact]
    public void A_special_bit_has_its_own_colour_and_the_rest_of_the_group_its_underlying_combination()
    {
        IReadOnlyList<FileListPart> parts = ModeText.Parts("-rwsr-xr-x", ModeFormat.Text);

        Assert.Equal(ModeColors.Special, parts[4].Foreground);
        Assert.Equal(ModeColors.ForGroup(true, true, true), parts[2].Foreground);
    }

    [Fact]
    public void The_special_digit_of_the_numeric_format_has_its_own_colour()
    {
        IReadOnlyList<FileListPart> parts = ModeText.Parts("-rwsr-xr-x", ModeFormat.Numeric);

        Assert.Equal(("4", ModeColors.Special), (parts[0].Text, parts[0].Foreground));
        Assert.Equal(ModeColors.ForGroup(true, true, true), parts[1].Foreground);
    }

    [Theory]
    [InlineData(ModeFormat.Text)]
    [InlineData(ModeFormat.Numeric)]
    public void Every_standard_column_has_parts_that_join_to_its_text_in_every_format(ModeFormat format)
    {
        FolderEntry entry = new FolderEntry("notes.txt", "/x/notes.txt", false, false, 1536, new DateTime(2026, 12, 12, 10, 30, 0))
            with { Details = new FileDetails("-rwsr-x---", "alice:staff", null) };
        var now = new DateTime(2026, 12, 13, 12, 0, 0);
        IReadOnlyList<FileListColumn> columns =
            [.. FileListColumns.Standard(() => now), FileListColumns.Permissions(format), FileListColumns.Owner(), FileListColumns.Blocked()];
        var white = new Color(0xFF, 0xFF, 0xFF);
        var colors = new FileListColors(white, white, white, white);

        foreach (FileListColumn column in columns)
        {
            Assert.Equal(column.Text(entry), string.Concat(column.PartsOf(entry, colors).Select(part => part.Text)));
        }
    }
}
