using System.Collections.Immutable;
using System.Globalization;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Restores ordinary source spaces omitted by the parser for editing layouts.</summary>
public static class EditableWhitespace
{
    /// <summary>Returns an editing projection; the source and the input document are unchanged.</summary>
    public static RenderDocument Project(RenderDocument document, ISet<int>? offsets = null, bool markdown = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        offsets?.Clear();
        var blocks = document.Blocks.ToBuilder();
        string text = document.Text;
        for (int i = 0; i < blocks.Count; i++)
        {
            RenderBlock block = blocks[i];
            if (block.Kind is not (BlockKind.Paragraph or BlockKind.Heading) || block.Runs.IsEmpty) continue;
            block = blocks[i] = BeforeSoftBreaks(block, text, offsets);
            Run first = block.Runs[0], last = block.Runs[^1];
            int from = 0, to = last.Cells.Length - 1;
            while (from < first.Cells.Length && !first.Cells[from].IsMapped) from++;
            while (to >= 0 && !last.Cells[to].IsMapped) to--;
            if (from == first.Cells.Length || to < 0 || first.IncludeOffset != null || last.IncludeOffset != null) continue;
            Cell firstMapped = first.Cells[from], lastMapped = last.Cells[to];
            int firstOffset = block.Start + firstMapped.Offset;
            int lastSource = block.Start + lastMapped.Offset;
            if (firstOffset < 0 || firstOffset >= text.Length || lastSource < 0 || lastSource >= text.Length) continue;
            int length = document.ExpansionEnds.TryGetValue(lastSource, out int expansionEnd) ? expansionEnd - lastSource
                : text[lastSource] is '&' or '{' ? SourceLength.Of(document, block, last, to)
                : StringInfo.GetNextTextElementLength(text.AsSpan(lastSource));
            int lastOffset = lastSource + length;
            foreach (InlineSpan span in block.InlineSpans.OrderBy(s => s.OuterEnd - s.OuterStart))
            {
                if (block.Start + span.InnerStart == firstOffset) firstOffset = Math.Min(firstOffset, block.Start + span.OuterStart);
                if (block.Start + span.InnerEnd == lastOffset) lastOffset = Math.Max(lastOffset, block.Start + span.OuterEnd);
            }
            if (lastOffset > text.Length) continue;
            int lineStart = firstOffset > 0 ? text.LastIndexOf('\n', firstOffset - 1) + 1 : 0;
            int lineEnd = text.IndexOf('\n', lastOffset);
            if (lineEnd < 0) lineEnd = text.Length;
            if (lineEnd > lastOffset && text[lineEnd - 1] == '\r') lineEnd--;
            // Container and heading prefixes are syntax, so only restore a wholly ordinary indentation.
            // AsciiDoc needs an empty attribute before leading spaces to keep the
            // paragraph out of a literal block. The attribute occupies no cells.
            if (!markdown && text.AsSpan(lineStart, firstOffset - lineStart).StartsWith("{empty}"))
                lineStart += "{empty}".Length;
            bool leading = lineStart < firstOffset && text.AsSpan(lineStart, firstOffset - lineStart).IndexOfAnyExcept(' ') < 0;
            bool trailing = lastOffset < lineEnd && text.AsSpan(lastOffset, lineEnd - lastOffset).IndexOfAnyExcept(' ') < 0;
            // An explicit Markdown break before an empty row is at the end of the
            // parsed paragraph. Its marker is structural, just as it is within prose.
            if (markdown && block.Kind == BlockKind.Paragraph && lastOffset == lineEnd &&
                lastSource == lineEnd - 1 && lineEnd < text.Length && text[lastSource] == '\\')
            {
                int slash = lineEnd;
                while (slash > 0 && text[slash - 1] == '\\') slash--;
                if ((lineEnd - slash) % 2 != 0)
                {
                    last = last with { Cells = last.Cells.RemoveAt(to) };
                    block = block with { Runs = block.Runs.SetItem(block.Runs.Length - 1, last),
                        ContentKey = block.ContentKey + "|terminal-break" };
                    blocks[i] = block;
                }
            }
            if (!leading && !trailing) continue;
            var runs = block.Runs.ToBuilder();
            if (leading)
            {
                var cells = Enumerable.Range(lineStart, firstOffset - lineStart).Select(offset =>
                {
                    offsets?.Add(offset);
                    return new Cell(" ", 1, firstMapped.Style, offset - block.Start, -1);
                });
                runs[0] = runs[0] with { Cells = cells.Concat(runs[0].Cells).ToImmutableArray() };
            }
            if (trailing)
            {
                var cells = Enumerable.Range(lastOffset, lineEnd - lastOffset).Select(offset =>
                {
                    offsets?.Add(offset);
                    return new Cell(" ", 1, lastMapped.Style, offset - block.Start, -1);
                });
                runs[^1] = runs[^1] with { Cells = runs[^1].Cells.Concat(cells).ToImmutableArray() };
            }
            blocks[i] = block with { Runs = runs.ToImmutable(), End = Math.Max(block.End, lineEnd),
                ContentKey = block.ContentKey + $"|editable-space:{(leading ? firstOffset - lineStart : 0)}:{(trailing ? lineEnd - lastOffset : 0)}" };
        }
        return document with { Blocks = blocks.ToImmutable() };
    }

    // A soft break is shown as one space, and the spaces typed before it are characters too.
    private static RenderBlock BeforeSoftBreaks(RenderBlock block, string text, ISet<int>? offsets)
    {
        var runs = block.Runs;
        int added = 0;
        for (int r = 0; r < runs.Length; r++)
        {
            Run run = runs[r];
            if (run.IncludeOffset != null) continue;
            var cells = run.Cells;
            for (int c = cells.Length - 1; c > 0; c--)
            {
                Cell cell = cells[c];
                int at = block.Start + cell.Offset;
                if (!cell.IsMapped || cell.Text != " " || at < 0 || at >= text.Length || text[at] is not ('\n' or '\r')) continue;
                if (text[at] == '\n' && at > 0 && text[at - 1] == '\r') at--;
                int from = at;
                while (from > 0 && text[from - 1] == ' ') from--;
                Cell previous = cells[c - 1];
                // A cell can stand for one of them already.
                if (previous.IsMapped && block.Start + previous.Offset >= from) from = block.Start + previous.Offset + 1;
                if (from >= at || !previous.IsMapped) continue;
                cells = cells.InsertRange(c, Enumerable.Range(from, at - from).Select(offset =>
                {
                    offsets?.Add(offset);
                    return new Cell(" ", 1, previous.Style, offset - block.Start, -1);
                }));
                added += at - from;
            }
            if (cells != run.Cells) runs = runs.SetItem(r, run with { Cells = cells });
        }
        return added == 0 ? block : block with { Runs = runs, ContentKey = block.ContentKey + $"|soft-space:{added}" };
    }
}
