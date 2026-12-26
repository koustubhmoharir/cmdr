using System.Globalization;
using Mdedit.Core.Render;
using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>A piece of a shown row: a grapheme cluster, or the blanks of a tab.</summary>
/// <param name="Text">What is drawn; a blank for a tab.</param>
/// <param name="Width">The columns it takes.</param>
/// <param name="Style">The look.</param>
/// <param name="Offset">The offset of the source character; -1 for what a formatted text shows without one.</param>
/// <param name="Color">The name of its colour combination (see <see cref="PadTextColors"/>), or null.</param>
internal readonly record struct Glyph(string Text, int Width, CellStyle Style, int Offset, string? Color = null, int SourceEnd = -1);

/// <summary>One shown row of a text. A source row has one glyph for every place the caret can be on it.</summary>
/// <param name="Glyphs">The glyphs from the left.</param>
/// <param name="Width">The sum of their widths.</param>
/// <param name="IsRule">Whether the row is a thematic break, which is as wide as the block.</param>
internal sealed record TextRow(Glyph[] Glyphs, int Width, bool IsRule = false)
{
    public static TextRow Empty { get; } = new([], 0);
}

/// <summary>The shown rows of one text.</summary>
internal sealed class TextRows
{
    private readonly int[] _firstOffsets;
    private readonly int[] _virtualBoundaries;

    public TextRows(TextRow[] rows, int[]? virtualBoundaries = null)
    {
        Rows = rows;
        _virtualBoundaries = virtualBoundaries ?? [];
        foreach (TextRow row in rows)
        {
            Width = Math.Max(Width, row.IsRule ? 0 : row.Width);
        }

        _firstOffsets = [.. rows.Select(row => row.Glyphs.Length > 0 ? row.Glyphs[0].Offset : -1)];
    }

    public TextRow[] Rows { get; }

    /// <summary>The width of the widest row, rules left out.</summary>
    public int Width { get; }

    public int Count => Rows.Length;

    /// <summary>The row and column of the caret at an offset of source rows.</summary>
    public (int Row, int Column) PositionOf(int offset)
    {
        int foundRow = 0;
        int foundColumn = 0;
        for (int row = 0; row < Rows.Length; row++)
        {
            int column = 0;
            foreach (Glyph glyph in Rows[row].Glyphs)
            {
                if (glyph.Offset >= 0 && glyph.Offset >= offset)
                {
                    if (row > 0 && column == 0 && glyph.Offset > offset)
                    {
                        return (foundRow, foundColumn);
                    }

                    return (row, column);
                }

                column += glyph.Width;
            }

            foundRow = row;
            foundColumn = column;
        }

        return (foundRow, foundColumn);
    }

    /// <summary>The offset of the caret on a row at a column, or before it: the last glyph that starts at or before it.</summary>
    public int OffsetAt(int row, int column)
    {
        int offset = _firstOffsets[row];
        int at = 0;
        foreach (Glyph glyph in Rows[row].Glyphs)
        {
            if (at > column)
            {
                break;
            }

            offset = glyph.Offset;
            at += glyph.Width;
        }

        return offset;
    }

    /// <summary>The offset at a row and column of source rows; above them the start and below them the end of the text.</summary>
    public int SourceOffsetAt(int row, int column, int length) =>
        row < 0 ? 0 : row >= Count ? length : OffsetAt(row, column);

    /// <summary>
    /// The offset in the source of what formatted rows show at a row and column. Right of the last character of a line it is
    /// the end of the line, its markup included.
    /// </summary>
    public int FormattedOffsetAt(int row, int column, string text)
    {
        if (row < 0 || text.Length == 0)
        {
            return 0;
        }

        if (row >= Count)
        {
            return text.Length;
        }

        int at = 0;
        int last = -1;
        int lastEnd = -1;
        foreach (Glyph glyph in Rows[row].Glyphs)
        {
            at += glyph.Width;
            if (glyph.Offset >= 0)
            {
                if (at > column)
                {
                    return glyph.Offset;
                }

                last = glyph.Offset;
                lastEnd = glyph.SourceEnd;
            }
        }

        int next = Rows.Skip(row + 1).SelectMany(below => below.Glyphs).Select(glyph => glyph.Offset).FirstOrDefault(offset => offset >= 0, -1);
        if (last < 0)
        {
            // An empty row is the line before the next text.
            return next <= 0 ? text.Length : Math.Max(0, text.LastIndexOf('\n', Math.Min(next, text.Length) - 1));
        }

        int end = text.IndexOf('\n', Math.Min(last, text.Length));
        end = end < 0 ? text.Length : end;

        // The line can go on in the next row.
        return next >= 0 && next <= end ? (lastEnd >= 0 ? lastEnd : Graphemes.Next(text, last)) : end;
    }

    public int FirstOffset(int row) => Math.Max(0, _firstOffsets[row]);

    public int LastOffset(int row) => Rows[row].Glyphs.Length == 0 ? 0 : Rows[row].Glyphs[^1].Offset;

    /// <summary>Adds a place for the caret at the end of a formatted text.</summary>
    public TextRows WithCaretRoom(string text, int width)
    {
        var rows = Rows.ToList();
        if (rows.Count == 0) rows.Add(TextRow.Empty);
        TextRow last = rows[^1];
        var caret = new Glyph(" ", 1, new CellStyle(StyleRole.Body), text.Length);
        if (last.Width >= width)
        {
            rows.Add(new TextRow([caret], 1));
        }
        else
        {
            rows[^1] = last with { Glyphs = [.. last.Glyphs, caret], Width = last.Width + 1 };
        }

        return new TextRows([.. rows], _virtualBoundaries);
    }

    /// <summary>Source boundaries on either side of visible characters, including both sides of hidden markup.</summary>
    public int NextBoundary(string text, int offset, bool forward)
    {
        int result = forward ? text.Length : 0;
        void Consider(int value)
        {
            if (forward ? value > offset && value < result : value < offset && value > result)
                result = value;
        }

        foreach (int boundary in _virtualBoundaries) Consider(boundary);
        foreach (var (start, end) in VisibleRanges(text))
        {
            Consider(start);
            Consider(end);
        }
        return result;
    }

    /// <summary>Moves across one visible grapheme, skipping any markup between it and the caret.</summary>
    public int VisibleStep(string text, int offset, bool forward)
    {
        int result = forward ? text.Length : 0;
        bool found = false;
        foreach ((int start, int end) in VisibleRanges(text))
        {
            if (forward && end > offset && (!found || end < result))
            {
                result = end;
                found = true;
            }
            else if (!forward && start < offset && (!found || start > result))
            {
                result = start;
                found = true;
            }
        }

        return found ? result : offset;
    }

    /// <summary>Whether two source positions have a visible character between them.</summary>
    public bool HasVisibleBetween(string text, int first, int second)
    {
        int low = Math.Min(first, second);
        int high = Math.Max(first, second);
        return VisibleRanges(text).Any(range => range.Start < high && range.End > low);
    }

    private IEnumerable<(int Start, int End)> VisibleRanges(string text)
    {
        foreach (Glyph glyph in Rows.SelectMany(row => row.Glyphs))
        {
            if (glyph.Offset >= 0 && glyph.Offset < text.Length)
            {
                yield return (glyph.Offset, glyph.SourceEnd >= 0 ? glyph.SourceEnd : Graphemes.Next(text, glyph.Offset));
            }
        }

        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n') yield return (index, index + 1);
        }
    }

    /// <summary>
    /// The source of a text in rows of at most a width: words stay whole where they can, with the blank after them. Every
    /// line ends with a blank glyph, the place of the caret after its last character.
    /// </summary>
    public static TextRows Source(string text, int width)
    {
        var style = new CellStyle(StyleRole.Body);
        var rows = new List<TextRow>();
        var row = new List<Glyph>();
        int column = 0;

        void Break()
        {
            rows.Add(new TextRow([.. row], column));
            row.Clear();
            column = 0;
        }

        // A tab is as wide as the way to the next multiple of 4, which depends on where it is put.
        void Place(int offset, string grapheme)
        {
            (string shown, int size) = Shown(grapheme);
            if (grapheme == "\t")
            {
                size = 4 - (column % 4);
            }

            if (column > 0 && column + size > width)
            {
                Break();
                if (grapheme == "\t")
                {
                    size = 4;
                }
            }

            if (grapheme == "\t")
            {
                size = Math.Min(size, Math.Max(1, width - column));
            }

            row.Add(new Glyph(shown, size, style, offset));
            column += size;
        }

        var word = new List<(int Offset, string Grapheme)>();
        int wordWidth = 0;
        int index = 0;
        while (true)
        {
            bool atEnd = index >= text.Length;
            bool lineEnd = atEnd || text[index] == '\n';
            int length = lineEnd ? 1 : StringInfo.GetNextTextElementLength(text.AsSpan(index));
            string grapheme = lineEnd ? " " : text.Substring(index, length);
            bool blank = lineEnd || grapheme is " " or "\t";
            if (!blank)
            {
                word.Add((index, grapheme));
                wordWidth += Shown(grapheme).Width;
                index += length;
                continue;
            }

            // The word and the blank after it go to the next row together.
            if (column > 0 && column + wordWidth + 1 > width)
            {
                Break();
            }

            foreach ((int offset, string part) in word)
            {
                Place(offset, part);
            }

            Place(index, grapheme);
            word.Clear();
            wordWidth = 0;
            if (lineEnd)
            {
                Break();
            }

            if (atEnd)
            {
                return new TextRows([.. rows]);
            }

            index += length;
        }
    }

    /// <summary>What is drawn for a grapheme of a text, and how wide it is.</summary>
    public static (string Text, int Width) Shown(string grapheme)
    {
        char first = grapheme[0];
        if (first == '\t')
        {
            return (" ", 1);
        }

        if (first < ' ')
        {
            return (((char)(0x2400 + first)).ToString(), 1);
        }

        if (first == '\u007f')
        {
            return ("\u2421", 1);
        }

        if (first is >= '\u0080' and <= '\u009f')
        {
            return ("\u2426", 1);
        }

        if (first is '\u2028' or '\u2029')
        {
            return ("\u2424", 1);
        }

        int width = DisplayWidth.OfGrapheme(grapheme);

        // A character without width gets a column, so that the caret can stand on both sides of it.
        return width == 0 ? (" " + grapheme, 1) : (grapheme, width);
    }
}
