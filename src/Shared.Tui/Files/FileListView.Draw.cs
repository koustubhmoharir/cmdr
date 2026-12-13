using Shared.Core;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Files;

/// <summary>
/// The drawing of <see cref="FileListView"/>: the header on the first row, and the rows below it, in a view of their own so that the scroll bar
/// is the rows' and the header is not scrolled.
/// </summary>
/// <remarks>
/// A row's gutter is two columns: ">" on the cursor's row and "*" on a marked row. Odd rows take <see cref="RowStripe"/>, and the cursor's row
/// is bold. A name is in <see cref="PickerColors.Repo"/> with its icon in front. On the cursor's row, when the list
/// has the focus, and on a marked row, the name is a block of its own colour (see <see cref="SelectionColors.OnOwnColor"/>); the marked row's block
/// is dimmed unless it is the focused cursor's. The columns are separated by a dim bar, which takes the place of the blank column between them.
/// </remarks>
public sealed partial class FileListView
{
    // The colour of the separators between columns, and of the bar that stands for the blank column.
    private static readonly Color SeparatorColor = new(0x80, 0x80, 0x80);

    // The bar drawn in the blank column between two columns.
    private const string Bar = "│";

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width <= 0 || Viewport.Height <= 0)
        {
            return true;
        }

        var header = new Attribute(AppLook.ColumnHeader(AppLook.HeaderBackground), AppLook.HeaderBackground, TextStyle.Bold);
        var separator = new Attribute(SeparatorColor, AppLook.HeaderBackground);
        Move(0, 0);
        SetAttribute(header);
        AddStr(new string(' ', width));

        // The columns are laid out across the rows' width, which is one column less when the scroll bar shows.
        FileListLayout.Result layout = LayoutFor(_rows.Viewport.Width);
        string nameTitle = "  Name" + SortMark(FolderSortColumn.Name);
        Move(0, 0);
        AddStr(TextWidth.Fit(FileListText.Printable(nameTitle), layout.NameWidth));
        foreach (FileListLayout.Shown shown in layout.Columns)
        {
            FileListColumn column = _columns[shown.Index];
            Move(shown.X - 1, 0);
            SetAttribute(separator);
            AddStr(Bar);
            SetAttribute(header);
            string title = FileListText.Printable(column.Title + (column.Sort is { } sort ? SortMark(sort) : string.Empty));
            Move(shown.X, 0);
            AddStr(column.RightAligned ? TextWidth.FitRight(title, shown.Width) : TextWidth.Fit(title, shown.Width));
        }

        return true;
    }

    // The arrow after a sort column's title, or nothing when the list is not sorted by it. The width of the arrow is reserved for every sortable
    // column, so the layout does not change with the sort.
    private string SortMark(FolderSortColumn column) =>
        column != _sortColumn ? string.Empty : _sortAscending ? " ▲" : " ▼";

    // The text shown in the rows when there are no rows: a folder's error, a load or a search in progress, or that nothing matched.
    private (string Text, bool IsError)? RowsMessage()
    {
        if (_entries.Length > 0 || (Folder.Length == 0 && Error is null))
        {
            return null;
        }

        if (Error is { } error)
        {
            return (error, true);
        }

        if (IsLoading)
        {
            return ("Reading…", false);
        }

        if (IsSearching)
        {
            return _searchRunning ? ("Searching…", false) : ("No matches.", false);
        }

        return _raw.Count == 0 ? ("This folder is empty.", false) : ("No matches.", false);
    }

    /// <summary>
    /// The rows below the header. The view scrolls and draws the rows and the message line; the header is the list's own row.
    /// </summary>
    private sealed class RowsView : View
    {
        private readonly FileListView _owner;
        private int _height;

        public RowsView(FileListView owner)
        {
            _owner = owner;
            CanFocus = false;
        }

        /// <summary>Keeps the cursor's row on the screen when the list gets another height, also the first one, which comes after a folder may have been shown.</summary>
        protected override void OnViewportChanged(DrawEventArgs e)
        {
            base.OnViewportChanged(e);
            if (Viewport.Height == _height)
            {
                return;
            }

            _height = Viewport.Height;
            _owner.EnsureCursorVisible();
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            FileListView list = _owner;
            int width = Viewport.Width;
            int height = Viewport.Height;
            if (width <= 0 || height <= 0)
            {
                return true;
            }

            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            Attribute? defaults = App?.Driver?.DefaultAttribute;
            Color background = normal.Background;
            Color foreground = normal.Foreground.A != 0
                ? normal.Foreground
                : defaults is { Foreground.A: not 0 } known ? known.Foreground : new Color(0xD0, 0xD0, 0xD0);
            Attribute plain = normal;
            Color stripe = RowStripe.For(normal, defaults);

            if (list._entries.Length == 0)
            {
                for (int y = 0; y < height; y++)
                {
                    Move(0, y);
                    SetAttribute(plain);
                    AddStr(new string(' ', width));
                }

                if (list.RowsMessage() is { } message)
                {
                    Move(2, 0);
                    SetAttribute(message.IsError ? new Attribute(PickerColors.Missing, background) : plain);
                    AddStr(TextWidth.Fit(FileListText.Printable(message.Text), Math.Max(0, width - 2)));
                }

                return true;
            }

            FileListLayout.Result layout = list.LayoutFor(width);
            int top = Viewport.Y;
            for (int y = 0; y < height; y++)
            {
                int row = top + y;
                if (row >= list._entries.Length)
                {
                    Move(0, y);
                    SetAttribute(plain);
                    AddStr(new string(' ', width));
                    continue;
                }

                DrawRow(list, row, y, width, layout, new RowColors(normal.Foreground, foreground, background, stripe));
            }

            return true;
        }

        private void DrawRow(FileListView list, int row, int y, int width, FileListLayout.Result layout, RowColors colors)
        {
            FolderEntry entry = list._entries[row];
            bool isCursor = row == list._cursor;
            bool marked = list._marks.Contains(entry.FullPath);
            bool focused = list.HasFocus;

            Color band = row % 2 == 1 ? colors.Stripe : colors.Background;
            TextStyle rowStyle = isCursor ? TextStyle.Bold : TextStyle.None;
            var bandAttribute = new Attribute(colors.Foreground, band, rowStyle);
            Move(0, y);
            SetAttribute(bandAttribute);
            AddStr(new string(' ', width));

            // The gutter: the cursor's mark and the marked row's mark.
            Move(0, y);
            AddStr(isCursor ? ">" : " ");
            Move(1, y);
            AddStr(marked ? "*" : " ");

            int nameWidth = Math.Max(0, layout.NameWidth - 2);
            if (nameWidth > 0)
            {
                string icon = list._icons.GetIconWithOptionalSpace(entry.IsFolder
                    ? Files.DirectoryInfo.New(entry.FullPath)
                    : Files.FileInfo.New(entry.FullPath));
                string label = TextWidth.Truncate(FileListText.Printable(icon + list.NameText(entry)), nameWidth);
                Move(2, y);
                SetAttribute(NameAttribute(isCursor, marked, focused, band, rowStyle));
                AddStr(label);
                SetAttribute(bandAttribute);
                AddStr(new string(' ', Math.Max(0, nameWidth - TextWidth.Columns(label))));
            }

            var separator = new Attribute(SeparatorColor, band);
            foreach (FileListLayout.Shown shown in layout.Columns)
            {
                FileListColumn column = list._columns[shown.Index];
                Move(shown.X - 1, y);
                SetAttribute(separator);
                AddStr(Bar);

                Color? colour = column.Foreground?.Invoke(entry, colors.Resolved);
                string text = FileListText.Printable(column.Text(entry));
                string cell = column.RightAligned ? TextWidth.FitRight(text, shown.Width) : TextWidth.Fit(text, shown.Width);
                Move(shown.X, y);
                SetAttribute(new Attribute(colour ?? colors.Foreground, band, rowStyle));
                AddStr(cell);
            }
        }

        // The look of a name: a block of the repository colour for the focused cursor's row and for a marked row (dimmed unless it is the focused
        // cursor's), and the plain colour on the row's band otherwise.
        private static Attribute NameAttribute(bool isCursor, bool marked, bool focused, Color band, TextStyle rowStyle)
        {
            bool focusedCursor = isCursor && focused;
            if (focusedCursor || marked)
            {
                return SelectionColors.OnOwnColor(PickerColors.Repo, TextStyle.Bold, dimmed: !focusedCursor);
            }

            return new Attribute(PickerColors.Repo, band, rowStyle);
        }

        // Foreground is the list's own, which may be the terminal's default; Resolved is the real colour it stands for, to mix other colours from.
        private readonly record struct RowColors(Color Foreground, Color Resolved, Color Background, Color Stripe);
    }
}
