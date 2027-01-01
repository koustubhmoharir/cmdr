using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>The pieces of the preview header's row as it is drawn: the directory part and the file name of the path, a link to it, and the status.</summary>
/// <param name="Directory">The directory part, with its trailing separator, cut in the middle if it has to be. Empty when no path fits.</param>
/// <param name="Name">The file name, cut at its right end only when it does not fit alone. Empty when no path fits.</param>
/// <param name="Status">The status, at the right of the row, cut at its right end when it is wider than the row.</param>
/// <param name="Link">The path of the link that leads to the path, cut as a path is, drawn after an arrow. Empty when there is none or it does not fit.</param>
internal sealed record PreviewHeaderLayout(string Directory, string Name, string Status, string Link = "");

/// <summary>
/// The row that takes the path row's place while a file's preview shows, or the name find names the cursor's row: the full path on the left, its
/// directory part in the bar's text colour and its name in the file colour (or the folder colour for a folder), bold, and the status at the right.
/// The row is drawn on the bar colours (<see cref="BarColors"/>), as the title bar is, and every cell of it is painted. It never takes the focus.
/// For a symbolic link the path is its target's, and the link follows it after an arrow, in the bar's text colour.
/// </summary>
/// <remarks>
/// The status keeps its room first. The path takes the rest of the row, less a gap of two columns: the directory is cut in the middle so that the
/// file name stays whole, and the name is cut at its right end only when it does not fit alone. Widths are in display columns, so a wide character
/// takes two. A link has the room that the status and the target leave, and is left out with its arrow when that is too little to show of it.
/// </remarks>
internal sealed class PreviewHeader : View
{
    private const int Gap = 2;

    // Between a link's target and the link, and the fewest columns worth showing of the link.
    private const string Arrow = " ← ";
    private const int MinLinkColumns = 8;

    private static readonly Attribute TextAttribute = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute FileNameAttribute = new(PickerColors.Name(BarColors.Background), BarColors.Background, TextStyle.Bold);
    private static readonly Attribute FolderNameAttribute = new(PickerColors.FolderName(BarColors.Background), BarColors.Background, TextStyle.Bold);

    private string _path = string.Empty;
    private bool _isFolder;
    private string? _link;
    private BrowserStatus _status = BrowserStatus.Plain(string.Empty);

    /// <summary>Creates the header. It shows nothing until its path and status are set.</summary>
    public PreviewHeader()
    {
        CanFocus = false;
    }

    /// <summary>Sets the path, whether it is a folder, and the status. The row is drawn again only when one of them changed.</summary>
    /// <param name="path">The full path of the file or folder that the header names.</param>
    /// <param name="isFolder">Whether the path is a folder, whose name is drawn in the folder colour.</param>
    /// <param name="status">The status, as text.</param>
    /// <param name="link">The full path of the link when <paramref name="path"/> is a link's target, else null.</param>
    public void Set(string path, bool isFolder, string status, string? link = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        Set(path, isFolder, BrowserStatus.Plain(status), link);
    }

    /// <summary>Sets the path, whether it is a folder, and the status of a browser pane, which is drawn in its pieces' colours.</summary>
    /// <param name="path">The full path of the file or folder that the header names.</param>
    /// <param name="isFolder">Whether the path is a folder, whose name is drawn in the folder colour.</param>
    /// <param name="status">The status, as the status label shows it.</param>
    /// <param name="link">The full path of the link when <paramref name="path"/> is a link's target, else null.</param>
    public void Set(string path, bool isFolder, BrowserStatus status, string? link = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(status);
        if (path == _path && isFolder == _isFolder && status == _status && link == _link)
        {
            return;
        }

        _path = path;
        _isFolder = isFolder;
        _status = status;
        _link = link;
        SetNeedsDraw();
    }

    /// <summary>The place of the status on the screen, at the right of the row, so that a click on it can be told from one on the path.</summary>
    internal System.Drawing.Rectangle StatusBounds
    {
        get
        {
            int width = Math.Max(0, Viewport.Width);
            int columns = TextWidth.Columns(Layout(_path, _status.Full, width, _link).Status);
            return new System.Drawing.Rectangle(ViewportToScreen(new System.Drawing.Point(width - columns, 0)), new System.Drawing.Size(columns, 1));
        }
    }

    /// <summary>
    /// The pieces of the row for a path and a status in a row of the given width. Pure, so that the cut can be tested without a view.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="status">The status, at the right of the row.</param>
    /// <param name="width">The columns of the row.</param>
    /// <param name="link">The full path of the link when <paramref name="path"/> is a link's target, else null.</param>
    public static PreviewHeaderLayout Layout(string path, string status, int width, string? link = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(status);
        if (width <= 0)
        {
            return new PreviewHeaderLayout(string.Empty, string.Empty, string.Empty);
        }

        // The status is cut first, so that it stays on the row, and the path has what is left after its gap.
        string shownStatus = TextWidth.Truncate(status, width);
        int statusWidth = TextWidth.Columns(shownStatus);
        int room = width - statusWidth - (statusWidth > 0 ? Gap : 0);
        if (room <= 0)
        {
            return new PreviewHeaderLayout(string.Empty, string.Empty, shownStatus);
        }

        var (directory, name) = FilePaths.FitPath(path, room);
        string shownLink = string.Empty;
        if (link is not null)
        {
            int left = room - TextWidth.Columns(directory) - TextWidth.Columns(name) - TextWidth.Columns(Arrow);
            if (left >= Math.Min(MinLinkColumns, TextWidth.Columns(TextWidth.Clean(link))))
            {
                var (linkDirectory, linkName) = FilePaths.FitPath(link, left);
                shownLink = linkDirectory + linkName;
            }
        }

        return new PreviewHeaderLayout(directory, name, shownStatus, shownLink);
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        PreviewHeaderLayout pieces = Layout(_path, _status.Full, width, _link);
        string link = pieces.Link.Length > 0 ? Arrow + pieces.Link : string.Empty;
        int padding = width - TextWidth.Columns(pieces.Directory) - TextWidth.Columns(pieces.Name) - TextWidth.Columns(link)
            - TextWidth.Columns(pieces.Status);

        // The padding fills the row between the path and the status, so that every cell is painted on the bar's background.
        Move(0, 0);
        SetAttribute(TextAttribute);
        AddStr(pieces.Directory);
        SetAttribute(_isFolder ? FolderNameAttribute : FileNameAttribute);
        AddStr(pieces.Name);
        SetAttribute(TextAttribute);
        AddStr(link + new string(' ', Math.Max(0, padding)));
        _status.Draw(this, pieces.Status, TextAttribute, App?.Driver?.DefaultAttribute);
        return true;
    }
}
