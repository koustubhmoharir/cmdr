using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>
/// What Enter and Shift+Enter share between Markdown and AsciiDoc: where a block's source splits, the marks that close and reopen the formats
/// around the split, and the reading of the result.
/// </summary>
internal static class BlockSplit
{
    /// <summary>
    /// A split: the source in <c>[From, To)</c> is replaced by <paramref name="Before"/>, the new block's separator and prefix, and
    /// <paramref name="After"/>.
    /// </summary>
    /// <param name="From">Where the first block's text ends.</param>
    /// <param name="Before">The closing marks of the formats that are split, and the spaces that stay with the first block.</param>
    /// <param name="After">The spaces that stay with the new block, and the marks that reopen the formats.</param>
    /// <param name="To">Where the new block's text starts.</param>
    public readonly record struct Cut(int From, string Before, string After, int To)
    {
        /// <summary>The offset of the caret in <see cref="After"/> and the source that follows it.</summary>
        /// <param name="at">The offset the split was asked for.</param>
        public int Caret(int at) => After.Length + Math.Max(0, at - To);
    }

    /// <summary>A line break inside a block: its marker starts at <see cref="From"/> and the next line's text at <see cref="To"/>.</summary>
    /// <param name="From">The end of the line's own text.</param>
    /// <param name="To">The start of the next line's text, after its prefix.</param>
    /// <param name="Hard">Whether the break has a hard break's marker.</param>
    public readonly record struct Break(int From, int To, bool Hard);

    private static bool Splittable(InlineSpanKind kind) => kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis
        or InlineSpanKind.Strikethrough or InlineSpanKind.Highlight or InlineSpanKind.Code;

    private static IEnumerable<(InlineSpanKind Kind, int Start, int Inner, int InnerEnd, int End)> Spans(RenderBlock block) =>
        block.InlineSpans.Select(s => (s.Kind, block.Start + s.OuterStart, block.Start + s.InnerStart, block.Start + s.InnerEnd,
            block.Start + s.OuterEnd)).OrderBy(s => s.Item5 - s.Item2);

    // The spans with the marks that go on both sides of a split: in AsciiDoc the + of a literal code span are two of them.
    private static IEnumerable<(InlineSpanKind Kind, int Start, int Inner, int InnerEnd, int End)> Spans(string text, RenderBlock block,
        bool markdown)
    {
        var spans = Spans(block).ToList();
        if (markdown) return spans;
        foreach (var code in spans.Where(s => s.Kind == InlineSpanKind.Code && s.InnerEnd - s.Inner > 2 && text[s.Inner] == '+' &&
            text[s.InnerEnd - 1] == '+').ToArray())
        {
            spans.RemoveAll(s => s.Kind == InlineSpanKind.Other && s.Start == code.Inner && s.End == code.InnerEnd);
            spans[spans.IndexOf(code)] = (code.Kind, code.Start, code.Inner + 1, code.InnerEnd - 1, code.End);
        }
        return spans;
    }

    /// <summary>
    /// The place a split or break at <paramref name="at"/> is written: a format with nothing but spaces on one side of the place stays whole on
    /// the other side. Null when the place is inside a link, a macro or other markup that cannot be split.
    /// </summary>
    public static int? Point(string text, RenderBlock block, int at, bool markdown)
    {
        var formats = Spans(text, block, markdown).Where(s => Splittable(s.Kind)).ToArray();
        bool Blank(int from, int to) => to <= from || text.AsSpan(from, to - from).IndexOfAnyExcept(' ') < 0;
        for (bool moved = true; moved;)
        {
            moved = false;
            foreach (var s in formats.Where(s => s.Start < at && at < s.End))
            {
                int to = Blank(s.Inner, at) ? s.Start : Blank(at, s.InnerEnd) ? s.End : at;
                moved |= to != at;
                at = to;
            }
        }

        return Spans(text, block, markdown).Any(s => !Splittable(s.Kind) && s.Start < at && at < s.End) ? null : at;
    }

    /// <summary>The line break of a block that <paramref name="at"/> stands at, on either side of it, or null.</summary>
    public static Break? LineBreakAt(RenderDocument doc, RenderBlock block, int at, bool markdown)
    {
        string text = doc.Text;
        for (int newline = text.IndexOf('\n', block.Start); newline >= 0 && newline < block.End; newline = text.IndexOf('\n', newline + 1))
        {
            int end = newline > 0 && text[newline - 1] == '\r' ? newline - 1 : newline;
            int words = end;
            while (words > block.Start && text[words - 1] == ' ') words--;
            int marker = end;
            if (markdown)
            {
                int slash = end;
                while (slash > block.Start && text[slash - 1] == '\\') slash--;
                if ((end - slash) % 2 == 1) marker = end - 1;
                else if (end - words >= 2) marker = words;
            }
            else if (end - block.Start >= 2 && text.AsSpan(end - 2, 2) is " +")
            {
                marker = end - 2;
            }

            var next = block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped && block.Start + cell.Offset > newline)
                .Select(cell => block.Start + cell.Offset).DefaultIfEmpty(-1).Min();
            int low = marker;
            while (low > block.Start && text[low - 1] == ' ') low--;
            if (next < 0 || at < low || at > next) continue;
            int to = EditSite.EscapeStart(doc, block, next);
            foreach (var span in Spans(block))
            {
                if (span.Inner == to && span.Start > newline) to = span.Start;
            }

            return new(marker, to, marker < end);
        }

        return null;
    }

    /// <summary>The split of a block at <paramref name="at"/>, or null where it cannot be split.</summary>
    public static Cut? At(RenderDocument doc, RenderBlock block, int at, bool markdown)
    {
        string text = doc.Text;
        int from, to, point;
        if (LineBreakAt(doc, block, at, markdown) is { } line)
        {
            (from, to, point) = (line.From, line.To, -1);
        }
        else if (Point(text, block, at, markdown) is { } place)
        {
            from = to = point = place;
        }
        else
        {
            return null;
        }

        var around = Spans(text, block, markdown).Where(s => s.Start < from && to < s.End).ToArray();
        if (around.Any(s => !Splittable(s.Kind))) return null;
        if (around.Length > 0 && point >= 0)
        {
            // Spaces at the split are written outside the marks.
            while (from > around[0].Inner && text[from - 1] == ' ') from--;
            while (to < around[0].InnerEnd && text[to] == ' ') to++;
        }

        string closers = string.Concat(around.Select(s => text[s.InnerEnd..s.End]));
        string openers = string.Concat(around.Reverse().Select(s => text[s.Start..s.Inner]));
        return point < 0
            ? new Cut(from, closers, openers, to)
            : new Cut(from, closers + text[from..point], text[point..to] + openers, to);
    }

    /// <summary>
    /// The removal of all a block shows on its first line, where lines continue the block: the first of them comes up to where
    /// the text started, so that the block stays what it is. Null where that does not apply or does not read as that.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="block">The block.</param>
    /// <param name="removed">Whether the edit removes the character at an offset.</param>
    /// <param name="parse">The syntax of the document.</param>
    public static (string Text, int Caret)? PullUp(RenderDocument doc, RenderBlock block, Func<int, bool> removed,
        Func<string, RenderDocument> parse)
    {
        string text = doc.Text;
        if (block.Kind != BlockKind.Paragraph) return null;
        int line = text.IndexOf('\n', block.Start);
        if (line < 0 || line >= block.End) return null;
        var first = block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped && block.Start + cell.Offset < line &&
            text[block.Start + cell.Offset] != '\r').ToArray();
        if (first.Length == 0 || !first.All(cell => removed(block.Start + cell.Offset))) return null;
        int next = line + 1;
        while (next < text.Length && text[next] is ' ' or '\t' or '>') next++;
        string result = text[..block.Start] + text[next..];
        var shapes = BlockShape.Of(doc).ToArray();
        int index = doc.Blocks.IndexOf(block);
        shapes[index] = shapes[index] with { Text = BlockText.Split(block, next).After.TrimStart(' ', '\n') };
        return Reads(shapes, parse(result)) ? (result, block.Start) : null;
    }

    /// <summary>
    /// Whether an edited document reads as the expected blocks. Spaces at the edges of lines are not compared, and neither are the numbers and
    /// bullet depths of items, which follow from their places.
    /// </summary>
    public static bool Reads(IEnumerable<BlockShape> expected, RenderDocument after) =>
        EditVerifier.Holds(expected.Select(Comparable), BlockShape.Of(after).Select(Comparable).ToImmutableArray());

    private static BlockShape Comparable(BlockShape shape) => shape with
    {
        Text = string.Join('\n', shape.Text.Split('\n').Select(line => line.Trim(' ', '\t'))),
        Containers = shape.Containers.Select(c => c with { BulletDepth = 0, Marker = null }).ToImmutableArray(),
    };

    /// <summary>
    /// Whether an edit that breaks a line of block <paramref name="index"/> reads as that block with the break. An empty new line is read with a
    /// letter typed on it, since the break alone does not show.
    /// </summary>
    /// <param name="doc">The document before the edit.</param>
    /// <param name="index">The block.</param>
    /// <param name="before">The block's text before the break.</param>
    /// <param name="after">The block's text after it.</param>
    /// <param name="text">The text after the edit.</param>
    /// <param name="caret">The caret in the text after the edit.</param>
    /// <param name="parse">The syntax of the document.</param>
    public static bool ReadsAsBreak(RenderDocument doc, int index, string before, string after, string text, int caret,
        Func<string, RenderDocument> parse)
    {
        if (after.Length == 0 || after[0] == '\n')
        {
            (text, after) = (text.Insert(caret, "x"), "x" + after);
        }

        var shapes = BlockShape.Of(doc).ToArray();
        shapes[index] = shapes[index] with { Text = before + "\n" + after };
        return Reads(shapes, parse(text));
    }
}
