using System.Globalization;
using Shared.Core;
using Terminal.Gui.Drawing;
using Terminal.Gui.FileServices;

namespace Shared.Tui.Files;

/// <summary>
/// The standard columns of a file list: the size, the modified time and the type. A list shows them in this order after the name, and
/// callers may add their own columns. The modified time takes a clock so that its colours can be tested.
/// </summary>
public static class FileListColumns
{
    private const int Day = 1;
    private const int Week = 7;
    private const int Month = 30;

    // The colour of the time of day in the Modified column, apart from the date's age colour and the normal foreground.
    private static readonly Color TimeColor = new(0x6F, 0xB3, 0xB8);

    private static readonly FileSystemColorProvider ColorProvider = new();
    private static readonly System.IO.Abstractions.FileSystem FileSystem = new();

    /// <summary>The standard columns, in order: Size, Modified, Type.</summary>
    /// <param name="clock">The clock the modified colours are judged by. Null uses the local time.</param>
    /// <param name="formats">The formats of the columns. Null uses <see cref="FileListFormats.Default"/>.</param>
    public static IReadOnlyList<FileListColumn> Standard(Func<DateTime>? clock = null, FileListFormats? formats = null)
    {
        FileListFormats chosen = formats ?? FileListFormats.Default;
        return [Size(chosen.Size), Modified(clock, chosen.Modified), Type()];
    }

    /// <summary>
    /// The standard columns, then the details this system has: the permissions and the owner on Linux, the blocked flag on Windows. A column
    /// the system has no detail for is not in the list, so no platform shows an empty column for it.
    /// </summary>
    /// <param name="clock">The clock the modified colours are judged by. Null uses the local time.</param>
    /// <param name="formats">The formats of the columns. Null uses <see cref="FileListFormats.Default"/>.</param>
    public static IReadOnlyList<FileListColumn> ForThisSystem(Func<DateTime>? clock = null, FileListFormats? formats = null)
    {
        FileListFormats chosen = formats ?? FileListFormats.Default;
        var columns = new List<FileListColumn>(Standard(clock, chosen));
        if (OperatingSystem.IsLinux())
        {
            columns.Add(Permissions(chosen.Mode));
            columns.Add(Owner());
        }

        if (OperatingSystem.IsWindows())
        {
            columns.Add(Blocked());
        }

        return columns;
    }

    /// <summary>
    /// The permissions as ls shows them, coloured by group (see <see cref="ModeText"/>). The column is not sorted by. The text format is 13
    /// columns wide, and the numeric one 4 (the width of the header, and of the longest number).
    /// </summary>
    /// <param name="format">The format of the permissions.</param>
    public static FileListColumn Permissions(ModeFormat format = ModeFormat.Text)
    {
        int width = format == ModeFormat.Numeric ? 4 : 13;
        return new(
            "Mode",
            null,
            entry => ModeText.Text(entry.Details?.Permissions ?? string.Empty, format),
            RightAligned: false,
            MinWidth: width,
            MaxWidth: width,
            Foreground: null,
            NameWidthNeeded: 32,
            Menu: FileListColumnMenu.Mode,
            Parts: (entry, colors) => ModeText.Parts(entry.Details?.Permissions ?? string.Empty, format, entry.IsFolder, colors.NameOf(entry)));
    }

    /// <summary>The owner and group, as user:group. The column is not sorted by, and is 8 to 17 columns wide.</summary>
    public static FileListColumn Owner() => new(
        "Owner",
        null,
        entry => entry.Details?.Owner ?? string.Empty,
        RightAligned: false,
        MinWidth: 8,
        MaxWidth: 17,
        Foreground: null,
        NameWidthNeeded: 32);

    /// <summary>
    /// The word "blocked" for a file that was downloaded from the internet and is marked so. Shown only while some entry is blocked, and in the
    /// colour of a missing item. The column is not sorted by.
    /// </summary>
    public static FileListColumn Blocked() => new(
        "Blocked",
        null,
        entry => entry.Details?.IsBlocked == true ? "blocked" : string.Empty,
        RightAligned: false,
        MinWidth: 7,
        MaxWidth: 7,
        Foreground: (_, _) => PickerColors.Missing,
        NameWidthNeeded: 20,
        HideWhenEmpty: true);

    /// <summary>
    /// The size of a file, right aligned. Automatic shows the unit after the number and is as wide as its widest text up to 10 columns. A fixed
    /// unit is named in the header ("Size KB") and shows the number alone (see <see cref="ByteSize.Number"/>), as wide as the largest size can be.
    /// Folders and entries without a size show nothing.
    /// </summary>
    /// <param name="format">The unit of the sizes.</param>
    public static FileListColumn Size(SizeFormat format = SizeFormat.Automatic)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        bool automatic = format == SizeFormat.Automatic;
        return new(
            SizeTitle(format),
            FolderSortColumn.Size,
            entry => entry.IsFolder || entry.Size is not { } size
                ? string.Empty
                : automatic ? ByteSize.Format(size, culture) : ByteSize.Number(size, format, culture),
            RightAligned: true,
            MinWidth: 6,
            MaxWidth: automatic ? 10 : ByteSize.Number(long.MaxValue, format, culture).Length,
            Foreground: null,
            Menu: FileListColumnMenu.Size);
    }

    /// <summary>
    /// The modified time in a .NET format (see <see cref="ModifiedText"/>), in the current culture. A format that is not usable (see
    /// <see cref="ModifiedText.Problem"/>) gives the Automatic format, so a bad setting cannot break the list. Its width is the widest such time.
    /// Its colours say how recently the entry changed: the date runs take the age colour (see <see cref="AgeColor"/>), and the time runs have a colour
    /// of their own.
    /// </summary>
    /// <param name="clock">The clock the ages are judged by. Null uses the local time.</param>
    /// <param name="format">The .NET format string, or null for Automatic.</param>
    public static FileListColumn Modified(Func<DateTime>? clock = null, string? format = null)
    {
        Func<DateTime> now = clock ?? (() => DateTime.Now);
        CultureInfo culture = CultureInfo.CurrentCulture;
        string? usable = format is { } given && ModifiedText.Problem(given, culture) is null ? given : null;

        // The format is split once for the column, not once for each cell.
        IReadOnlyList<ModifiedRun> runs = ModifiedText.Split(ModifiedText.Pattern(usable, culture));
        int width = ModifiedText.Width(usable, culture);
        return new(
            "Modified",
            FolderSortColumn.Modified,
            entry => entry.Modified is { } modified ? ModifiedText.Format(modified, runs, culture) : string.Empty,
            RightAligned: false,
            MinWidth: width,
            MaxWidth: width,
            Foreground: null,
            Menu: FileListColumnMenu.Modified,
            Parts: (entry, colors) => ModifiedParts(entry, colors.Normal, now(), runs, culture));
    }

    /// <summary>The extension of a file, with its dot, or "&lt;Folder&gt;" for a folder. Coloured as the system colours its file type.</summary>
    public static FileListColumn Type() => new(
        "Type",
        FolderSortColumn.Type,
        entry => entry.IsFolder ? "<Folder>" : entry.Extension,
        RightAligned: false,
        MinWidth: 6,
        MaxWidth: 12,
        Foreground: (entry, _) => entry.IsFolder ? null : ColorProvider.GetColor(FileSystem.FileInfo.New(entry.FullPath)));

    /// <summary>The colour of a modified time given its age, or null (the normal foreground) when the entry is older than a month.</summary>
    internal static Color? AgeColor(DateTime? modified, Color normal, DateTime now)
    {
        if (modified is not { } time)
        {
            return null;
        }

        TimeSpan age = now - time;
        if (age <= TimeSpan.FromDays(Day))
        {
            return AppLook.RecentlyModified;
        }

        if (age <= TimeSpan.FromDays(Week))
        {
            return Mix(normal, AppLook.RecentlyModified, 2, 3);
        }

        if (age <= TimeSpan.FromDays(Month))
        {
            return Mix(normal, AppLook.RecentlyModified, 1, 3);
        }

        return null;
    }

    // The date runs in their age colour, the time runs in their own colour, and the literal text in the normal one. An entry without a time has no parts.
    private static IReadOnlyList<FileListPart> ModifiedParts(
        FolderEntry entry,
        Color normal,
        DateTime now,
        IReadOnlyList<ModifiedRun> runs,
        CultureInfo culture)
    {
        if (entry.Modified is not { } modified)
        {
            return [];
        }

        return
        [
            .. ModifiedText.Parts(modified, runs, culture).Select(part => new FileListPart(part.Text, part.Kind switch
            {
                ModifiedRunKind.Date => AgeColor(modified, normal, now),
                ModifiedRunKind.Time => TimeColor,
                _ => null,
            })),
        ];
    }

    private static string SizeTitle(SizeFormat format) => format switch
    {
        SizeFormat.Bytes => "Size B",
        SizeFormat.Kilobytes => "Size KB",
        SizeFormat.Megabytes => "Size MB",
        SizeFormat.Gigabytes => "Size GB",
        _ => "Size",
    };

    // The colour the given fraction of the way from one colour to another.
    private static Color Mix(Color from, Color to, int numerator, int denominator) => new(
        Channel(from.R, to.R, numerator, denominator),
        Channel(from.G, to.G, numerator, denominator),
        Channel(from.B, to.B, numerator, denominator));

    private static int Channel(int from, int to, int numerator, int denominator) =>
        (int)Math.Round(from + (to - from) * (double)numerator / denominator, MidpointRounding.AwayFromZero);
}
