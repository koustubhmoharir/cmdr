namespace Shared.Tui.Grid;

/// <summary>A piece of a grid line: its column on the line, where it starts, and its text. A column of -1 is the gutter or a separator.</summary>
/// <param name="X">The column on the line where the piece starts.</param>
/// <param name="Column">The index of the data column, or -1 for the gutter and the separators.</param>
/// <param name="Text">The text, cut to the width of the line.</param>
/// <param name="Boundary">
/// For a separator, the number of columns a click on it freezes: the index of the column right of it, or the number of frozen columns for the
/// frozen separator. -1 for the gutter and the cells.
/// </param>
public readonly record struct GridSegment(int X, int Column, string Text, int Boundary = -1);

/// <summary>The moves of the grid cursor.</summary>
public enum GridMove
{
    /// <summary>One row up.</summary>
    Up,

    /// <summary>One row down.</summary>
    Down,

    /// <summary>One column left.</summary>
    Left,

    /// <summary>One column right.</summary>
    Right,

    /// <summary>One page up.</summary>
    PageUp,

    /// <summary>One page down.</summary>
    PageDown,

    /// <summary>The first column of the row.</summary>
    FirstColumn,

    /// <summary>The last column of the row.</summary>
    LastColumn,

    /// <summary>The first row, in the same column.</summary>
    FirstRow,

    /// <summary>The last row, in the same column.</summary>
    LastRow,
}

/// <summary>
/// The layout of a grid: a row-number gutter, a header row with the column names, then the rows. By default, each column is as wide as its
/// widest value among the first 200 rows and its name, at most 40 and at least 3 columns. The values come from the <see cref="IGridData"/>: a cell that the
/// data draws dim is drawn dim, right-aligned columns are right-aligned, and a value wider than its column is cut with an ellipsis. Columns
/// are separated by <c> │ </c>. Pure: no view.
/// </summary>
/// <remarks>
/// Columns can be frozen: the leading columns of a position stay on the screen while the others scroll. The separator after the frozen columns
/// is <see cref="FrozenSeparator"/>, and the scrolling part starts at the position's first column, which is never inside the frozen ones.
/// </remarks>
public sealed class GridLayout
{
    /// <summary>The widest a column is, in columns.</summary>
    public const int MaxColumnWidth = 40;

    /// <summary>The narrowest a column is, in columns.</summary>
    public const int MinColumnWidth = 3;

    /// <summary>The number of rows whose values decide the widths.</summary>
    public const int WidthSampleRows = 200;

    /// <summary>The separator between columns.</summary>
    public const string Separator = " │ ";

    /// <summary>The separator after the frozen columns, drawn heavier than <see cref="Separator"/> so that the frozen part reads as apart.</summary>
    public const string FrozenSeparator = " ┃ ";

    private const int SeparatorWidth = 3;

    /// <summary>Lays out the grid of the data.</summary>
    /// <param name="data">The cells: the columns, the rows delivered so far, and the way each one is drawn.</param>
    /// <param name="sampleRows">
    /// The rows whose values decide the widths, in any order, each below the data's row count; null for the first <see cref="WidthSampleRows"/>
    /// rows. A document whose wide values are further down can sample the rows it wants.
    /// </param>
    /// <param name="fixedWidth">
    /// An optional width source for zero-based columns. A supplied width is clamped to <see cref="MinColumnWidth"/> through
    /// <see cref="MaxColumnWidth"/> and skips measuring the header and cells. A null result measures the column as usual.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A sampled row is not one of the data's rows.</exception>
    public GridLayout(IGridData data, IReadOnlyList<int>? sampleRows = null, Func<int, int?>? fixedWidth = null)
    {
        Data = data;
        if (sampleRows is not null)
        {
            foreach (int row in sampleRows)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(row);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, data.RowCount);
            }
        }

        Widths = Enumerable.Range(0, data.ColumnCount)
            .Select(column => Math.Clamp(fixedWidth?.Invoke(column) ?? WidthOf(column, sampleRows), MinColumnWidth, MaxColumnWidth))
            .ToArray();
        RightAligned = AlignmentsOf(data);
    }

    /// <summary>Makes a layout from existing widths and reads the current alignment of each column.</summary>
    private GridLayout(GridLayout layout)
    {
        Data = layout.Data;
        Widths = layout.Widths;
        RightAligned = AlignmentsOf(Data);
    }

    /// <summary>Returns a new layout over the same data with the same widths and the current column alignments.</summary>
    public GridLayout Realigned() => new(this);

    /// <summary>Reads the alignment of each column from the data.</summary>
    private static bool[] AlignmentsOf(IGridData data) =>
        Enumerable.Range(0, data.ColumnCount).Select(data.IsRightAligned).ToArray();

    /// <summary>The cells the layout is over.</summary>
    public IGridData Data { get; }

    /// <summary>The number of columns.</summary>
    public int ColumnCount => Data.ColumnCount;

    /// <summary>The number of rows delivered.</summary>
    public int RowCount => Data.RowCount;

    /// <summary>The width of each column, in columns.</summary>
    public IReadOnlyList<int> Widths { get; }

    /// <summary>Whether each column is right-aligned: a numeric column.</summary>
    public IReadOnlyList<bool> RightAligned { get; }

    /// <summary>The width of the row-number digits: the digits of the row count, at least one.</summary>
    public int NumberWidth => Math.Max(1, RowCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);

    /// <summary>
    /// The width of the gutter before its space: the row-number digits, and one more column when the data has gutter marks
    /// (<see cref="IGridData.HasGutterMarks"/>). The gutter's whole width is this plus one.
    /// </summary>
    public int GutterWidth => NumberWidth + (Data.HasGutterMarks ? 1 : 0);

    /// <summary>Whether a cell is drawn dim: its style is <see cref="GridCellStyle.Dim"/> (NULL, for dbx).</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public bool IsDim(int row, int column) => Data.Style(row, column) == GridCellStyle.Dim;

    /// <summary>The text of a value in the grid, before it is fitted to its column: the data's text of the cell.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public string CellText(int row, int column) => Data.CellText(row, column);

    /// <summary>A cell fitted to its column: cut with an ellipsis when wider, padded to the column's width, right-aligned when numeric.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public string Cell(int row, int column) => Fit(CellText(row, column), Widths[column], RightAligned[column]);

    /// <summary>
    /// The display column, within <see cref="Cell"/>, where the dim tail of a cell starts (see <see cref="IGridData.DimFrom"/>), or -1 when the
    /// cell has no dim tail or the tail is cut off entirely. The tail's index is mapped through the cut: the text before it is measured as it is
    /// drawn, so a wide character before the index counts two columns. A cell cut with an ellipsis before the index has no dim tail; one cut
    /// with the ellipsis at or after it has the ellipsis in its dim tail. Padding is part of the tail when it follows it.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    public int DimColumn(int row, int column)
    {
        int from = Data.DimFrom(row, column);
        if (from < 0)
        {
            return -1;
        }

        string text = CellText(row, column);
        int width = Widths[column];
        string cut = TextWidth.Truncate(text, width);
        int cutWidth = TextWidth.Columns(cut);
        int offset = TextWidth.Columns(text[..Math.Min(from, text.Length)]);
        if (offset >= cutWidth)
        {
            return -1;
        }

        // The fitted text is the cut, padded on the left when right-aligned and on the right otherwise (see Fit).
        return RightAligned[column] ? Math.Max(0, width - cutWidth) + offset : offset;
    }

    /// <summary>The header of a column, fitted to its width.</summary>
    /// <param name="column">The column, zero-based.</param>
    public string Header(int column) => Fit(Data.Header(column), Widths[column], RightAligned[column]);

    /// <summary>
    /// The pieces of a line of the grid, cut to <paramref name="width"/> columns. The line is the gutter, then the frozen columns with their
    /// separators, then the columns from <paramref name="firstColumn"/> with their separators, as far as they fit. Between the frozen columns and
    /// the scrolling ones is <see cref="FrozenSeparator"/>, when there is a column to show after it. The header is drawn when
    /// <paramref name="row"/> is null.
    /// </summary>
    /// <param name="row">The row, zero-based, or null for the header.</param>
    /// <param name="firstColumn">The first column shown, after the frozen columns.</param>
    /// <param name="width">The width of the line in columns.</param>
    /// <param name="frozenColumns">The number of leading columns that are frozen, or 0 for none.</param>
    public IReadOnlyList<GridSegment> Segments(int? row, int firstColumn, int width, int frozenColumns = 0)
    {
        var segments = new List<GridSegment>();
        if (width <= 0)
        {
            return segments;
        }

        // The row number, then the mark column when the data has marks (a one-column mark; a wider one is drawn as a space), then a space.
        string number = row is { } r
            ? (r + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(NumberWidth)
            : new string(' ', NumberWidth);
        string mark = !Data.HasGutterMarks ? string.Empty
            : row is { } marked ? Fit(Data.GutterMark(marked) ?? " ", 1, right: false)
            : " ";
        string gutter = number + mark + " ";
        string shownGutter = TextWidth.Truncate(gutter, width);
        segments.Add(new GridSegment(0, -1, shownGutter));
        int x = TextWidth.Columns(shownGutter);
        int frozen = Math.Clamp(frozenColumns, 0, ColumnCount);
        int scrolled = Math.Max(firstColumn, frozen);
        int previous = -1;
        foreach (int column in Enumerable.Range(0, frozen).Concat(Enumerable.Range(scrolled, Math.Max(0, ColumnCount - scrolled))))
        {
            if (x >= width)
            {
                break;
            }

            // The separator before a column is the frozen one when the column is the first scrolled one after the frozen columns. A column
            // that starts the line has none.
            if (previous >= 0)
            {
                bool frozenBoundary = previous == frozen - 1;
                string separator = frozenBoundary ? FrozenSeparator : Separator;
                string shownSeparator = TextWidth.Columns(separator) <= width - x ? separator : TextWidth.Truncate(separator, width - x);
                segments.Add(new GridSegment(x, -1, shownSeparator, frozenBoundary ? frozen : column));
                x += TextWidth.Columns(shownSeparator);
                if (x >= width)
                {
                    break;
                }
            }

            string text = row is { } cellRow ? Cell(cellRow, column) : Header(column);
            string shown = TextWidth.Columns(text) <= width - x ? text : TextWidth.Truncate(text, width - x);
            segments.Add(new GridSegment(x, column, shown));
            x += TextWidth.Columns(shown);
            previous = column;
        }

        return segments;
    }

    /// <summary>The text of a line of the grid: the segments of <see cref="Segments"/> joined.</summary>
    /// <param name="row">The row, zero-based, or null for the header.</param>
    /// <param name="firstColumn">The first column shown, after the frozen columns.</param>
    /// <param name="width">The width of the line in columns.</param>
    /// <param name="frozenColumns">The number of leading columns that are frozen, or 0 for none.</param>
    public string Line(int? row, int firstColumn, int width, int frozenColumns = 0) =>
        string.Concat(Segments(row, firstColumn, width, frozenColumns).Select(segment => segment.Text));

    /// <summary>The result column at a position on the line, or null for the gutter, the separators and past the last column.</summary>
    /// <param name="x">The position on the line, in columns.</param>
    /// <param name="firstColumn">The first column shown, after the frozen columns.</param>
    /// <param name="width">The width of the line in columns.</param>
    /// <param name="frozenColumns">The number of leading columns that are frozen, or 0 for none.</param>
    public int? ColumnAt(int x, int firstColumn, int width, int frozenColumns = 0)
    {
        foreach (GridSegment segment in Segments(null, firstColumn, width, frozenColumns))
        {
            if (segment.Column >= 0 && x >= segment.X && x < segment.X + TextWidth.Columns(segment.Text))
            {
                return segment.Column;
            }
        }

        return null;
    }

    /// <summary>
    /// The number of columns a click on the separator at a position freezes, or null when the position is not on a separator. The separators are
    /// at the same positions on the header and on every row.
    /// </summary>
    /// <param name="x">The position on the line, in columns.</param>
    /// <param name="firstColumn">The first column shown, after the frozen columns.</param>
    /// <param name="width">The width of the line in columns.</param>
    /// <param name="frozenColumns">The number of leading columns that are frozen, or 0 for none.</param>
    public int? BoundaryAt(int x, int firstColumn, int width, int frozenColumns = 0)
    {
        foreach (GridSegment segment in Segments(null, firstColumn, width, frozenColumns))
        {
            if (segment.Boundary >= 0 && x >= segment.X && x < segment.X + TextWidth.Columns(segment.Text))
            {
                return segment.Boundary;
            }
        }

        return null;
    }

    /// <summary>
    /// Freezes the leading columns up to a count, or unfreezes them when the count is 0 or the columns are frozen to it already. Freezing
    /// starts the scrolling part right after the frozen columns, so the columns that had scrolled out of view to the left are frozen too. The
    /// cursor does not move.
    /// </summary>
    /// <param name="position">The position to change.</param>
    /// <param name="count">The number of leading columns to freeze, clamped to the number of columns.</param>
    public void ToggleFreeze(GridPosition position, int count)
    {
        ArgumentNullException.ThrowIfNull(position);
        int frozen = Math.Clamp(count, 0, ColumnCount);
        if (frozen == 0 || frozen == Math.Clamp(position.FrozenColumns, 0, ColumnCount))
        {
            position.FrozenColumns = 0;
            position.FirstColumn = 0;
            return;
        }

        position.FrozenColumns = frozen;
        position.FirstColumn = frozen;
    }

    /// <summary>Moves the cursor, keeping it on a row and a column that exist. Moves on an empty grid leave it at the first cell.</summary>
    /// <param name="position">The cursor and scroll position to move.</param>
    /// <param name="move">The move.</param>
    /// <param name="pageRows">The rows of a page, for <see cref="GridMove.PageUp"/> and <see cref="GridMove.PageDown"/>.</param>
    public void Move(GridPosition position, GridMove move, int pageRows)
    {
        ArgumentNullException.ThrowIfNull(position);
        int page = Math.Max(1, pageRows);
        int lastRow = Math.Max(0, RowCount - 1);
        int lastColumn = Math.Max(0, ColumnCount - 1);
        switch (move)
        {
            case GridMove.Up:
                position.Row--;
                break;
            case GridMove.Down:
                position.Row++;
                break;
            case GridMove.Left:
                position.Column--;
                break;
            case GridMove.Right:
                position.Column++;
                break;
            case GridMove.PageUp:
                position.Row -= page;
                break;
            case GridMove.PageDown:
                position.Row += page;
                break;
            case GridMove.FirstColumn:
                position.Column = 0;
                break;
            case GridMove.LastColumn:
                position.Column = lastColumn;
                break;
            case GridMove.FirstRow:
                position.Row = 0;
                break;
            case GridMove.LastRow:
                position.Row = lastRow;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(move), move, "The move is not known.");
        }

        position.Row = Math.Clamp(position.Row, 0, lastRow);
        position.Column = Math.Clamp(position.Column, 0, lastColumn);
    }

    /// <summary>
    /// Scrolls the position so that its cursor is shown in a view of <paramref name="width"/> by <paramref name="height"/>: the header takes the
    /// first row, and a column scrolls whole, so the cursor's column is shown in full when it fits. The frozen columns do not scroll: the
    /// scrolling part starts after them, and a cursor in a frozen column scrolls nothing.
    /// </summary>
    /// <param name="position">The position to scroll.</param>
    /// <param name="width">The width of the view in columns.</param>
    /// <param name="height">The height of the view in rows, including the header.</param>
    public void ScrollToCursor(GridPosition position, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(position);
        int rows = Math.Max(1, height - 1);
        if (position.Row < position.FirstRow)
        {
            position.FirstRow = position.Row;
        }
        else if (position.Row >= position.FirstRow + rows)
        {
            position.FirstRow = position.Row - rows + 1;
        }

        position.FirstRow = Math.Clamp(position.FirstRow, 0, Math.Max(0, RowCount - rows));

        // A cursor in a frozen column is shown whatever the scroll, so the scrolling part does not move for it; it only keeps its first column
        // past the frozen ones.
        int frozen = Math.Clamp(position.FrozenColumns, 0, ColumnCount);
        if (position.Column >= frozen && position.Column < position.FirstColumn)
        {
            position.FirstColumn = position.Column;
        }

        position.FirstColumn = Math.Max(position.FirstColumn, frozen);
        while (position.FirstColumn < position.Column && !Fits(position.FirstColumn, position.Column, width, frozen))
        {
            position.FirstColumn++;
        }
    }

    // Whether the column ends within the width when the scrolling part starts at the first column, after the frozen columns.
    private bool Fits(int firstColumn, int column, int width, int frozen)
    {
        int x = GutterWidth + 1;
        for (int c = 0; c < frozen; c++)
        {
            x += Widths[c] + SeparatorWidth;
        }

        for (int c = firstColumn; c < column; c++)
        {
            x += Widths[c] + SeparatorWidth;
        }

        return x + Widths[column] <= width;
    }

    /// <summary>Measures the widest text in a column's header and sampled rows.</summary>
    private int WidthOf(int column, IReadOnlyList<int>? sampleRows)
    {
        int width = TextWidth.Columns(Data.Header(column));
        if (sampleRows is not null)
        {
            foreach (int row in sampleRows)
            {
                width = Math.Max(width, TextWidth.Columns(CellText(row, column)));
            }
        }
        else
        {
            int sample = Math.Min(RowCount, WidthSampleRows);
            for (int row = 0; row < sample; row++)
            {
                width = Math.Max(width, TextWidth.Columns(CellText(row, column)));
            }
        }

        return width;
    }

    /// <summary>
    /// Fits text to a width: cut with an ellipsis when wider, then padded with spaces on the left when right-aligned, otherwise on the right.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="width">The width in columns.</param>
    /// <param name="right">True to right-align.</param>
    public static string Fit(string text, int width, bool right)
    {
        string cut = TextWidth.Truncate(text, width);
        string padding = new(' ', Math.Max(0, width - TextWidth.Columns(cut)));
        return right ? padding + cut : cut + padding;
    }

}
