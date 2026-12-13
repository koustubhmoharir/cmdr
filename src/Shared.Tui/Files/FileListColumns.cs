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

    private static readonly FileSystemColorProvider ColorProvider = new();
    private static readonly System.IO.Abstractions.FileSystem FileSystem = new();

    /// <summary>The standard columns, in order: Size, Modified, Type.</summary>
    /// <param name="clock">The clock the modified colours are judged by. Null uses the local time.</param>
    public static IReadOnlyList<FileListColumn> Standard(Func<DateTime>? clock = null) => [Size(), Modified(clock), Type()];

    /// <summary>
    /// The standard columns, then the details this system has: the permissions and the owner on Linux, the blocked flag on Windows. A column
    /// the system has no detail for is not in the list, so no platform shows an empty column for it.
    /// </summary>
    /// <param name="clock">The clock the modified colours are judged by. Null uses the local time.</param>
    public static IReadOnlyList<FileListColumn> ForThisSystem(Func<DateTime>? clock = null)
    {
        var columns = new List<FileListColumn>(Standard(clock));
        if (OperatingSystem.IsLinux())
        {
            columns.Add(Permissions());
            columns.Add(Owner());
        }

        if (OperatingSystem.IsWindows())
        {
            columns.Add(Blocked());
        }

        return columns;
    }

    /// <summary>The permissions as ls shows them, ten characters. The column is not sorted by, and is 10 columns wide.</summary>
    public static FileListColumn Permissions() => new(
        "Mode",
        null,
        entry => entry.Details?.Permissions ?? string.Empty,
        RightAligned: false,
        MinWidth: 10,
        MaxWidth: 10,
        Foreground: null,
        NameWidthNeeded: 32);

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

    /// <summary>The size of a file, right aligned in the user's grouping. Folders and entries without a size show nothing.</summary>
    public static FileListColumn Size() => new(
        "Size",
        FolderSortColumn.Size,
        entry => entry.IsFolder || entry.Size is not { } size ? string.Empty : ByteSize.Format(size, CultureInfo.CurrentCulture),
        RightAligned: true,
        MinWidth: 6,
        MaxWidth: 10,
        Foreground: null);

    /// <summary>
    /// The modified time in the user's short date and time format ("g"). Its width is the widest such time in the current culture (see
    /// <see cref="OpenFileDialog"/>). Its colour says how recently the entry changed: the last day in <see cref="AppLook.RecentlyModified"/>, the
    /// last week two thirds of the way from the normal foreground to it, the last month a third of the way, and older times normal. A time in the
    /// future counts as recent.
    /// </summary>
    /// <param name="clock">The clock the ages are judged by. Null uses the local time.</param>
    public static FileListColumn Modified(Func<DateTime>? clock = null)
    {
        Func<DateTime> now = clock ?? (() => DateTime.Now);
        int width = OpenFileDialog.ModifiedColumnWidth(CultureInfo.CurrentCulture);
        return new(
            "Modified",
            FolderSortColumn.Modified,
            entry => entry.Modified is { } modified ? modified.ToString("g", CultureInfo.CurrentCulture) : string.Empty,
            RightAligned: false,
            MinWidth: width,
            MaxWidth: width,
            Foreground: (entry, normal) => AgeColor(entry.Modified, normal, now()));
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

    // The colour the given fraction of the way from one colour to another.
    private static Color Mix(Color from, Color to, int numerator, int denominator) => new(
        Channel(from.R, to.R, numerator, denominator),
        Channel(from.G, to.G, numerator, denominator),
        Channel(from.B, to.B, numerator, denominator));

    private static int Channel(int from, int to, int numerator, int denominator) =>
        (int)Math.Round(from + (to - from) * (double)numerator / denominator, MidpointRounding.AwayFromZero);
}
