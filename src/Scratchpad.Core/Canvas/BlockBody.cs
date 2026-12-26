using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>A text of a block in its content: where it starts and its rows.</summary>
/// <param name="Left">The first column of the text in the content.</param>
/// <param name="Top">The first row in the content.</param>
/// <param name="Rows">The rows.</param>
internal readonly record struct BodyUnit(int Left, int Top, TextRows Rows);

/// <summary>
/// The content of a block in its own columns and rows, without border and scrolling, and the size of the block that follows.
/// </summary>
internal sealed class BlockBody
{
    private BlockBody()
    {
    }

    public required PadBlock Block { get; init; }

    /// <summary>The block on the canvas, with its border.</summary>
    public PadRect Rect { get; private set; }

    /// <summary>The columns of the content, which can be more than the block shows.</summary>
    public int Width { get; private init; }

    public int Height { get; private init; }

    /// <summary>The rows of a text block.</summary>
    public TextRows? Text { get; private init; }

    /// <summary>The items of a list: where each starts and its rows.</summary>
    public BodyUnit[] Items { get; private init; } = [];

    /// <summary>The first column of each grid column, and its width.</summary>
    public int[] ColumnLefts { get; private init; } = [];

    public int[] ColumnWidths { get; private init; } = [];

    /// <summary>The first row of each grid row, and its height.</summary>
    public int[] RowTops { get; private init; } = [];

    public int[] RowHeights { get; private init; } = [];

    /// <summary>The cells of a grid, row by row.</summary>
    public TextRows[] Cells { get; private init; } = [];

    /// <summary>The place whose source is shown, or null.</summary>
    public TextPlace? Inside { get; private init; }

    public TextPlace? Focus { get; private init; }

    public BodyUnit Unit(TextPlace place) => place.Kind switch
    {
        TextPlaceKind.Whole => new BodyUnit(0, 0, Text!),
        TextPlaceKind.Item => Items[place.Row],
        _ => new BodyUnit(ColumnLefts[place.Column], RowTops[place.Row], Cells[(place.Row * ColumnWidths.Length) + place.Column]),
    };

    /// <summary>The item on a row of a list.</summary>
    public int ItemAt(int row)
    {
        int low = 0;
        int high = Items.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            (low, high) = Items[middle].Top <= row ? (middle, high) : (low, middle - 1);
        }

        return low;
    }

    /// <summary>
    /// Lays a block out. The text at <paramref name="inside"/> shows its source, the others are formatted.
    /// </summary>
    public static BlockBody Lay(PadBlock block, FormattedText formatted, TextPlace? inside, TextPlace? focus = null)
    {
        int inner = block.Width is { } given ? given - 2 : FormattedText.Unbounded;
        BlockBody body = block switch
        {
            TextBlock text => LayText(text, formatted, inside, inner, focus),
            ListBlock list => LayList(list, formatted, inside, inner, focus),
            _ => LayGrid((GridBlock)block, formatted, inside, focus),
        };

        int caption = block.Caption is null ? 0 : CaptionWidth(block.Caption) + 4;
        int width = block.Width ?? Math.Clamp(Math.Max(body.Width + 2, caption), PadLimits.MinSize, PadLimits.MaxSize);
        int height = block.Height ?? Math.Max(PadLimits.MinSize, body.Height + 2);
        body.Rect = new PadRect(block.X, block.Y, width, height);
        return body;
    }

    private static int CaptionWidth(string caption) => Canvas.Graphemes.Of(caption).Sum(grapheme => TextRows.Shown(grapheme).Width);

    private static BlockBody LayText(TextBlock block, FormattedText formatted, TextPlace? inside, int inner, TextPlace? focus)
    {
        TextRows rows = inside is null
            ? formatted.Get(FormattedKind.Block, block.Content, inner, focus == TextPlace.Whole)
            : formatted.Source(FormattedKind.Block, block.Content, inner);
        if (focus == TextPlace.Whole && inside is null) rows = rows.WithCaretRoom(block.Content, inner);
        return new BlockBody { Block = block, Text = rows, Width = rows.Width, Height = Math.Max(1, rows.Count), Inside = inside, Focus = focus };
    }

    private static BlockBody LayList(ListBlock block, FormattedText formatted, TextPlace? inside, int inner, TextPlace? focus)
    {
        var items = new BodyUnit[block.Items.Length];
        int top = 0;
        int width = 0;
        for (int index = 0; index < items.Length; index++)
        {
            ListItem item = block.Items[index];

            // The indentation leaves room for the marker and a column of text.
            int indent = Math.Min(2 * Math.Min(item.Level, PadLimits.MaxSize / 4), Math.Max(0, inner - 3));
            int room = Math.Max(1, inner - indent - 2);
            TextRows rows = inside == TextPlace.Item(index)
                ? formatted.Source(FormattedKind.Item, item.Text, room)
                : formatted.Get(FormattedKind.Item, item.Text, room, focus == TextPlace.Item(index));
            if (focus == TextPlace.Item(index) && inside is null) rows = rows.WithCaretRoom(item.Text, room);
            items[index] = new BodyUnit(indent + 2, top, rows);
            top += Math.Max(1, rows.Count);
            width = Math.Max(width, indent + 2 + rows.Width);
        }

        return new BlockBody { Block = block, Items = items, Width = width, Height = Math.Max(1, top), Inside = inside, Focus = focus };
    }

    private static BlockBody LayGrid(GridBlock block, FormattedText formatted, TextPlace? inside, TextPlace? focus)
    {
        int columns = block.ColumnWidths.Length;
        int count = block.Rows.Length;
        var cells = new TextRows[count * columns];
        var widths = new int[columns];
        var heights = new int[count];
        for (int column = 0; column < columns; column++)
        {
            widths[column] = block.ColumnWidths[column] ?? 1;
        }

        for (int row = 0; row < count; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int room = block.ColumnWidths[column] ?? FormattedText.Unbounded;
                string text = block.Rows[row][column];
                TextRows rows = inside == TextPlace.Cell(row, column)
                    ? formatted.Source(FormattedKind.Cell, text, room)
                    : formatted.Get(FormattedKind.Cell, text, room, focus == TextPlace.Cell(row, column));
                if (focus == TextPlace.Cell(row, column) && inside is null) rows = rows.WithCaretRoom(text, room);
                cells[(row * columns) + column] = rows;
                heights[row] = Math.Max(Math.Max(1, heights[row]), rows.Count);
                if (block.ColumnWidths[column] is null)
                {
                    widths[column] = Math.Max(widths[column], rows.Width);
                }
            }
        }

        var lefts = new int[columns];
        for (int column = 1; column < columns; column++)
        {
            lefts[column] = lefts[column - 1] + widths[column - 1] + 1;
        }

        var tops = new int[count];
        for (int row = 1; row < count; row++)
        {
            tops[row] = tops[row - 1] + heights[row - 1] + 1;
        }

        return new BlockBody
        {
            Block = block,
            Cells = cells,
            ColumnLefts = lefts,
            ColumnWidths = widths,
            RowTops = tops,
            RowHeights = heights,
            Width = lefts[^1] + widths[^1],
            Height = count == 0 ? 1 : tops[^1] + heights[^1],
            Inside = inside,
            Focus = focus,
        };
    }
}
