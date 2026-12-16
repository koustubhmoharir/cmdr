using System.Text;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.FileServices;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// The tree of the Recent files dialog: the rows of a <see cref="RecentLayout"/>, drawn in the picker's colours. A header or node row shows its glyph
/// and its name, and a grid row shows its files, each as its folder, its name and its extension in the colours the browser uses. The place under
/// the cursor is drawn on its own colour. The view keeps the scroll position and follows the cursor, but it does not move the cursor, collapse a
/// node or open a file: a click or a double click is reported to the dialog, which does those things.
/// </summary>
/// <remarks>
/// <para>
/// A pinned file or folder node has a marker before its name, in <see cref="PickerColors.Repo"/>. A missing file, and a missing pinned folder, is
/// drawn faint throughout.
/// </para>
/// <para>
/// The view can take the focus: the dialog gives it to the tree, whose keys the dialog handles (see <see cref="RecentFilesDialog"/>).
/// </para>
/// </remarks>
internal sealed class RecentFilesView : View
{
    // The rows a wheel notch scrolls.
    private const int WheelRows = 3;

    // The marker of a pinned file or folder, and the blank after it (see RecentLayout.PinMarker).
    private const string PinMark = "•";

    // The colour of an extension: the browser's Type colour of the file, which depends on the name and the extension only.
    private static readonly FileSystemColorProvider TypeColors = new();
    private static readonly System.IO.Abstractions.FileSystem FileSystem = new();

    private RecentLayout? _layout;
    private RecentCursor? _cursor;
    private int _top;

    // Whether the cursor's row is brought into view at the next draw. Set when the cursor moves; a wheel scroll leaves the view where it is.
    private bool _reveal;

    /// <summary>Creates the view. It shows nothing until it is given a layout (see <see cref="Show"/>).</summary>
    public RecentFilesView()
    {
        CanFocus = true;

        // Enter is Accept, which the dialog would take and close on without a result. The tree answers Accept itself, so the dialog's does not run.
        AddCommand(Command.Accept, () =>
        {
            Chosen?.Invoke();
            return true;
        });
    }

    /// <summary>Called on Enter, which the dialog answers: a file opens, or a folder is shown in the browser.</summary>
    public Action? Chosen { get; set; }

    /// <summary>
    /// Called on a left click on a place, with the place and whether the click was on the glyph of a header or node row. The dialog moves the cursor
    /// there, or toggles the node when the glyph was clicked.
    /// </summary>
    public Action<RecentCursor, bool>? Clicked { get; set; }

    /// <summary>Called on a double click on a file, which the dialog opens.</summary>
    public Action<RecentCursor>? Opened { get; set; }

    /// <summary>The index of the first row shown. For the tests.</summary>
    internal int Top => _top;

    /// <summary>Shows a layout, with the cursor on a place. The view scrolls so that the cursor's row is shown.</summary>
    /// <param name="layout">The layout.</param>
    /// <param name="cursor">The cursor's place, or null when there is none.</param>
    public void Show(RecentLayout layout, RecentCursor? cursor)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        _cursor = cursor;
        _reveal = cursor is not null;
        SetNeedsDraw();
    }

    /// <summary>Scrolls the rows by a number of rows, within the rows there are. Used by the wheel and the tests.</summary>
    /// <param name="rows">The rows to scroll: negative up, positive down.</param>
    public void Scroll(int rows)
    {
        _top = ClampTop(_top + rows);
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (_reveal)
        {
            RevealCursor(height);
        }

        Color name = PickerColors.Name(normal.Background, App?.Driver?.DefaultAttribute);
        Color folder = PickerColors.FolderName(normal.Background, App?.Driver?.DefaultAttribute);
        for (int y = 0; y < height; y++)
        {
            SetAttribute(normal);
            Move(0, y);
            AddStr(new string(' ', width));
            int row = _top + y;
            if (_layout is { } layout && row < layout.Rows.Count)
            {
                DrawRow(layout, row, y, normal, name, folder, width);
            }
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (_layout is null || mouse.Position is not { } point)
        {
            return base.OnMouseEvent(mouse);
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown))
        {
            Scroll(WheelRows);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            Scroll(-WheelRows);
            return true;
        }

        // A double click opens a file; the first click of it has already selected the file. A double click on a glyph does nothing more, so
        // that the node is toggled once.
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked))
        {
            if (PlaceAt(point) is { } place && _layout.FileAt(place.Cursor) is not null)
            {
                Opened?.Invoke(place.Cursor);
            }

            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            if (PlaceAt(point) is { } hit)
            {
                Clicked?.Invoke(hit.Cursor, hit.OnGlyph);
            }

            return true;
        }

        return base.OnMouseEvent(mouse);
    }

    // The place under a point of the view, and whether the point is on the glyph of a header or node row. Null on an empty part of a row.
    private (RecentCursor Cursor, bool OnGlyph)? PlaceAt(System.Drawing.Point point)
    {
        if (_layout is not { } layout)
        {
            return null;
        }

        int row = _top + point.Y;
        if (point.Y < 0 || row < 0 || row >= layout.Rows.Count)
        {
            return null;
        }

        RecentRow line = layout.Rows[row];
        if (line.Kind != RecentRowKind.Files)
        {
            // A header or node row: its glyph is the column of its indentation, and its name is the rest of the row.
            return (new RecentCursor(row, -1), point.X >= line.Indent && point.X < line.Indent + 2);
        }

        int cell = layout.CellAt(row, point.X);
        return cell < 0 ? null : (new RecentCursor(row, cell), false);
    }

    // Brings the cursor's row into view, once, after the cursor moved.
    private void RevealCursor(int height)
    {
        _reveal = false;
        if (_cursor is not { } cursor || height <= 0)
        {
            return;
        }

        if (cursor.Row < _top)
        {
            _top = cursor.Row;
        }
        else if (cursor.Row >= _top + height)
        {
            _top = cursor.Row - height + 1;
        }

        _top = ClampTop(_top);
    }

    // The first row shown that keeps the rows below the last one within the view, so that the view is never scrolled past its end.
    private int ClampTop(int top)
    {
        int rows = _layout?.Rows.Count ?? 0;
        return Math.Clamp(top, 0, Math.Max(0, rows - Math.Max(1, Viewport.Height)));
    }

    // Draws one row at a screen line: a header or node's glyph and name, or the files of a grid row, each in its column.
    private void DrawRow(RecentLayout layout, int row, int y, Attribute normal, Color name, Color folder, int width)
    {
        RecentRow line = layout.Rows[row];
        bool onRow = _cursor?.Row == row;
        if (line.Kind != RecentRowKind.Files)
        {
            bool selected = onRow;
            string glyph = line.Expanded ? "▾" : "▸";
            Put(line.Indent, y, glyph, new Attribute(normal.Foreground, normal.Background, TextStyle.None), width);
            if (line.Kind == RecentRowKind.Header)
            {
                Attribute header = selected
                    ? SelectionColors.OnOwnColor(normal.Foreground, TextStyle.Bold, dimmed: false)
                    : new Attribute(normal.Foreground, normal.Background, TextStyle.Bold);
                Put(line.Indent + 2, y, line.Node.Name, header, width);
            }
            else
            {
                // A pinned folder has its marker before the name; a missing one is faint, as a missing file is.
                TextStyle style = line.Node.Missing ? TextStyle.Faint : TextStyle.None;
                int nameColumn = line.Indent + 2;
                if (line.Node.Pinned)
                {
                    Put(nameColumn, y, PinMark, new Attribute(PickerColors.Repo, normal.Background, style), width);
                    nameColumn += RecentLayout.PinMarker;
                }

                Attribute node = selected
                    ? SelectionColors.OnOwnColor(folder, TextStyle.Bold, dimmed: line.Node.Missing)
                    : new Attribute(folder, normal.Background, style);
                Put(nameColumn, y, line.Node.Name + "/", node, width);
            }

            return;
        }

        for (int cell = 0; cell < line.Cells.Count; cell++)
        {
            bool selected = onRow && _cursor!.Value.Cell == cell;
            DrawFile(line.Cells[cell], y, selected, normal, name, folder, width);
        }
    }

    // Draws a file: a pinned file's marker, its directory in the folder colour, its name without the extension in the name colour (on its own colour
    // when selected), and its extension in the browser's colour for the file's type. A missing file is faint throughout.
    private void DrawFile(RecentCell cell, int y, bool selected, Attribute normal, Color name, Color folder, int width)
    {
        RecentFileItem file = cell.File;
        string extension = Path.GetExtension(file.FileName);
        string stem = file.FileName[..^extension.Length];
        Color type = TypeColors.GetColor(FileSystem.FileInfo.New(file.FullPath)) ?? name;
        TextStyle style = file.Missing ? TextStyle.Faint : TextStyle.None;

        if (file.Pinned)
        {
            Put(cell.Column, y, PinMark, new Attribute(PickerColors.Repo, normal.Background, style), width);
        }

        int x = cell.Text;
        x += Put(x, y, file.Directory, new Attribute(folder, normal.Background, style), width);
        Attribute stemStyle = selected
            ? SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: file.Missing)
            : new Attribute(name, normal.Background, style);
        x += Put(x, y, stem, stemStyle, width);
        Put(x, y, extension, new Attribute(type, normal.Background, style), width);
    }

    // Writes text at a column of a line, cut at the right edge. Returns the columns it took.
    private int Put(int x, int y, string text, Attribute attribute, int width)
    {
        string clipped = Clip(text, width - x);
        if (clipped.Length == 0)
        {
            return 0;
        }

        Move(x, y);
        SetAttribute(attribute);
        AddStr(clipped);
        return TextWidth.Columns(clipped);
    }

    // The longest prefix of the text that fits in the columns, cut at a grapheme boundary and without an ellipsis, as the lists cut their text.
    private static string Clip(string text, int columns)
    {
        if (columns <= 0)
        {
            return string.Empty;
        }

        var clipped = new StringBuilder();
        int used = 0;
        foreach ((int offset, int length, int width) in TextWidth.Graphemes(text))
        {
            if (used + width > columns)
            {
                break;
            }

            clipped.Append(text, offset, length);
            used += width;
        }

        return clipped.ToString();
    }
}
