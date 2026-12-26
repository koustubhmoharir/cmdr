using System.Collections.Immutable;
using Mdedit.Core.Render;
using Cell = Mdedit.Core.Render.Cell;

namespace Mdedit.Tui;

internal sealed partial class RenderedView
{
    private readonly HashSet<int> _editableWhitespace = [];

    internal bool IsEditableWhitespaceOffset(int offset) => EditableFormatted && _editableWhitespace.Contains(offset);

    // Markdown discards indentation and trailing spaces from paragraph runs. Keep them in the editable layout so that each
    // source character has a caret stop; the canonical document remains the input to editing operations.
    private RenderDocument WithEditableWhitespace(RenderDocument document)
    {
        _editableWhitespace.Clear();
        var blocks = document.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            RenderBlock block = blocks[i];
            if (block.Kind != BlockKind.Paragraph || block.Containers.Length != 0 || block.Runs.Length == 0) continue;
            var runs = block.Runs.ToBuilder();
            var first = runs[0];
            var last = runs[^1];
            Cell? firstCell = null, lastCell = null;
            foreach (Cell cell in block.Runs.SelectMany(r => r.Cells))
                if (cell.IsMapped) { firstCell ??= cell; lastCell = cell; }
            if (firstCell is not { } firstMapped || lastCell is not { } lastMapped) continue;
            int firstOffset = block.Start + firstMapped.Offset;
            int lastSource = block.Start + lastMapped.Offset;
            int lastOffset = lastSource + SourceCells.Length(document, lastSource);
            // Work from inner spans out, so a nested closer is crossed before its enclosing closer.
            foreach (InlineSpan span in block.InlineSpans.OrderBy(s => s.OuterEnd - s.OuterStart))
            {
                if (block.Start + span.InnerStart == firstOffset) firstOffset = Math.Min(firstOffset, block.Start + span.OuterStart);
                if (block.Start + span.InnerEnd == lastOffset) lastOffset = Math.Max(lastOffset, block.Start + span.OuterEnd);
            }
            string text = document.Text;
            int lineStart = firstOffset > 0 ? text.LastIndexOf('\n', firstOffset - 1) + 1 : 0;
            int lineEnd = text.IndexOf('\n', lastOffset);
            if (lineEnd < 0) lineEnd = text.Length;
            if (lineEnd > lastOffset && text[lineEnd - 1] == '\r') lineEnd--;
            bool leading = lineStart < firstOffset && text.AsSpan(lineStart, firstOffset - lineStart).IndexOfAnyExcept(' ') < 0;
            int trailingEnd = lineEnd;
            // Two trailing Markdown spaces are a hard-break marker. When a blank source line follows, the layout
            // represents that break separately, so the marker should not also appear as editable whitespace.
            int newline = text.IndexOf('\n', lineEnd);
            if (!IsAsciidoc && newline >= 0 && lineEnd - lastOffset >= 2 &&
                text.AsSpan(lineEnd - 2, 2).SequenceEqual("  "))
            {
                int nextEnd = text.IndexOf('\n', newline + 1);
                if (nextEnd < 0) nextEnd = text.Length;
                int nextLength = nextEnd - newline - 1;
                if (nextLength > 0 && text[nextEnd - 1] == '\r') nextLength--;
                if (text.AsSpan(newline + 1, nextLength).IndexOfAnyExcept(' ', '\t') < 0)
                    trailingEnd -= 2;
            }
            bool trailing = lastOffset < trailingEnd && text.AsSpan(lastOffset, trailingEnd - lastOffset).IndexOfAnyExcept(' ') < 0;
            if (!leading && !trailing) continue;
            CellStyle style = firstMapped.Style;
            if (leading)
            {
                for (int offset = lineStart; offset < firstOffset; offset++) _editableWhitespace.Add(offset);
                var cells = Enumerable.Range(lineStart, firstOffset - lineStart)
                    .Select(offset => new Cell(" ", 1, style, offset - block.Start, -1));
                runs[0] = first with { Cells = cells.Concat(first.Cells).ToImmutableArray() };
            }
            if (trailing)
            {
                last = runs[^1];
                for (int offset = lastOffset; offset < trailingEnd; offset++) _editableWhitespace.Add(offset);
                var cells = Enumerable.Range(lastOffset, trailingEnd - lastOffset)
                    .Select(offset => new Cell(" ", 1, style, offset - block.Start, -1));
                runs[^1] = last with { Cells = last.Cells.Concat(cells).ToImmutableArray() };
            }
            blocks[i] = block with { Runs = runs.ToImmutable(), End = Math.Max(block.End, lineEnd),
                ContentKey = block.ContentKey + $"|editable-space:{firstOffset - lineStart}:{trailingEnd - lastOffset}" };
        }
        return document with { Blocks = blocks.ToImmutable() };
    }
}
