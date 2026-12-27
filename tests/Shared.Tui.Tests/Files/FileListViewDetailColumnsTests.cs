using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;

namespace Shared.Tui.Tests.Files;

/// <summary>
/// The details columns drawn in a list: which of them show at 120, 80, 40 and 20 columns, and that the blocked column is shown only while an
/// entry is blocked. The columns are given explicitly, so the tests do not depend on the platform they run on. The name's width is the bar
/// position: the name region at 120 columns is 56 wide, which is the width left after every column, and each narrower width drops columns
/// from the last until the name has what the last shown column needs.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FileListViewDetailColumnsTests
{
    private static readonly DateTime Modified = new(2026, 12, 12, 10, 30, 0);

    // The rows of the list after the header, in order: the folder first, then the two files by name.
    private const int DownloadRow = 2;

    private static FileDetails DetailsOf(FolderEntry entry, bool downloadBlocked) => entry.Name switch
    {
        "download.zip" => new FileDetails("-rw-r--r--", "alice:staff", downloadBlocked),
        "notes.txt" => new FileDetails("-rwxr-x---", "bob:dev", false),
        _ => new FileDetails("drwxr-xr-x", "alice:staff", null),
    };

    // Draws the list at a width, once the details are read, and returns the screens. The last screen is the one checked.
    private static TerminalScreen Draw(int width, bool downloadBlocked)
    {
        using var temp = new TempFolder();
        temp.AddFile("download.zip", 2048, Modified);
        temp.AddFile("notes.txt", 12, Modified);
        temp.AddFolder("docs");
        var clock = new TestClock(new DateTime(2026, 12, 13, 12, 0, 0));
        var queue = new UiQueue();
        // The application is started first: it sets the culture, and the Modified column takes the culture when it is built.
        using IApplication app = Host.Start(width, 12);
        IReadOnlyList<FileListColumn> columns =
            [.. FileListColumns.Standard(() => clock.Now), FileListColumns.Permissions(), FileListColumns.Owner(), FileListColumns.Blocked()];
        FileListView view = Make.View(app, post: queue.Post, columns: columns, clock: clock, details: entry => DetailsOf(entry, downloadBlocked));

        List<TerminalScreen> screens = Host.Run(
            app,
            width,
            12,
            [view],
            () => view.Open(temp.Root),
            () => queue.DrainUntil(() => view.Entries.All(entry => entry.Details is not null)));
        return screens[^1];
    }

    // The columns of a row, from the Size column's separator in the header on, with the blank right of the columns left out. The name's region is only
    // as wide as its names need, so the columns are found by their place in the header, not by a fixed x.
    private static string ColumnsOf(TerminalScreen screen, int row)
    {
        int at = screen.Text(0).IndexOf("│  Size", StringComparison.Ordinal);
        return screen.Text(row).Substring(at).TrimEnd();
    }

    [Fact]
    public void At_120_columns_every_details_column_is_shown_after_the_name()
    {
        TerminalScreen screen = Draw(120, downloadBlocked: true);

        Assert.Equal("│  Size│Modified        │Mode         │Owner      │Blocked", ColumnsOf(screen, 0));
        Assert.Equal("│2.0 KB│2026-12-12 10:30│- rw- r-- r--│alice:staff│blocked", ColumnsOf(screen, DownloadRow));
    }

    [Fact]
    public void At_80_columns_every_details_column_still_fits_beside_a_name_of_its_own_room()
    {
        // Without the type column the details fit at 80 columns as well, and the name keeps the room it needs.
        TerminalScreen screen = Draw(80, downloadBlocked: true);

        Assert.Equal("│  Size│Modified        │Mode         │Owner      │Blocked", ColumnsOf(screen, 0));
        Assert.Equal("│2.0 KB│2026-12-12 10:30│- rw- r-- r--│alice:staff│blocked", ColumnsOf(screen, DownloadRow));
    }

    [Fact]
    public void At_40_columns_only_the_size_column_is_kept_after_the_name()
    {
        TerminalScreen screen = Draw(40, downloadBlocked: true);

        Assert.Equal("│  Size", ColumnsOf(screen, 0));
        Assert.Equal("│2.0 KB", ColumnsOf(screen, DownloadRow));
    }

    [Fact]
    public void At_20_columns_the_name_alone_is_drawn_and_nothing_throws()
    {
        TerminalScreen screen = Draw(20, downloadBlocked: true);

        Assert.Equal("  Name ▲", screen.Text(0));
        Assert.Equal("  download.zip", screen.Text(DownloadRow));
    }

    [Fact]
    public void The_blocked_column_is_not_shown_while_no_entry_is_blocked_and_the_owner_takes_its_place()
    {
        TerminalScreen screen = Draw(120, downloadBlocked: false);

        Assert.Equal("│  Size│Modified        │Mode         │Owner", ColumnsOf(screen, 0));
        Assert.DoesNotContain("Blocked", screen.Text(0));
    }
}
