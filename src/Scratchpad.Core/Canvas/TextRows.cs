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
/// <param name="SourceEnd">The offset after the source of the expansion it ends, or -1.</param>
/// <param name="Link">The destination of the link that the character is in, or null.</param>
internal readonly record struct Glyph(string Text, int Width, CellStyle Style, int Offset, string? Color = null, int SourceEnd = -1, string? Link = null);

/// <summary>One shown row of a text. A source row has one glyph for every place the caret can be on it.</summary>
/// <param name="Glyphs">The glyphs from the left.</param>
/// <param name="Width">The sum of their widths.</param>
/// <param name="IsRule">Whether the row is a thematic break, which is as wide as the block.</param>
internal sealed record TextRow(Glyph[] Glyphs, int Width, bool IsRule = false)
{
    /// <summary>Where the caret goes on a row that shows no character of its source line.</summary>
    public (int Offset, int Column)? Blank { get; init; }

    public static TextRow Empty { get; } = new([], 0);
}

/// <summary>The shown rows of one text.</summary>
internal sealed class TextRows
{
    private readonly int[] _firstOffsets;
    private readonly int[] _virtualBoundaries;

    /// <summary>The row and column of the caret at every offset of a formatted text; null for source rows.</summary>
    private readonly (int Row, int Column)[]? _stops;

    /// <param name="rows">The rows.</param>
    /// <param name="virtualBoundaries">The offsets around hidden markup where the caret also stops.</param>
    /// <param name="formatted">The text that formatted rows show, or null for source rows.</param>
    public TextRows(TextRow[] rows, int[]? virtualBoundaries = null, string? formatted = null)
    {
        Rows = rows;
        _stops = formatted is null ? null : Stops(rows, formatted);
        _virtualBoundaries = virtualBoundaries ?? [];
        foreach (TextRow row in rows)
        {
            Width = Math.Max(Width, row.IsRule ? 0 : row.Width);
        }

        _firstOffsets = [.. rows.Select(row => row.Glyphs.Length > 0 ? row.Glyphs[0].Offset : -1)];
    }

    private TextRows(TextRows source, TextRow[] rows, (int Row, int Column)[] stops, int width)
    {
        Rows = rows;
        Width = width;
        _stops = stops;
        _virtualBoundaries = source._virtualBoundaries;
        _firstOffsets = [.. rows.Select(row => row.Glyphs.Length > 0 ? row.Glyphs[0].Offset : -1)];
    }

    /// <summary>
    /// The place of each offset: at the first character from it on that its source line shows, else at the end of that line's
    /// last row. A line that shows nothing has the row that is blank for it, or else the place before it.
    /// </summary>
    private static (int Row, int Column)[] Stops(TextRow[] rows, string text)
    {
        List<int> starts = LineStarts(text);
        var shown = starts.Select(_ => new List<(int Offset, int Row, int Column, int End)>()).ToArray();
        var blank = new (int Row, int Column)?[starts.Count];
        for (int row = 0; row < rows.Length; row++)
        {
            int column = 0;
            foreach (Glyph glyph in rows[row].Glyphs)
            {
                if (glyph.Offset >= 0 && glyph.Offset <= text.Length)
                {
                    // A blank that stands for the line break does not move the end of the line.
                    bool breaks = glyph.Offset == text.Length || text[glyph.Offset] == '\n';
                    shown[LineAt(starts, glyph.Offset)].Add((glyph.Offset, row, column, breaks ? column : column + glyph.Width));
                }

                column += glyph.Width;
            }

            if (rows[row].Blank is var (offset, at))
            {
                blank[LineAt(starts, offset)] = (row, at);
            }
        }

        var stops = new (int Row, int Column)[text.Length + 1];
        // Hidden lines before the first text are at its start.
        var first = shown.Select((glyphs, line) => (Glyphs: glyphs, Blank: blank[line])).FirstOrDefault(line => line.Glyphs.Count > 0 || line.Blank is not null);
        (int Row, int Column) before = first.Blank ?? (first.Glyphs is { Count: > 0 } opening ? (opening[0].Row, opening[0].Column) : (0, 0));
        for (int line = 0; line < starts.Count; line++)
        {
            var glyphs = shown[line].OrderBy(glyph => glyph.Offset).ToList();
            // A row that is blank for the line says where it ends: a number or task box before it is not the line's text.
            (int Row, int Column) end = blank[line] ?? before;
            if (blank[line] is null && glyphs.Count > 0)
            {
                int last = glyphs.Max(glyph => glyph.Row);
                end = (last, glyphs.Where(glyph => glyph.Row == last).Max(glyph => glyph.End));
            }

            int next = 0;
            int until = line + 1 < starts.Count ? starts[line + 1] : text.Length + 1;
            for (int offset = starts[line]; offset < until; offset++)
            {
                while (next < glyphs.Count && glyphs[next].Offset < offset) next++;
                if (next == glyphs.Count)
                {
                    stops[offset] = end;
                    continue;
                }

                // What a wrap left out is at the end of the row before it.
                var glyph = glyphs[next];
                stops[offset] = next > 0 && glyph.Offset > offset && glyphs[next - 1].Row < glyph.Row
                    ? (glyphs[next - 1].Row, glyphs[next - 1].End)
                    : (glyph.Row, glyph.Column);
            }

            before = end;
        }

        return stops;
    }

    public static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (int index = text.IndexOf('\n'); index >= 0; index = text.IndexOf('\n', index + 1))
        {
            starts.Add(index + 1);
        }

        return starts;
    }

    public static int LineAt(List<int> starts, int offset)
    {
        int index = starts.BinarySearch(offset);
        return index >= 0 ? index : ~index - 1;
    }

    public TextRow[] Rows { get; }

    /// <summary>The width of the widest row, rules left out.</summary>
    public int Width { get; }

    public int Count => Rows.Length;

    /// <summary>The row and column of the caret at an offset.</summary>
    public (int Row, int Column) PositionOf(int offset)
    {
        if (_stops is not null)
        {
            return _stops[Math.Clamp(offset, 0, _stops.Length - 1)];
        }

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

        if (Rows[row].Blank is var (blank, _))
        {
            return blank;
        }

        if (last < 0)
        {
            // A row that shows no text stands for what is before it.
            int before = _stops is null ? -1 : Array.FindLastIndex(_stops, stop => stop.Row < row);
            return before < 0 ? 0 : before;
        }

        int end = text.IndexOf('\n', Math.Min(last, text.Length));
        end = end < 0 ? text.Length : end;

        // The line can go on in the next row.
        int next = Rows.Skip(row + 1).SelectMany(below => below.Glyphs).Select(glyph => glyph.Offset)
            .FirstOrDefault(offset => offset > last, -1);
        return next >= 0 && next <= end && next < text.Length && text[next] != '\n'
            ? (lastEnd >= 0 ? lastEnd : Graphemes.Next(text, last))
            : end;
    }

    /// <summary>The row, or else the first one after it in a direction, where the caret can be.</summary>
    public int StopRow(int row, int step)
    {
        for (int at = row; at >= 0 && at < Count; at += step)
        {
            if (_stops is null || _stops.Any(stop => stop.Row == at))
            {
                return at;
            }
        }

        return row;
    }

    public int FirstOffset(int row) => Math.Max(0, _firstOffsets[row]);

    public int LastOffset(int row) => Rows[row].Glyphs.Length == 0 ? 0 : Rows[row].Glyphs[^1].Offset;

    /// <summary>
    /// Room for the caret at the end of every line of a formatted text: a column after the widest line, and a row of its own
    /// after a line that fills its row.
    /// </summary>
    public TextRows WithCaretRoom(string text, int width)
    {
        var rows = Rows.ToList();
        var stops = _stops!.ToArray();
        int[] ends = [.. Enumerable.Range(0, stops.Length).Where(offset => offset == text.Length || text[offset] == '\n')];
        foreach (int end in ends.Reverse())
        {
            (int row, int column) = stops[end];
            if (column < width) continue;
            rows.Insert(row + 1, TextRow.Empty with { Blank = (end, 0) });
            for (int offset = 0; offset < stops.Length; offset++)
            {
                if (stops[offset] == (row, column)) stops[offset] = (row + 1, 0);
                else if (stops[offset].Row > row) stops[offset].Row++;
            }
        }

        int room = Math.Max(Width, Math.Min(width, ends.Max(end => stops[end].Column) + 1));
        return new TextRows(this, [.. rows], stops, room);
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
