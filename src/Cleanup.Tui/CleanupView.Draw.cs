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

        if (_state is NoticeState notice)
        {
            DrawNotice(notice, width, height, normal);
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

    private const int NoticeColumn = 2;

    // The lines of the notice below its title, wrapped to the width, with a blank one before each paragraph.
    private List<string> NoticeLines()
    {
        var lines = new List<string> { string.Empty };
        foreach (string paragraph in CleanupTexts.Notice)
        {
            lines.Add(string.Empty);
            lines.AddRange(TextWidth.Wrap(paragraph, Math.Max(1, Viewport.Width - (2 * NoticeColumn))));
        }

        // The title is on the first of them.
        lines.RemoveAt(0);
        return lines;
    }

    private void DrawNotice(NoticeState notice, int width, int height, Attribute normal)
    {
        for (int y = 0; y < height; y++)
        {
            DrawBlankRow(y, width, normal);
        }

        Move(NoticeColumn, FirstRow);
        SetAttribute(new Attribute(normal.Foreground, normal.Background, TextStyle.Bold));
        AddStr(TextWidth.Truncate(CleanupTexts.RunsElevated(notice.Kind), Math.Max(1, width - NoticeColumn)));
        SetAttribute(normal);
        List<string> lines = NoticeLines();
        for (int i = 1; i < lines.Count && FirstRow + i < height - 1; i++)
        {
            Move(NoticeColumn, FirstRow + i);
            AddStr(lines[i]);
        }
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
        int start = Math.Max(0, width - TextWidth.Columns(right));
        if (start < TextWidth.Columns(left) + CleanupColumns.Gap)
        {
            Move(0, HeaderRow);
            SetAttribute(leftAttribute);
            AddStr(TextWidth.Fit(left, Math.Max(0, start - CleanupColumns.Gap)) + new string(' ', Math.Min(start, CleanupColumns.Gap)));
        }
        Move(start, HeaderRow);
        int split = _model.UnsafeTickedCount > 0 ? right.IndexOf(" · ", StringComparison.Ordinal) : 0;
        if (split < 0) split = right.Length;
        if (split > 0)
        {
            SetAttribute(new Attribute(StatusColors.Error, look.Normal.Background, TextStyle.Bold));
            AddStr(right[..split]);
        }
        SetAttribute(look.Normal);
        AddStr(right[split..]);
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
            int warning = layout.LastUsedX + layout.LastUsedWidth + CleanupColumns.Gap;
            if (width - warning >= 7)
            {
                Move(warning, TitlesRow);
                AddStr("Warning");
            }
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
            SetAttribute(_model.BoxOf(row) == CleanupBox.None ? new Attribute(look.Normal.Foreground, band, TextStyle.Faint) : plain);
            AddStr(BoxText(_model.BoxOf(row)));
        }

        int mark = MarkColumn(row.Depth, layout);
        if (row.Expandable)
        {
            Move(mark, y);
            SetAttribute(plain);
            AddStr(row.Expanded ? "▾" : "▸");
        }

        int nameWidth = layout.NameWidth - (mark - Mark);
        if (nameWidth > 0)
        {
            DrawName(row, cursor, y, mark + CleanupColumns.Gutter - Mark, nameWidth, band, look);
        }

        if (row.Progress != null || row.Message != null)
        {
            bool active = row.Progress?.StartsWith("Checking", StringComparison.Ordinal) == true;
            string status = row.Progress ?? row.Message!;
            if (active)
                status = "⠋⠙⠹⠸⠼⠴⠦⠧⠇⠏"[(int)(_utcNow().Ticks / TimeSpan.TicksPerMillisecond / 120 % 10)] + " " + status;
            Move(layout.SizeX, y);
            SetAttribute(new Attribute(active ? PickerColors.Section : look.Normal.Foreground, band, active ? TextStyle.Bold : TextStyle.Faint));
            AddStr(TextWidth.Truncate(TextWidth.Clean(status), width - layout.SizeX));
            return;
        }
        if (row.Size is { } bytes)
        {
            Move(layout.SizeX, y);
            SetAttribute(new Attribute(SizeColors.Of(bytes), band, TextStyle.None));
            AddStr(TextWidth.FitRight((row.PartialSize ? "≥" : "") + CleanupTexts.Size(bytes), layout.SizeWidth));
        }

        if (row.Size is null && row.Key.Kind is CleanupRowKind.Kept or CleanupRowKind.KeptCategory or CleanupRowKind.Refused or CleanupRowKind.Directory)
        {
            Move(layout.SizeX, y);
            SetAttribute(plain);
            AddStr(TextWidth.FitRight("?", layout.SizeWidth));
        }

        if (row.Count is { } count && row.Message is null && layout.ItemsWidth > 0)
        {
            Move(layout.ItemsX, y);
            SetAttribute(plain);
            AddStr(TextWidth.FitRight(CleanupTexts.Count(count), layout.ItemsWidth));
        }

        if (row.LastUsedUtc is { } lastUsed && layout.LastUsedWidth > 0)
        {
            string text = CleanupTexts.LastUsed(lastUsed, _zone);
            Move(layout.LastUsedX, y);
            SetAttribute(new Attribute(FileListColumns.AgeColor(lastUsed, _utcNow())!.Value, band, TextStyle.None));
            AddStr(text[..10]);
            SetAttribute(plain);
            AddStr(text[10..11]);
            SetAttribute(new Attribute(FileListColumns.TimeColor, band, TextStyle.None));
            AddStr(text[11..]);
        }
        string? warning = row.Reason ?? (row.CannotBeRebuilt ? "cannot be rebuilt" : null);
        if (warning == null) return;
        int warningX = layout.LastUsedX + layout.LastUsedWidth + CleanupColumns.Gap;
        var color = row.CannotBeRebuilt ? StatusColors.Error : Warning;
        SetAttribute(new Attribute(color, band, TextStyle.Bold));
        if (layout.LastUsedWidth > 0 && width - warningX >= 7)
        {
            Move(warningX, y);
            AddStr(TextWidth.Truncate(TextWidth.Clean(warning), width - warningX));
        }
        else
        {
            // The full reason stays in the detail area. Never overwrite the size or date.
            Move(layout.SizeX - CleanupColumns.Gap, y);
            AddStr("!");
        }
    }

    // The name of a row. A path is cut in the middle, and its last name is in the name colour with the folders before it dim. A category's title is
    // followed by "cannot be rebuilt" in the error colour when its items do not come back. The cursor's name is on its own colour.
    private void DrawName(CleanupRow row, bool cursor, int y, int x, int width, Color band, Look look)
    {
        if (row.Key.Kind is CleanupRowKind.Item or CleanupRowKind.Refused or CleanupRowKind.MissingPath or CleanupRowKind.Directory)
        {
            string shown = FilePaths.CutMiddle(row.Title, width);
            int split = shown.LastIndexOfAny(['/', '\\']) + 1;
            string folders = shown[..split];
            string leaf = shown[split..];
            Move(x, y);
            SetAttribute(new Attribute(look.FolderName, band, TextStyle.None));
            AddStr(folders);
            var color = row.Key.Kind == CleanupRowKind.Directory ? PickerColors.FolderName(band, look.Defaults) : look.Name;
            SetAttribute(cursor ? SelectionColors.OnOwnColor(color, TextStyle.Bold, dimmed: !HasFocus) : new Attribute(color, band));
            AddStr(leaf);
            return;
        }

        bool heading = row.Key.Kind is CleanupRowKind.Safe or CleanupRowKind.Kept or CleanupRowKind.PathsNotFound;
        Color titleColor = heading ? PickerColors.Section : look.Name;
        string title = TextWidth.Truncate(TextWidth.Clean(row.Title), width);
        Move(x, y);
        if (cursor)
        {
            SetAttribute(SelectionColors.OnOwnColor(titleColor, TextStyle.Bold, dimmed: !HasFocus));
        }
        else
        {
            SetAttribute(new Attribute(titleColor, band, heading ? TextStyle.Bold : TextStyle.None));
        }

        AddStr(title);
    }

    private static string BoxText(CleanupBox box) => box switch
    {
        CleanupBox.On => "[x]",
        CleanupBox.Some => "[-]",
        _ => "[ ]",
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
