using Shared.Tui;

namespace Cfgedit.Tui;

/// <summary>A part of a list dialog's content: the column and row of its top left cell, and its size in columns and rows.</summary>
/// <param name="X">The column, from the content's left edge.</param>
/// <param name="Y">The row, from the content's top edge.</param>
/// <param name="Width">The width in columns.</param>
/// <param name="Height">The height in rows.</param>
internal readonly record struct LayoutRegion(int X, int Y, int Width, int Height);

/// <summary>
/// Where the parts of a <see cref="ListRowsDialog"/> go at a screen size: the dialog's size, the list, the detail pane and the rule between
/// them. The content is the dialog inside its borders and above its button row: the filter line is its first row, then the list, then (with a
/// pane) the pane. Side by side the rule is a vertical line; stacked it is a horizontal one. Pure: no Terminal.Gui types, so the sizes are
/// tested without a screen.
/// </summary>
/// <param name="DialogWidth">The dialog's width, borders included.</param>
/// <param name="DialogHeight">The dialog's height, borders and button row included.</param>
/// <param name="HasPane">True when the dialog shows a detail pane. False for a plain list, or when the pane was dropped for want of rows.</param>
/// <param name="SideBySide">True when the list and the pane are side by side; false when the pane is under the list.</param>
/// <param name="List">The list, below the filter line.</param>
/// <param name="Pane">The detail pane. Empty when there is none.</param>
/// <param name="Separator">The rule between the list and the pane. Empty when there is no pane.</param>
internal sealed record ListRowsLayout(
    int DialogWidth,
    int DialogHeight,
    bool HasPane,
    bool SideBySide,
    LayoutRegion List,
    LayoutRegion Pane,
    LayoutRegion Separator)
{
    /// <summary>The widest a dialog with a pane is, in columns (it is narrower on a smaller screen).</summary>
    public const int PaneDialogWidth = 90;

    /// <summary>The narrowest inner width at which the list and the pane sit side by side; narrower, the pane goes under the list.</summary>
    public const int SideBySideMinInner = 60;

    /// <summary>The widest the list is when side by side, in columns.</summary>
    public const int MaxListWidth = 32;

    /// <summary>The narrowest the list is when side by side, in columns.</summary>
    public const int MinListWidth = 12;

    /// <summary>The rows the pane takes under the list when stacked.</summary>
    public const int StackedPaneRows = 4;

    /// <summary>The fewest list rows that stay when the pane is stacked; with fewer, the pane is dropped.</summary>
    public const int MinStackedListRows = 3;

    /// <summary>The fewest list rows a dialog with a pane is tall for: a short list still leaves the pane room.</summary>
    public const int MinPaneListRows = 8;

    /// <summary>The rows of the filter line at the top of the content.</summary>
    public const int FilterRows = 1;

    /// <summary>
    /// The rows the dialog takes beyond its content: the top and bottom borders, and the shadow row under the bottom border that Terminal.Gui
    /// draws in the dialog's frame (the frame is one column and one row larger than the border drawn inside it).
    /// </summary>
    public const int ChromeRows = 3;

    /// <summary>The columns the dialog takes beyond its content: the left and right borders, and the shadow column beside the right border.</summary>
    public const int ChromeColumns = 3;

    /// <summary>The column the list's vertical scroll bar takes beside a plain list.</summary>
    public const int ScrollBarColumns = 1;

    // The columns the title takes beyond its text: the corners and the brackets and spaces around the text.
    private const int TitleChromeColumns = 6;

    /// <summary>
    /// The layout of a dialog at a screen size. The dialog is as wide as the screen allows, centred by the dialog. With a pane it is at most
    /// <see cref="PaneDialogWidth"/> wide and as tall as its rows (at least <see cref="MinPaneListRows"/> of them) up to the screen; side by side
    /// when its inner width is at least <see cref="SideBySideMinInner"/>, the list is <c>min(widest row + 1, 32)</c> columns (at least 12) and the
    /// pane takes the rest. Narrower, the list is on top and the pane is <see cref="StackedPaneRows"/> rows at the bottom, after a rule; the pane
    /// is dropped when fewer than <see cref="MinStackedListRows"/> list rows would remain. A plain list is as wide as its widest row and the scroll
    /// bar column, and at least as wide as the title, and as tall as its rows, up to the screen.
    /// </summary>
    /// <param name="screenWidth">The screen width in columns.</param>
    /// <param name="screenHeight">The screen height in rows.</param>
    /// <param name="rows">The rows of the list. The sizes take all of them, so the dialog does not change size while the filter narrows the list.</param>
    /// <param name="hasPane">True when the rows have help or a description, so a detail pane is wanted.</param>
    /// <param name="title">The title. The dialog is at least wide enough for it when the screen allows.</param>
    public static ListRowsLayout Compute(int screenWidth, int screenHeight, IReadOnlyList<ListRow> rows, bool hasPane, string title = "")
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(title);
        int screenW = Math.Max(1, screenWidth);
        int screenH = Math.Max(1, screenHeight);
        int widest = rows.Count == 0 ? 0 : rows.Max(row => TextWidth.Columns(row.Text));

        if (hasPane)
        {
            int width = Math.Min(screenW, PaneDialogWidth);
            int inner = Math.Max(0, width - ChromeColumns);
            int height = Math.Min(screenH, FilterRows + Math.Max(rows.Count, MinPaneListRows) + ChromeRows);
            int body = Math.Max(0, height - ChromeRows - FilterRows);

            if (inner >= SideBySideMinInner)
            {
                int listWidth = Math.Max(MinListWidth, Math.Min(widest + 1, MaxListWidth));
                return new ListRowsLayout(
                    width,
                    height,
                    HasPane: true,
                    SideBySide: true,
                    List: new LayoutRegion(0, FilterRows, listWidth, body),
                    Pane: new LayoutRegion(listWidth + 1, FilterRows, inner - listWidth - 1, body),
                    Separator: new LayoutRegion(listWidth, FilterRows, 1, body));
            }

            int listRows = body - StackedPaneRows - 1;
            if (listRows >= MinStackedListRows)
            {
                return new ListRowsLayout(
                    width,
                    height,
                    HasPane: true,
                    SideBySide: false,
                    List: new LayoutRegion(0, FilterRows, inner, listRows),
                    Pane: new LayoutRegion(0, FilterRows + listRows + 1, inner, StackedPaneRows),
                    Separator: new LayoutRegion(0, FilterRows + listRows, inner, 1));
            }

            // Too short for a pane under the list: the plain list below is used instead.
        }

        int titleWidth = title.Length == 0 ? 0 : TextWidth.Columns(title) + TitleChromeColumns;
        int plainWidth = Math.Min(screenW, Math.Max(widest + ChromeColumns + ScrollBarColumns, titleWidth));
        int plainHeight = Math.Min(screenH, FilterRows + rows.Count + ChromeRows);
        int plainBody = Math.Max(0, plainHeight - ChromeRows - FilterRows);
        return new ListRowsLayout(
            plainWidth,
            plainHeight,
            HasPane: false,
            SideBySide: false,
            List: new LayoutRegion(0, FilterRows, Math.Max(0, plainWidth - ChromeColumns), plainBody),
            Pane: default,
            Separator: default);
    }

    /// <summary>True when any row has help or a description, so the dialog has a detail pane.</summary>
    /// <param name="rows">The rows of the list.</param>
    public static bool HasDetail(IReadOnlyList<ListRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => row.Help is not null || row.Description is not null);
    }

    /// <summary>
    /// The lines the detail pane shows for a row, fitted to a pane of the width and height: the row's help as <see cref="HelpContent.Pane"/> gives
    /// it, else its description wrapped to the width, else nothing. An extra row has no detail. Lines that do not fit are cut; when something was
    /// cut, the last line shown ends with an ellipsis. An empty list when the row is null.
    /// </summary>
    /// <param name="row">The row the pane describes, or null.</param>
    /// <param name="width">The pane's width in columns.</param>
    /// <param name="height">The pane's height in rows.</param>
    public static IReadOnlyList<string> DetailLines(ListRow? row, int width, int height)
    {
        if (row is null || row.Extra || width <= 0 || height <= 0)
        {
            return [];
        }

        IReadOnlyList<string> lines;
        if (row.Help is { } help)
        {
            lines = HelpContent.Pane(help, width);
        }
        else if (HelpContent.Collapsed(row.Description) is { Length: > 0 } description)
        {
            lines = TextWidth.Wrap(description, width);
        }
        else
        {
            return [];
        }

        if (lines.Count <= height)
        {
            return lines;
        }

        var shown = lines.Take(height).ToList();

        // Adding the ellipsis and cutting to the width ends the line with it, whether or not the line was too wide already.
        shown[^1] = TextWidth.Truncate(shown[^1] + "…", width);
        return shown;
    }
}
