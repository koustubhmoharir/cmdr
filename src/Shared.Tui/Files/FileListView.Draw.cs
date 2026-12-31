using System.Globalization;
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
/// A row's gutter is two columns: the arrow on the cursor's row, solid while the list has the focus, and "*" on a marked row. Odd rows take
/// <see cref="RowStripe"/>, and the cursor's row is bold on a band of its own (see <see cref="ListRowStyle"/>). A name is in <see cref="PickerColors.Name"/>, or a folder's in <see cref="PickerColors.FolderName"/>, with its icon in front when there are icons.
/// A file's extension is in the colour of its category (see <see cref="FileCategoryColors"/>). A link's name is underlined, and a broken link's is in
/// <see cref="PickerColors.Missing"/>. On a pinned row and on a marked
/// row, the name is a block of its own colour (see <see cref="SelectionColors.OnOwnColor"/>), and so is an extension in its category's colour; the
/// marked row's block is dimmed unless the row is pinned. A row is pinned when the owner gives it as pinned (see <see cref="GivenRow.Pinned"/>), or
/// when <see cref="IsPinned"/> says so of its entry. The columns are separated by a dim bar, which takes the place of the blank column
/// between them. The name region is fitted before a frame is drawn (see <c>FitName</c>), never while drawing.
/// </remarks>
public sealed partial class FileListView
{
    // The colour of the separators between columns, and of the bar that stands for the blank column.
    private static readonly Color SeparatorColor = new(0x80, 0x80, 0x80);

    // The bar drawn in the blank column between two columns.
    private const string Bar = "│";

    // The columns the gutter takes before the name: the cursor's mark and the marked row's mark.
    private const int NameGutter = 2;

    /// <summary>
    /// Whether the entry of a full path is pinned, or null when the list has no pins. It is asked as the rows are drawn, of every row with an entry that
    /// is not a header, so the owner draws the list again when its pins change.
    /// </summary>
    public Func<string, bool>? IsPinned { get; set; }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width <= 0 || Viewport.Height <= 0 || RowsTop == 0)
        {
            // A content search has no header: its rows take the header's row (see RowsTop).
            return true;
        }

        var header = new Attribute(AppLook.ColumnHeader(AppLook.HeaderBackground), AppLook.HeaderBackground, TextStyle.Bold);
        var separator = new Attribute(SeparatorColor, AppLook.HeaderBackground);
        Move(0, 0);
        SetAttribute(header);
        AddStr(new string(' ', width));

        // The columns are laid out across the rows' width, which is one column less when the scroll bar shows.
        FileListLayout.Result layout = LayoutFor(_rows.Viewport.Width);
        Move(0, 0);
        AddStr(TextWidth.Fit(FileListText.Printable(NameTitle), layout.NameWidth));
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

    // The arrow after a sort column's title, or nothing when the list is not sorted by it. A name find is not sorted, so it shows no arrow. The width of the
    // arrow is reserved for every sortable column, so the layout does not change with the sort.
    private string SortMark(FolderSortColumn column) =>
        IsNameFind || column != _sortColumn ? string.Empty : _sortAscending ? " ▲" : " ▼";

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

        // An empty find runs no search, so the text the owner gives for it is what shows when it has no rows.
        if (IsEmptyFind && _given is { } given)
        {
            return (given.EmptyText, false);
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

        /// <summary>
        /// Keeps the cursor's row on the screen when the list gets another height, also the first one, which comes after a folder may have been shown.
        /// Then fits the name region to the rows now visible, before the next frame is drawn.
        /// </summary>
        protected override void OnViewportChanged(DrawEventArgs e)
        {
            base.OnViewportChanged(e);
            if (Viewport.Height != _height)
            {
                _height = Viewport.Height;
                _owner.EnsureCursorVisible();
            }

            _owner.FitName();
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
            Color cursorBand = ListRowStyle.CursorBand(normal, defaults);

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
            var colors = new RowColors(
                normal.Foreground,
                background,
                stripe,
                cursorBand,
                new FileListColors(
                    foreground,
                    PickerColors.Name(background, defaults),
                    PickerColors.FolderName(background, defaults),
                    PickerColors.Match(background, defaults)),
                defaults);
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

                DrawRow(list, row, y, width, layout, colors);
            }

            return true;
        }

        private void DrawRow(FileListView list, int row, int y, int width, FileListLayout.Result layout, RowColors colors)
        {
            FindRow found = list._shown[row];
            FolderEntry? entry = found.Entry;
            bool isCursor = row == list._cursor;
            bool marked = list.IsMarked(found);

            Color band = isCursor ? colors.CursorBand : ListRowStyle.Band(row, colors.Background, colors.Stripe);
            TextStyle rowStyle = ListRowStyle.Weight(isCursor);
            var bandAttribute = new Attribute(colors.Foreground, band, rowStyle);
            Move(0, y);
            SetAttribute(bandAttribute);
            AddStr(new string(' ', width));

            // The gutter: the cursor's mark and the marked row's mark.
            Move(0, y);
            if (isCursor) SetAttribute(ListRowStyle.Arrow(band));
            AddStr(ListRowStyle.Gutter(isCursor, list.HasFocus));
            SetAttribute(bandAttribute);
            Move(1, y);
            AddStr(marked ? "*" : " ");

            if (found.Line is { } line)
            {
                DrawLine(list, found, line, y, width, colors.Cells, marked, band, rowStyle, bandAttribute);
                return;
            }

            // A faint row, such as a missing file, has its name and its cells faint.
            TextStyle faint = found.Faint ? TextStyle.Faint : TextStyle.None;
            int nameWidth = Math.Max(0, layout.NameWidth - NameGutter);
            if (nameWidth > 0)
            {
                Move(NameGutter, y);
                NameLine nameLine = list.NameLineOf(row, nameWidth);

                // The extension's colour is the row's, found once here and not for each of its characters.
                Color? extension = FileCategoryColors.Of(nameLine.Category, colors.Background, colors.TerminalDefaults);
                bool pinned = found.Pinned || (entry is not null && !found.IsHeader && list.IsPinned?.Invoke(entry.FullPath) == true);
                int drawn = DrawName(nameLine, nameWidth, colors.Cells, extension, pinned, marked, band, rowStyle, bandAttribute, faint);
                SetAttribute(bandAttribute);
                AddStr(new string(' ', Math.Max(0, nameWidth - drawn)));
            }

            var separator = new Attribute(SeparatorColor, band);
            foreach (FileListLayout.Shown shown in layout.Columns)
            {
                FileListColumn column = list._columns[shown.Index];
                Move(shown.X - 1, y);
                SetAttribute(separator);
                AddStr(Bar);

                // A header with no folder has no entry, so its cells are blank.
                Move(shown.X, y);
                var pieces = entry is null
                    ? new List<(string Text, Color Colour, bool KeepsWeight)>()
                    : CellPieces(column.PartsOf(entry, colors.Cells), colors.Foreground, shown.Width, column.RightAligned);
                foreach ((string text, Color colour, bool keepsWeight) in pieces)
                {
                    SetAttribute(new Attribute(colour, band, (keepsWeight ? TextStyle.None : rowStyle) | faint));
                    AddStr(text);
                }
            }
        }

        // Draws a name in at most the width, cut as TextWidth.Truncate cuts text. Runs of characters with the same tone, match and place in or outside a
        // link's part are drawn together, each with its look (see NameLook), and with the faint style of the row. The ellipsis of a cut name has the look
        // of the first character it stands for. It returns the columns drawn, which the caller pads to the width.
        private int DrawName(
            NameLine line,
            int width,
            FileListColors cells,
            Color? extension,
            bool pinned,
            bool marked,
            Color band,
            TextStyle rowStyle,
            Attribute bandAttribute,
            TextStyle faint)
        {
            string label = TextWidth.Truncate(line.Text, width);
            bool cut = TextWidth.Columns(line.Text) > width;
            int kept = cut ? label.Length - 1 : line.Text.Length;
            bool InLink(int at) => at >= line.LinkPart.Start && at < line.LinkPart.End;
            Attribute Look(int at, bool matched)
            {
                bool link = InLink(at);
                Attribute look = NameLook(
                    line.Tones[at], matched, cells, extension, pinned, marked, band, rowStyle, bandAttribute, broken: link && line.Broken);
                return WithStyle(look, link ? faint | TextStyle.Underline : faint);
            }

            int index = 0;
            while (index < kept)
            {
                int end = index + 1;
                while (end < kept && line.Tones[end] == line.Tones[index] && line.Matched[end] == line.Matched[index] && InLink(end) == InLink(index))
                {
                    end++;
                }

                SetAttribute(Look(index, line.Matched[index]));
                AddStr(line.Text.Substring(index, end - index));
                index = end;
            }

            if (cut)
            {
                SetAttribute(Look(kept, matched: false));
                AddStr(label[kept..]);
            }

            return TextWidth.Columns(label);
        }

        // The look with more styles added, such as the faint style of a row. The look is unchanged when there is none to add.
        private static Attribute WithStyle(Attribute look, TextStyle style) =>
            style == TextStyle.None ? look : new Attribute(look.Foreground, look.Background, look.Style | style);

        // A line row of a content search: its line number in the dim colour, right-aligned in the width of the widest number shown, then one space and
        // its text, which runs to the right edge of the row whatever the columns are. The indent is drawn on the band. The text is laid out by
        // ContentLineLayout; its matches are in the match colour, and a marked row takes the dimmed block of its colour across the text.
        private void DrawLine(
            FileListView list,
            FindRow found,
            ContentLine line,
            int y,
            int width,
            FileListColors cells,
            bool marked,
            Color band,
            TextStyle rowStyle,
            Attribute bandAttribute)
        {
            int start = NameGutter + 2 * found.Depth;
            int numberWidth = list._lineNumberWidth;
            Attribute textLook = NameLook(NameTone.Text, false, cells, null, pinned: false, marked, band, rowStyle, bandAttribute);
            Move(start, y);
            SetAttribute(NameLook(NameTone.Dim, false, cells, null, pinned: false, marked, band, rowStyle, bandAttribute));
            AddStr(line.LineNumber.ToString(CultureInfo.InvariantCulture).PadLeft(numberWidth));
            SetAttribute(textLook);
            AddStr(" ");

            int x = start + numberWidth + 1;
            foreach ((string piece, bool matched) in ContentLineLayout.Pieces(line, width - x))
            {
                SetAttribute(NameLook(NameTone.Text, matched, cells, null, pinned: false, marked, band, rowStyle, bandAttribute));
                AddStr(piece);
                x += TextWidth.Columns(piece);
            }

            SetAttribute(textLook);
            AddStr(new string(' ', Math.Max(0, width - x)));
        }

        // The look of a character of a name: the indent is drawn on the band, and ListRowStyle.Name colors the folder or file name. A
        // matched character is in the match colour instead, and bold. An extension is in its category's colour, given by the row, and in the file
        // colour when it has none. A broken link's part is in the missing colour instead of its own.
        private static Attribute NameLook(
            NameTone tone,
            bool matched,
            FileListColors cells,
            Color? extension,
            bool pinned,
            bool marked,
            Color band,
            TextStyle rowStyle,
            Attribute bandAttribute,
            bool broken = false)
        {
            if (tone == NameTone.Plain)
            {
                return bandAttribute;
            }

            Color colour = matched ? cells.Match : broken ? PickerColors.Missing : tone switch
            {
                NameTone.Folder => cells.FolderName,
                NameTone.Extension => extension ?? cells.FileName,
                NameTone.Dim => PickerColors.Directory,
                NameTone.Text => cells.Normal,
                NameTone.Section => PickerColors.Section,
                _ => cells.FileName,
            };
            Attribute look = ListRowStyle.Name(pinned, marked, band, rowStyle, colour);

            // A matched character and the label of a header are bold.
            bool bold = matched || tone == NameTone.Section;
            return bold ? new Attribute(look.Foreground, look.Background, look.Style | TextStyle.Bold) : look;
        }

        // The pieces of a cell, from left to right: its parts with their colours and weights, cut to the width and padded. A cell that is wider than the
        // width is cut the way TextWidth.Truncate cuts text: the longest prefix that fits in one column less, then an ellipsis. The padding is on the
        // right of a left-aligned cell, and on the left of a right-aligned one. Pieces with the same colour and weight are joined.
        private static List<(string Text, Color Colour, bool KeepsWeight)> CellPieces(
            IReadOnlyList<FileListPart> parts,
            Color normal,
            int width,
            bool rightAligned)
        {
            var pieces = new List<(string Text, Color Colour, bool KeepsWeight)>();
            if (width <= 0)
            {
                return pieces;
            }

            var graphemes = new List<(string Text, int Columns, Color Colour, bool KeepsWeight)>();
            foreach (FileListPart part in parts)
            {
                string text = FileListText.Printable(part.Text);
                Color colour = part.Foreground ?? normal;
                foreach ((int offset, int length, int columns) in TextWidth.Graphemes(text))
                {
                    graphemes.Add((text.Substring(offset, length), columns, colour, part.KeepsWeight));
                }
            }

            bool cut = graphemes.Sum(grapheme => grapheme.Columns) > width;
            int limit = cut ? width - 1 : width;
            int used = 0;
            int kept = 0;
            while (kept < graphemes.Count && used + graphemes[kept].Columns <= limit)
            {
                used += graphemes[kept].Columns;
                kept++;
            }

            (Color last, bool lastKeepsWeight) = kept > 0 ? (graphemes[kept - 1].Colour, graphemes[kept - 1].KeepsWeight) : (normal, false);
            int padding = width - used - (cut ? 1 : 0);
            if (rightAligned)
            {
                AddPiece(pieces, new string(' ', padding), normal, false);
            }

            foreach ((string text, _, Color colour, bool keepsWeight) in graphemes.Take(kept))
            {
                AddPiece(pieces, text, colour, keepsWeight);
            }

            if (cut)
            {
                AddPiece(pieces, "…", last, lastKeepsWeight);
            }

            if (!rightAligned)
            {
                AddPiece(pieces, new string(' ', padding), normal, false);
            }

            return pieces;
        }

        private static void AddPiece(List<(string Text, Color Colour, bool KeepsWeight)> pieces, string text, Color colour, bool keepsWeight)
        {
            if (text.Length == 0)
            {
                return;
            }

            if (pieces.Count > 0 && pieces[^1].Colour == colour && pieces[^1].KeepsWeight == keepsWeight)
            {
                pieces[^1] = (pieces[^1].Text + text, colour, keepsWeight);
                return;
            }

            pieces.Add((text, colour, keepsWeight));
        }

        // Foreground is the list's own, which may be the terminal's default; the normal colour of Cells is the real colour it stands for, to mix other
        // colours from.
        // The terminal's default attribute rides along, because an extension's colour is picked by the background, as the names' are.
        private readonly record struct RowColors(Color Foreground, Color Background, Color Stripe, Color CursorBand, FileListColors Cells, Attribute? TerminalDefaults);
    }
}
