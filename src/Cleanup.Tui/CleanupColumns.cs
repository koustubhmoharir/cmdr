namespace Cleanup.Tui;

/// <summary>
/// Where the columns of the tab are for a width. A column that is dropped has a width of zero. The name column is the region after the gutter, up
/// to the size column.
/// </summary>
/// <param name="NameX">The column the names start at.</param>
/// <param name="NameWidth">The columns the names may take.</param>
/// <param name="SizeX">The column of the size, right aligned.</param>
/// <param name="SizeWidth">The width of the size column.</param>
/// <param name="ItemsX">The column of the count, right aligned, or the column the count would be at when it is dropped.</param>
/// <param name="ItemsWidth">The width of the count column, or zero when it is dropped.</param>
/// <param name="LastUsedX">The column of the last-used time, or the column it would be at when it is dropped.</param>
/// <param name="LastUsedWidth">The width of the last-used column, or zero when it is dropped.</param>
public readonly record struct CleanupColumnLayout(
    int NameX,
    int NameWidth,
    int SizeX,
    int SizeWidth,
    int ItemsX,
    int ItemsWidth,
    int LastUsedX,
    int LastUsedWidth);

/// <summary>
/// The columns of the cleanup tab for a width: the count is dropped first and then the last-used time, as the names need room. Pure.
/// </summary>
public static class CleanupColumns
{
    /// <summary>The columns before the names: a box, a space, the mark of the row, and a space.</summary>
    public const int Gutter = 6;

    /// <summary>The columns between two columns.</summary>
    public const int Gap = 2;

    /// <summary>The width of the size column: <c>1,023.95 MB</c> and the like, with a unit.</summary>
    public const int SizeWidth = 10;

    /// <summary>The width of the count column, which holds up to 999,999 items.</summary>
    public const int ItemsWidth = 7;

    /// <summary>The width of the last-used column: <c>2026-12-16 09:10</c>.</summary>
    public const int LastUsedWidth = 16;

    /// <summary>The fewest columns the names keep before the count or the last-used time is dropped.</summary>
    public const int MinimumName = 24;

    /// <summary>The layout for a view of the given width. At 40 columns the names keep the columns the size leaves.</summary>
    /// <param name="width">The width of the view.</param>
    public static CleanupColumnLayout For(int width)
    {
        bool items = NameFits(width, items: true, last: true);
        bool last = items || NameFits(width, items: false, last: true);

        // Reserve room for warnings once the numeric columns and a readable name fit.
        const int fixedWidth = Gutter + Gap + SizeWidth + Gap + ItemsWidth + Gap + LastUsedWidth;
        const int warningWidth = 20;
        const int maximumName = 52;
        int rightEdge = items ? Math.Clamp(width - Gap - warningWidth, fixedWidth + MinimumName, fixedWidth + maximumName) : width;
        int lastUsedX = rightEdge - LastUsedWidth;
        int lastUsedWidth = 0;
        if (last)
        {
            lastUsedWidth = LastUsedWidth;
            rightEdge = lastUsedX - Gap;
        }

        int itemsX = rightEdge - ItemsWidth;
        int itemsWidth = 0;
        if (items)
        {
            itemsWidth = ItemsWidth;
            rightEdge = itemsX - Gap;
        }

        int sizeX = rightEdge - SizeWidth;
        int nameWidth = Math.Max(0, sizeX - Gap - Gutter);
        return new CleanupColumnLayout(Gutter, nameWidth, sizeX, SizeWidth, itemsX, itemsWidth, lastUsedX, lastUsedWidth);
    }

    // Whether the names keep MinimumName columns with the given columns after the size.
    private static bool NameFits(int width, bool items, bool last)
    {
        int fixedWidth = Gutter + Gap + SizeWidth + (items ? Gap + ItemsWidth : 0) + (last ? Gap + LastUsedWidth : 0);
        return width - fixedWidth >= MinimumName;
    }
}
