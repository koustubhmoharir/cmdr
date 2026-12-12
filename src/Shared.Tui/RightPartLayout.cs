namespace Shared.Tui;

/// <summary>
/// The columns of a one-row line that has a right part at its right edge (a position, a mode): the part is cut to at most half the width, and the
/// left text is cut to the columns that remain less a gap of <see cref="Gap"/> columns, as <see cref="TitleBar"/> does. The lines that show a right
/// part (<see cref="MessageLine"/>, mdedit's and csvedit's, and cfgedit's detail line) share this arithmetic, so they cut alike.
/// </summary>
/// <param name="LeftWidth">The columns the left text may use: the whole width when there is no right part.</param>
/// <param name="Right">The right part, cut to its columns: empty when there is none.</param>
/// <param name="RightStart">The column where the right part starts: the width when there is none.</param>
public readonly record struct RightPartLayout(int LeftWidth, string Right, int RightStart)
{
    /// <summary>The columns between the left text and the right part.</summary>
    public const int Gap = 2;

    /// <summary>Lays out a row of the given width.</summary>
    /// <param name="width">The width of the row in columns.</param>
    /// <param name="right">The right part as given, or empty for none.</param>
    /// <returns>The columns of the left text and of the right part.</returns>
    public static RightPartLayout For(int width, string right)
    {
        ArgumentNullException.ThrowIfNull(right);
        width = Math.Max(0, width);

        // The right part never takes more than half the line, so a narrow line still shows the start of the left text.
        string cut = TextWidth.Truncate(right, width / 2);
        int columns = TextWidth.Columns(cut);
        return columns == 0
            ? new RightPartLayout(width, string.Empty, width)
            : new RightPartLayout(Math.Max(0, width - columns - Gap), cut, width - columns);
    }
}
