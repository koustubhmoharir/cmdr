using Shared.Tui;

namespace Dbx.Tui;

/// <summary>A tab's label: its title, and whether the tab has changes that are not saved (drawn as <c>*</c> after the title).</summary>
/// <param name="Title">The title. Cut to <see cref="TabBarLayout.MaxTitleWidth"/> columns when drawn.</param>
/// <param name="Modified">Whether the tab is modified.</param>
public readonly record struct TabBarItem(string Title, bool Modified);

/// <summary>
/// The columns of one tab's area in a drawn bar: the tab's index and the columns it covers, from <paramref name="Start"/> (inclusive) to
/// <paramref name="End"/> (exclusive). The area is the tab's title with its spaces; the separators and scroll marks are not in it.
/// </summary>
/// <param name="Tab">The index of the tab.</param>
/// <param name="Start">The first column of the area.</param>
/// <param name="End">The column after the last one of the area.</param>
public readonly record struct TabBarRange(int Tab, int Start, int End);

/// <summary>
/// One column of a drawn bar: its text and the tab it belongs to (-1 for a separator, a scroll mark or padding). A column that is the second
/// half of a wide grapheme has an empty text; the first half carries the grapheme.
/// </summary>
/// <param name="Text">The text of the column.</param>
/// <param name="Tab">The index of the tab, or -1.</param>
public readonly record struct TabBarCell(string Text, int Tab);

/// <summary>
/// The result of laying out a bar: its cells, one per column of the bar's width; the columns of each visible tab's area; and the column of the
/// row's strip that the first column shows (the scroll offset, zero when the bar is not scrolled).
/// </summary>
/// <param name="Cells">The columns of the bar, left to right.</param>
/// <param name="Ranges">The visible areas of the tabs, in tab order. A tab cut by the edge has a range that stops at the edge.</param>
/// <param name="ScrollOffset">The column of the whole strip that the bar's first column shows.</param>
public sealed record TabBarLayoutResult(IReadOnlyList<TabBarCell> Cells, IReadOnlyList<TabBarRange> Ranges, int ScrollOffset)
{
    /// <summary>The text of the bar: the texts of its cells, which is as many columns as the width.</summary>
    public string Text => string.Concat(Cells.Select(cell => cell.Text));
}

/// <summary>
/// Lays out a row of tabs: each tab is <c> title </c> (with <c>*</c> after the title when it is modified) and a <c>│</c> separator after it.
/// A title longer than <see cref="MaxTitleWidth"/> columns is cut with an ellipsis. When the tabs are wider than the bar, the strip scrolls
/// so that the selected tab is visible, the smallest scroll that does this, and a <c>‹</c> or <c>›</c> marks each end that is cut. Titles are
/// never split inside a grapheme; a wide grapheme that would be cut at an edge is shown as a space. Pure.
/// </summary>
public static class TabBarLayout
{
    /// <summary>The longest title drawn, in columns, including the ellipsis of a cut title.</summary>
    public const int MaxTitleWidth = 24;

    private const string Separator = "│";
    private const string LeftMark = "‹";
    private const string RightMark = "›";

    /// <summary>
    /// Lays out the tabs in a bar of <paramref name="width"/> columns with <paramref name="selected"/> highlighted. Tabs are placed in order.
    /// </summary>
    /// <param name="tabs">The tabs, in order.</param>
    /// <param name="width">The width of the bar in columns. Not positive gives an empty bar.</param>
    /// <param name="selected">The index of the selected tab, or -1 for none. Used to scroll to it.</param>
    public static TabBarLayoutResult Layout(IReadOnlyList<TabBarItem> tabs, int width, int selected)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        if (width <= 0)
        {
            return new TabBarLayoutResult([], [], 0);
        }

        Strip strip = BuildStrip(tabs);
        int total = strip.Texts.Count;
        int offset = ChooseOffset(strip, width, selected);
        bool leftMark = offset > 0;
        bool rightMark = offset + width < total;

        string[] texts = new string[width];
        int[] owners = new int[width];
        for (int x = 0; x < width; x++)
        {
            int index = offset + x;
            texts[x] = index < total ? strip.Texts[index] : " ";
            owners[x] = index < total ? strip.Owners[index] : -1;
        }

        // A wide grapheme cut at either edge is shown as a space, so the row keeps its width.
        if (texts[0].Length == 0)
        {
            texts[0] = " ";
        }

        if (rightMark && strip.Texts[offset + width].Length == 0)
        {
            texts[width - 1] = " ";
        }

        if (leftMark)
        {
            ReplaceWithMark(texts, owners, 0, LeftMark);
        }

        if (rightMark)
        {
            ReplaceWithMark(texts, owners, width - 1, RightMark);
        }

        var cells = new List<TabBarCell>(width);
        for (int x = 0; x < width; x++)
        {
            cells.Add(new TabBarCell(texts[x], owners[x]));
        }

        var ranges = new List<TabBarRange>();
        for (int tab = 0; tab < tabs.Count; tab++)
        {
            int start = Math.Max(strip.AreaStarts[tab] - offset, leftMark ? 1 : 0);
            int end = Math.Min(strip.AreaEnds[tab] - offset, rightMark ? width - 1 : width);
            if (start < end)
            {
                ranges.Add(new TabBarRange(tab, start, end));
            }
        }

        return new TabBarLayoutResult(cells, ranges, offset);
    }

    // The label of a tab: its title cut to the maximum width, and the modified mark.
    private static string Label(TabBarItem tab) =>
        TextWidth.Truncate(tab.Title, MaxTitleWidth) + (tab.Modified ? "*" : string.Empty);

    // The strip: every column of every tab and separator, one entry per column. A wide grapheme takes its first column (the grapheme) and
    // a second column with an empty text. AreaStarts and AreaEnds are the columns of each tab's area.
    private sealed record Strip(List<string> Texts, List<int> Owners, int[] AreaStarts, int[] AreaEnds);

    private static Strip BuildStrip(IReadOnlyList<TabBarItem> tabs)
    {
        var texts = new List<string>();
        var owners = new List<int>();
        var areaStarts = new int[tabs.Count];
        var areaEnds = new int[tabs.Count];

        for (int tab = 0; tab < tabs.Count; tab++)
        {
            areaStarts[tab] = texts.Count;
            Add(texts, owners, " ", tab);
            string label = Label(tabs[tab]);
            foreach ((int offset, int length, int columns) in TextWidth.Graphemes(label))
            {
                string grapheme = label.Substring(offset, length);
                if (columns == 0)
                {
                    // A zero-width grapheme joins the grapheme before it. At the start of a tab there is none, so it is left out.
                    int previous = texts.Count - 1;
                    while (previous >= 0 && texts[previous].Length == 0)
                    {
                        previous--;
                    }

                    if (previous >= 0)
                    {
                        texts[previous] += grapheme;
                    }

                    continue;
                }

                Add(texts, owners, grapheme, tab);
                if (columns >= 2)
                {
                    Add(texts, owners, string.Empty, tab);
                }
            }

            Add(texts, owners, " ", tab);
            areaEnds[tab] = texts.Count;
            Add(texts, owners, Separator, -1);
        }

        return new Strip(texts, owners, areaStarts, areaEnds);
    }

    private static void Add(List<string> texts, List<int> owners, string text, int owner)
    {
        texts.Add(text);
        owners.Add(owner);
    }

    // The scroll offset: the smallest one that shows the whole selected area, with the marks that the offset needs taking their columns.
    // When no offset shows it (the area is wider than the bar), the area's start is shown.
    private static int ChooseOffset(Strip strip, int width, int selected)
    {
        int total = strip.Texts.Count;
        if (total <= width || selected < 0 || selected >= strip.AreaStarts.Length)
        {
            return 0;
        }

        int start = strip.AreaStarts[selected];
        int end = strip.AreaEnds[selected];
        for (int offset = 0; offset <= total - width; offset++)
        {
            int first = offset + (offset > 0 ? 1 : 0);
            int last = offset + width - (offset + width < total ? 1 : 0);
            if (start >= first && end <= last)
            {
                return offset;
            }
        }

        return Math.Clamp(start, 0, total - width);
    }

    // Replaces the column with a scroll mark. A wide grapheme that the mark covers gives its second column back as a space.
    private static void ReplaceWithMark(string[] texts, int[] owners, int column, string mark)
    {
        if (texts[column].Length > 0 && column + 1 < texts.Length && texts[column + 1].Length == 0)
        {
            texts[column + 1] = " ";
        }

        if (column > 0 && texts[column].Length == 0)
        {
            texts[column - 1] = " ";
        }

        texts[column] = mark;
        owners[column] = -1;
    }
}
