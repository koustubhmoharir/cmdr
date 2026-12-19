using Cleanup.Core.Scan;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cleanup.Tui;

/// <summary>
/// The drawing of <see cref="CleanupView"/>: the header and the column titles, then the visible rows. Only the rows on the screen are drawn, and no
/// layout is changed while drawing.
/// </summary>
/// <remarks>
/// <para>
/// The box is <c>[x]</c>, <c>[ ]</c> or <c>[-]</c>, and a row's mark is <c>▸</c> when it is collapsed and <c>▾</c> when it is open. A name is cut in the
/// middle (see <see cref="FilePaths.CutMiddle(string, int)"/>), with its last name in the name colour and the folders before it dim. The cursor's name is
/// on its own colour (see <see cref="SelectionColors"/>), so the stripe and the dim colours of the neighbours do not reach it. Odd rows take the
/// stripe. A category with no items shows its message dim after its title, in place of its size and its count.
/// </para>
/// </remarks>
public sealed partial class CleanupView
{
    private const string CannotBeRebuiltText = "  cannot be rebuilt";

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return true;
        }

        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Attribute? defaults = App?.Driver?.DefaultAttribute;
        var look = new Look(normal, defaults);
        if (_state is MessageState message)
        {
            DrawBlankRow(0, width, normal);
            DrawBlankRow(1, width, normal);
            for (int y = FirstRow; y < height; y++)
            {
                DrawBlankRow(y, width, normal);
            }

            SetAttribute(normal);
            IReadOnlyList<string> lines = TextWidth.Wrap(TextWidth.Clean(message.Text), Math.Max(1, width - 4));
            for (int i = 0; i < lines.Count && FirstRow + i < height - 3; i++)
            {
                Move(2, FirstRow + i);
                AddStr(lines[i]);
            }

            return true;
        }

        DrawHeader(width, look);
        CleanupColumnLayout layout = CleanupColumns.For(width);
        DrawTitles(width, layout, look);
        IReadOnlyList<CleanupRow> rows = _model.Rows;
        for (int y = FirstRow; y < FirstRow + VisibleRows; y++)
        {
            int index = _top + y - FirstRow;
            if (index < rows.Count)
            {
                DrawRow(index, y, width, layout, look);
            }
            else
            {
                DrawBlankRow(y, width, normal);
            }
        }

        return true;
    }

    // The header: the left text, which is drawn in the warning colour when the check is stale, and the right text, which keeps the free space only
    // when both fit with a gap between them.
    private void DrawHeader(int width, Look look)
    {
        DrawBlankRow(HeaderRow, width, look.Normal);
        string left = TextWidth.Truncate(TextWidth.Clean(_header.Left), width);
        Attribute leftAttribute = _header.Stale ? new Attribute(Warning, look.Normal.Background) : look.Normal;
        Move(0, HeaderRow);
        SetAttribute(leftAttribute);
        AddStr(left);

        string right = _header.Right;
        int room = width - TextWidth.Columns(left) - CleanupColumns.Gap;
        if (TextWidth.Columns(right) > room)
        {
            right = _header.RightShort;
        }

        right = TextWidth.Truncate(TextWidth.Clean(right), width);
        Move(Math.Max(0, width - TextWidth.Columns(right)), HeaderRow);
        SetAttribute(look.Normal);
        AddStr(right);
    }

    // The column titles, bold on the header's colour, over the columns of the layout.
    private void DrawTitles(int width, CleanupColumnLayout layout, Look look)
    {
        var title = new Attribute(AppLook.ColumnHeader(look.Normal.Background, look.Defaults), look.Normal.Background, TextStyle.Bold);
        DrawBlankRow(TitlesRow, width, title);
        Move(layout.NameX, TitlesRow);
        AddStr(TextWidth.Fit("What", Math.Max(0, layout.NameWidth)));
        Move(layout.SizeX, TitlesRow);
        AddStr(TextWidth.FitRight("Size", layout.SizeWidth));
        if (layout.ItemsWidth > 0)
        {
            Move(layout.ItemsX, TitlesRow);
            AddStr(TextWidth.FitRight("Items", layout.ItemsWidth));
        }

        if (layout.LastUsedWidth > 0)
        {
            Move(layout.LastUsedX, TitlesRow);
            AddStr(TextWidth.Fit("Last used", layout.LastUsedWidth));
        }
    }

    private void DrawRow(int index, int y, int width, CleanupColumnLayout layout, Look look)
    {
        CleanupRow row = _model.Rows[index];
        bool cursor = index == _model.CursorIndex;
        Color band = index % 2 == 1 ? look.Stripe : look.Normal.Background;
        var plain = new Attribute(look.Normal.Foreground, band, TextStyle.None);
        DrawBlankRow(y, width, plain);

        if (HasBox(row))
        {
            Move(0, y);
            SetAttribute(plain);
            AddStr(BoxText(_model.BoxOf(row)));
        }

        if (row.Expandable)
        {
            Move(MarkColumn(row.Depth), y);
            SetAttribute(plain);
            AddStr(row.Expanded ? "▾" : "▸");
        }

        int nameWidth = layout.NameWidth - Indent * row.Depth;
        if (nameWidth > 0)
        {
            DrawName(row, cursor, y, NameColumn(row.Depth), nameWidth, band, look);
        }

        if (row.Message is { } message)
        {
            // It follows the title, as it needs the room of the columns it has no values for.
            int messageX = NameColumn(row.Depth) + Math.Min(nameWidth, TextWidth.Columns(TextWidth.Clean(row.Title))) + CleanupColumns.Gap;
            int messageWidth = width - messageX;
            if (messageWidth > 0)
            {
                Move(messageX, y);
                SetAttribute(new Attribute(look.Normal.Foreground, band, TextStyle.Faint));
                AddStr(TextWidth.Truncate(TextWidth.Clean(message), messageWidth));
            }
        }
        else if (row.Size is { } bytes)
        {
            Move(layout.SizeX, y);
            SetAttribute(new Attribute(SizeColors.Of(bytes), band, TextStyle.None));
            AddStr(TextWidth.FitRight(CleanupTexts.Size(bytes), layout.SizeWidth));
        }

        if (row.Count is { } count && row.Message is null && layout.ItemsWidth > 0)
        {
            Move(layout.ItemsX, y);
            SetAttribute(plain);
            AddStr(TextWidth.FitRight(CleanupTexts.Count(count), layout.ItemsWidth));
        }

        if (row.LastUsedUtc is { } lastUsed && layout.LastUsedWidth > 0)
        {
            Move(layout.LastUsedX, y);
            SetAttribute(plain);
            AddStr(TextWidth.Fit(CleanupTexts.LastUsed(lastUsed, _zone), layout.LastUsedWidth));
        }
    }

    // The name of a row. A path is cut in the middle, and its last name is in the name colour with the folders before it dim. A category's title is
    // followed by "cannot be rebuilt" in the error colour when its items do not come back. The cursor's name is on its own colour.
    private void DrawName(CleanupRow row, bool cursor, int y, int x, int width, Color band, Look look)
    {
        if (row.Key.Kind is CleanupRowKind.Item or CleanupRowKind.Refused or CleanupRowKind.MissingPath)
        {
            string shown = FilePaths.CutMiddle(row.Title, width);
            int split = shown.LastIndexOfAny(['/', '\\']) + 1;
            string folders = shown[..split];
            string leaf = shown[split..];
            Move(x, y);
            if (cursor)
            {
                SetAttribute(SelectionColors.OnOwnColor(look.Name, TextStyle.Bold, dimmed: !HasFocus));
                AddStr(shown);
                return;
            }

            SetAttribute(new Attribute(look.FolderName, band, TextStyle.None));
            AddStr(folders);
            SetAttribute(new Attribute(look.Name, band, TextStyle.None));
            AddStr(leaf);
            return;
        }

        string title = TextWidth.Truncate(TextWidth.Clean(row.Title), width);
        Move(x, y);
        if (cursor)
        {
            SetAttribute(SelectionColors.OnOwnColor(look.Name, TextStyle.Bold, dimmed: !HasFocus));
        }
        else
        {
            SetAttribute(new Attribute(look.Name, band, TextStyle.None));
        }

        AddStr(title);
        if (row.CannotBeRebuilt && row.Key.Kind == CleanupRowKind.Category && TextWidth.Columns(title) + TextWidth.Columns(CannotBeRebuiltText) <= width)
        {
            SetAttribute(new Attribute(StatusColors.Error, band, TextStyle.None));
            AddStr(CannotBeRebuiltText);
        }
    }

    private static string BoxText(CleanupBox box) => box switch
    {
        CleanupBox.On => "[x]",
        CleanupBox.Some => "[-]",
        CleanupBox.Off => "[ ]",
        _ => "   ",
    };

    private void DrawBlankRow(int y, int width, Attribute attribute)
    {
        Move(0, y);
        SetAttribute(attribute);
        AddStr(new string(' ', Math.Max(0, width)));
    }

    // The colours the rows and the header are drawn in, taken once for a draw.
    private sealed class Look
    {
        public Look(Attribute normal, Attribute? defaults)
        {
            Normal = normal;
            Defaults = defaults;
            Stripe = RowStripe.For(normal, defaults);
            Name = PickerColors.Name(normal.Background, defaults);
            FolderName = PickerColors.FolderName(normal.Background, defaults);
        }

        public Attribute Normal { get; }
        public Attribute? Defaults { get; }
        public Color Stripe { get; }
        public Color Name { get; }
        public Color FolderName { get; }
    }
}
