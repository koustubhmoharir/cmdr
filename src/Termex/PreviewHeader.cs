using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>The pieces of the preview header's row as it is drawn: the directory part and the file name of the path, and the status.</summary>
/// <param name="Directory">The directory part, with its trailing separator, cut in the middle if it has to be. Empty when no path fits.</param>
/// <param name="Name">The file name, cut at its right end only when it does not fit alone. Empty when no path fits.</param>
/// <param name="Status">The status, at the right of the row, cut at its right end when it is wider than the row.</param>
internal sealed record PreviewHeaderLayout(string Directory, string Name, string Status);

/// <summary>
/// The row that takes the path row's place while a file's preview shows, or the name find names the cursor's row: the full path on the left, its
/// directory part in the bar's text colour and its name in the file colour (or the folder colour for a folder), bold, and the status at the right.
/// The row is drawn on the bar colours (<see cref="BarColors"/>), as the title bar is, and every cell of it is painted. It never takes the focus.
/// </summary>
/// <remarks>
/// The status keeps its room first. The path takes the rest of the row, less a gap of two columns: the directory is cut in the middle so that the
/// file name stays whole, and the name is cut at its right end only when it does not fit alone. Widths are in display columns, so a wide character
/// takes two.
/// </remarks>
internal sealed class PreviewHeader : View
{
    private const int Gap = 2;

    private static readonly Attribute TextAttribute = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute FileNameAttribute = new(PickerColors.Name(BarColors.Background), BarColors.Background, TextStyle.Bold);
    private static readonly Attribute FolderNameAttribute = new(PickerColors.FolderName(BarColors.Background), BarColors.Background, TextStyle.Bold);

    private string _path = string.Empty;
    private bool _isFolder;
    private string _status = string.Empty;

    /// <summary>Creates the header. It shows nothing until its path and status are set.</summary>
    public PreviewHeader()
    {
        CanFocus = false;
    }

    /// <summary>Sets the path, whether it is a folder, and the status. The row is drawn again only when one of them changed.</summary>
    /// <param name="path">The full path of the file or folder that the header names.</param>
    /// <param name="isFolder">Whether the path is a folder, whose name is drawn in the folder colour.</param>
    /// <param name="status">The status, as the status label shows it.</param>
    public void Set(string path, bool isFolder, string status)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(status);
        if (path == _path && isFolder == _isFolder && status == _status)
        {
            return;
        }

        _path = path;
        _isFolder = isFolder;
        _status = status;
        SetNeedsDraw();
    }

    /// <summary>
    /// The pieces of the row for a path and a status in a row of the given width. Pure, so that the cut can be tested without a view.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="status">The status, at the right of the row.</param>
    /// <param name="width">The columns of the row.</param>
    public static PreviewHeaderLayout Layout(string path, string status, int width)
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

        // The path is split after its last separator, so that the directory keeps its trailing separator.
        string shownPath = TextWidth.Clean(path);
        int separator = shownPath.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        string directory = shownPath[..(separator + 1)];
        string name = shownPath[(separator + 1)..];

        // A name that does not fit alone is the only part that is cut at its end: the directory is then not shown at all.
        int nameWidth = TextWidth.Columns(name);
        if (nameWidth > room)
        {
            return new PreviewHeaderLayout(string.Empty, TextWidth.Truncate(name, room), shownStatus);
        }

        return new PreviewHeaderLayout(FilePaths.CutMiddle(directory, room - nameWidth), name, shownStatus);
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        PreviewHeaderLayout pieces = Layout(_path, _status, width);
        int padding = width - TextWidth.Columns(pieces.Directory) - TextWidth.Columns(pieces.Name) - TextWidth.Columns(pieces.Status);

        // The padding fills the row between the path and the status, so that every cell is painted on the bar's background.
        Move(0, 0);
        SetAttribute(TextAttribute);
        AddStr(pieces.Directory);
        SetAttribute(_isFolder ? FolderNameAttribute : FileNameAttribute);
        AddStr(pieces.Name);
        SetAttribute(TextAttribute);
        AddStr(new string(' ', Math.Max(0, padding)) + pieces.Status);
        return true;
    }
}
