namespace Shared.Tui.Files;

/// <summary>
/// Where the columns of a file list go across a width. The name comes first and takes the width the other columns leave. Each shown column is
/// preceded by one column for a separator, so the columns and the separators fill the width exactly.
/// </summary>
/// <remarks>
/// The name's region includes its two-column gutter. When the name would be narrower than the last shown column needs (see
/// <see cref="FileListColumn.NameWidthNeeded"/>), that column is dropped and the next one is checked, so the name keeps the room its columns
/// need, and the name is the one column that always shows.
/// </remarks>
public static class FileListLayout
{
    /// <summary>The narrowest the name region may be before columns are dropped to give it room. The default for a column's need.</summary>
    public const int MinNameWidth = 20;

    /// <summary>
    /// Lays out the columns. The widths come from the widest text in each column (the caller counts the header, with its sort arrow, and every
    /// entry, not just the rows on the screen), clamped to the column's minimum and maximum width.
    /// </summary>
    /// <param name="width">The total width, in columns.</param>
    /// <param name="columns">The columns, in order after the name.</param>
    /// <param name="widest">The widest text of each column, in columns, in the same order as <paramref name="columns"/>.</param>
    /// <param name="present">Whether each column is a candidate at all, in the same order. Null makes every column a candidate.</param>
    /// <exception cref="ArgumentException"><paramref name="widest"/> or <paramref name="present"/> has a different number of values from <paramref name="columns"/>.</exception>
    public static Result Compute(int width, IReadOnlyList<FileListColumn> columns, IReadOnlyList<int> widest, IReadOnlyList<bool>? present = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(widest);
        if (columns.Count != widest.Count)
        {
            throw new ArgumentException("There must be one widest width for each column.", nameof(widest));
        }

        if (present is not null && present.Count != columns.Count)
        {
            throw new ArgumentException("There must be one presence flag for each column.", nameof(present));
        }

        int total = Math.Max(0, width);
        var widths = new int[columns.Count];
        for (int i = 0; i < columns.Count; i++)
        {
            widths[i] = Fit(widest[i], columns[i]);
        }

        var shown = Enumerable.Range(0, columns.Count).Where(i => present is null || present[i]).ToList();
        while (shown.Count > 0 && NameWidth(total, shown, widths) < columns[shown[^1]].NameWidthNeeded)
        {
            shown.RemoveAt(shown.Count - 1);
        }

        int nameWidth = Math.Max(0, NameWidth(total, shown, widths));
        var placed = new List<Shown>(shown.Count);
        int x = nameWidth;
        foreach (int index in shown)
        {
            x += 1;
            placed.Add(new Shown(index, x, widths[index]));
            x += widths[index];
        }

        return new Result(nameWidth, placed);
    }

    // The width the name gets: the total less each shown column and its separator.
    private static int NameWidth(int total, List<int> shown, int[] widths)
    {
        int used = 0;
        foreach (int index in shown)
        {
            used += widths[index] + 1;
        }

        return total - used;
    }

    // The width of a column: its widest text, held between its minimum and maximum. A maximum below the minimum gives the minimum.
    private static int Fit(int widest, FileListColumn column)
    {
        int min = Math.Max(0, column.MinWidth);
        int max = Math.Max(min, column.MaxWidth);
        return Math.Clamp(widest, min, max);
    }

    /// <summary>A column that is shown: its index in the columns, its x position, and its width.</summary>
    /// <param name="Index">The index of the column in the columns given to <see cref="Compute"/>.</param>
    /// <param name="X">The first column of the column's text. Its separator is at <c>X - 1</c>.</param>
    /// <param name="Width">The width of the column's text.</param>
    public readonly record struct Shown(int Index, int X, int Width);

    /// <summary>The layout: the width of the name's region (its gutter included), and the shown columns in order.</summary>
    /// <param name="NameWidth">The width of the name region, from column 0. The name's separator, when there is a column after it, is at this x.</param>
    /// <param name="Columns">The shown columns, from left to right.</param>
    public sealed record Result(int NameWidth, IReadOnlyList<Shown> Columns);
}
