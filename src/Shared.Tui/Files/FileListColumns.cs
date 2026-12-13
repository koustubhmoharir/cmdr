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
    private const int Year = 365;

    // The colour of the time of day in the Modified column, apart from the date's age colour.
    private static readonly Color TimeColor = new(0x6F, 0xB3, 0xB8);

    // The colour of the date by its age: from orange for the last day, through yellow, to grey for the older ones. Each step is clearly apart from the
    // next on a dark background, and the pale yellow is apart from the name colour (see PickerColors.Name).
    private static readonly Color AgeDay = new(0xFF, 0x9A, 0x3C);
    private static readonly Color AgeWeek = new(0xFF, 0xC9, 0x4D);
    private static readonly Color AgeMonth = new(0xF2, 0xE2, 0x7A);
    private static readonly Color AgeYear = new(0xB5, 0xAE, 0x8A);
    private static readonly Color AgeOlder = new(0x7D, 0x80, 0x87);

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

    /// <summary>
    /// The owner and group, as user:group, the user and the group coloured by their standing (see <see cref="OwnerColors"/>). The column is not
    /// sorted by, and is 8 to 17 columns wide.
    /// </summary>
    public static FileListColumn Owner() => new(
        "Owner",
        null,
        entry => entry.Details?.Owner ?? string.Empty,
        RightAligned: false,
        MinWidth: 8,
        MaxWidth: 17,
        Foreground: null,
        NameWidthNeeded: 32,
        Parts: (entry, _) => OwnerParts(entry.Details));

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
    /// The size of a file, right aligned, coloured by its magnitude (see <see cref="SizeColors"/>). Automatic shows the unit after the number and is
    /// as wide as its widest text up to 10 columns. A fixed unit is named in the header ("Size KB") and shows the number alone (see
    /// <see cref="ByteSize.Number"/>), as wide as the largest size can be. Folders and entries without a size show nothing.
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
                : automatic ? AutomaticSize(size, culture) : ByteSize.Number(size, format, culture),
            RightAligned: true,
            MinWidth: 6,
            MaxWidth: automatic ? 10 : ByteSize.Number(long.MaxValue, format, culture).Length,
            Foreground: (entry, _) => entry.IsFolder || entry.Size is not { } size ? null : SizeColors.Of(size),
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
            Parts: (entry, _) => ModifiedParts(entry, now(), runs, culture));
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

    /// <summary>
    /// The colour of a modified time by its age: the last 24 hours, the last 7 days, the last 30 days, the last 365 days, and older. A time in the
    /// future counts as the last 24 hours. Null when there is no time.
    /// </summary>
    internal static Color? AgeColor(DateTime? modified, DateTime now)
    {
        if (modified is not { } time)
        {
            return null;
        }

        TimeSpan age = now - time;
        if (age <= TimeSpan.FromDays(Day))
        {
            return AgeDay;
        }

        if (age <= TimeSpan.FromDays(Week))
        {
            return AgeWeek;
        }

        if (age <= TimeSpan.FromDays(Month))
        {
            return AgeMonth;
        }

        return age <= TimeSpan.FromDays(Year) ? AgeYear : AgeOlder;
    }

    // The date runs in their age colour, and they keep their weight on the cursor's row, where a bold colour would look brighter. The time runs
    // are in their own colour, and the literal text in the normal one. An entry without a time has no parts.
    private static IReadOnlyList<FileListPart> ModifiedParts(
        FolderEntry entry,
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
            .. ModifiedText.Parts(modified, runs, culture).Select(part => part.Kind switch
            {
                ModifiedRunKind.Date => new FileListPart(part.Text, AgeColor(modified, now), KeepsWeight: true),
                ModifiedRunKind.Time => new FileListPart(part.Text, TimeColor),
                _ => new FileListPart(part.Text, null),
            }),
        ];
    }

    // The user and the group are coloured by their standing, and the colon between them is the normal foreground. The user's name cannot hold a
    // colon, so the first colon divides them, and the parts join to the text. An owner with no colon is a single part, coloured as the user.
    private static IReadOnlyList<FileListPart> OwnerParts(FileDetails? details)
    {
        if (details?.Owner is not { Length: > 0 } owner)
        {
            return [];
        }

        int colon = owner.IndexOf(':');
        if (colon < 0)
        {
            return [new FileListPart(owner, OwnerColors.Of(details.UserStanding))];
        }

        return
        [
            new FileListPart(owner[..colon], OwnerColors.Of(details.UserStanding)),
            new FileListPart(":", null),
            new FileListPart(owner[(colon + 1)..], OwnerColors.Of(details.GroupStanding)),
        ];
    }

    // A whole number of bytes has a blank after its unit, so that its digits end where the digits of the other units end: "2 B " lines up with
    // "3.2 GB" and "1.5 KB".
    private static string AutomaticSize(long size, CultureInfo culture) =>
        ByteSize.Magnitude(size) == SizeFormat.Bytes ? ByteSize.Format(size, culture) + " " : ByteSize.Format(size, culture);

    private static string SizeTitle(SizeFormat format) => format switch
    {
        SizeFormat.Bytes => "Size B",
        SizeFormat.Kilobytes => "Size KB",
        SizeFormat.Megabytes => "Size MB",
        SizeFormat.Gigabytes => "Size GB",
        _ => "Size",
    };

}
