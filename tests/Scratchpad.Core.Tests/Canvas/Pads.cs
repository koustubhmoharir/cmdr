using System.Collections.Immutable;
using System.Text;
using Scratchpad.Core.Canvas;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Makes editors for tests and draws their layouts as text.</summary>
internal static class Pads
{
    public static PadEditor Open(params PadBlock[] blocks)
    {
        Pad pad = Pad.Empty("\n");
        foreach (PadBlock block in blocks)
        {
            pad = pad.Add(block);
        }

        return new PadEditor(pad);
    }

    public static TextBlock Text(string content, int x = 0, int y = 0, int? w = null, int? h = null, string? caption = null) =>
        new() { Content = content, X = x, Y = y, Width = w, Height = h, Caption = caption };

    public static ListBlock List(int x, int y, params (int Level, string Text)[] items) =>
        new() { X = x, Y = y, Items = [.. items.Select(item => new ListItem(item.Level, item.Text))] };

    public static GridBlock Grid(int x, int y, int?[] widths, bool header, params string[][] rows) => new()
    {
        X = x,
        Y = y,
        ColumnWidths = [.. widths],
        HasHeader = header,
        Rows = [.. rows.Select(row => row.ToImmutableArray())],
    };

    /// <summary>A region of the canvas as lines of text, without the blanks at their ends.</summary>
    public static string Picture(PadEditor editor, int x, int y, int width, int height)
    {
        var canvas = new string[height, width];
        foreach (PadBlockView block in editor.Layout.Blocks)
        {
            for (int row = 0; row < block.Rect.Height; row++)
            {
                int line = block.Rect.Y + row - y;
                if (line < 0 || line >= height)
                {
                    continue;
                }

                int column = block.Rect.X - x;
                foreach (PadCell cell in block.Row(row))
                {
                    for (int part = 0; part < cell.Width; part++, column++)
                    {
                        if (column >= 0 && column < width)
                        {
                            canvas[line, column] = part > 0 ? string.Empty : cell.Text;
                        }
                    }
                }
            }
        }

        var lines = new List<string>();
        for (int line = 0; line < height; line++)
        {
            var text = new StringBuilder();
            for (int column = 0; column < width; column++)
            {
                text.Append(canvas[line, column] ?? " ");
            }

            lines.Add(text.ToString().TrimEnd());
        }

        return string.Join('\n', lines);
    }

    /// <summary>Enter once more, from an item or cell into its text.</summary>
    public static PadEditor IntoText(this PadEditor editor)
    {
        Assert.True(editor.Enter());
        return editor;
    }

    /// <summary>The first block's picture.</summary>
    public static string Picture(PadEditor editor)
    {
        PadRect rect = editor.Layout.Blocks[0].Rect;
        return Picture(editor, rect.X, rect.Y, rect.Width, rect.Height);
    }

    public static string Lines(params string[] lines) => string.Join('\n', lines);

    /// <summary>The source of the blocks, without the header.</summary>
    public static string Source(PadEditor editor) => editor.Pad.Text[editor.Pad.Header.Length..].TrimEnd('\n');

    public static CanvasCursor At(int x, int y) => new(new PadPoint(x, y));

    /// <summary>Moves the cursor from anywhere to a block's content, by the outline and Enter.</summary>
    public static PadEditor Into(this PadEditor editor, int block = 0)
    {
        Assert.True(editor.GoTo(editor.Pad.Blocks[block].Id));
        Assert.True(editor.Enter());
        return editor;
    }
}
