using Mdedit.Core.Render;
using Mdedit.Core.Editing;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Cell = Mdedit.Core.Render.Cell;

namespace Mdedit.Tui;

internal sealed partial class RenderedView
{
    // Spans are ordered outermost first, so an inner colour replaces an enclosing one.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RenderBlock, Dictionary<int, string>> _colors = new();

    private Dictionary<int, string>? ColorsForLine(int line)
    {
        int index = BlockOfLine(line);
        if (index < 0 || _document.Blocks[index].InlineSpans.IsEmpty) return null;
        return _colors.GetValue(_document.Blocks[index], static block =>
        {
            var colors = new Dictionary<int, string>();
            foreach (var span in block.InlineSpans)
            {
                if (!span.Opener.StartsWith('[') || AsciidocColors.Format.RoleOf(span.Opener) is not { } name) continue;
                for (int offset = span.InnerStart; offset < span.InnerEnd; offset++) colors[offset] = name;
            }
            return colors;
        });
    }

    internal EditableText? Leaf { get; set; }
    private int? _insertionOffset;
    private RenderDocument? _affinityDocument;
    private DocumentLayout? _affinityLayout;
    private readonly Dictionary<RenderBlock, (int Line, int Cell, int Offset)[]> _edgeCache = [];
    internal bool EditableFormatted
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _insertionOffset = null;
            // Editable paragraphs include whitespace that the reading layout collapses.
            if (_layout is not null) Reflow(_layout.Width);
            SetNeedsDraw();
        }
    }

    internal int InsertionOffset => !EditableFormatted ? _offset :
        ReferenceEquals(_affinityDocument, _document) && _insertionOffset is { } at ? at : DefaultInsertionOffset();

    private int DefaultInsertionOffset()
    {
        int end = _offset;
        foreach (var edge in AffinityEdges())
            if (edge.Line == _line && edge.Cell == _cell && edge.Offset > end) end = edge.Offset;
        return end;
    }

    private void ChooseInsertionOffset(int offset)
    {
        _affinityDocument = _document;
        _insertionOffset = offset;
    }

    // The visual position stays a normal layout stop; only the source insertion point varies.
    internal void SetInsertionOffset(int offset)
    {
        _insertionOffset = null;
        if (!EditableFormatted || !HasCursor) return;
        if (Built.BlankOffset(_line) == offset) return;
        // Both sides of the {empty} that holds an item open are one stop.
        if (Built.BlankOffset(_line) is not null && offset > _offset && _document.Text.AsSpan(_offset, offset - _offset) is "{empty}")
        {
            ChooseInsertionOffset(offset);
            return;
        }
        foreach (RenderBlock block in _document.Blocks.Where(b => b.Start <= offset && offset <= b.End))
        foreach (var edge in AffinityEdges(block))
        {
            if (edge.Offset != offset) continue;
            PlaceCell(edge.Line, edge.Cell, false);
            ChooseInsertionOffset(offset);
            EnsureCaretColumnVisible();
            EnsureVisible();
            UpdateCursor();
            SetNeedsDraw();
            return;
        }
    }

    private IEnumerable<(int Line, int Cell, int Offset)> AffinityEdges()
    {
        if (!HasCursor || _layout is null) yield break;
        int index = BlockOfLine(_line);
        if (index < 0) yield break;
        foreach (var edge in AffinityEdges(_document.Blocks[index])) yield return edge;
    }

    private IEnumerable<(int Line, int Cell, int Offset)> AffinityEdges(RenderBlock block)
    {
        if (!ReferenceEquals(_affinityLayout, _layout))
        {
            _edgeCache.Clear();
            _affinityLayout = _layout;
        }
        if (!_edgeCache.TryGetValue(block, out var edges))
        {
            edges = BuildAffinityEdges(block).ToArray();
            _edgeCache[block] = edges;
        }
        return edges;
    }

    private IEnumerable<(int Line, int Cell, int Offset)> BuildAffinityEdges(RenderBlock block)
    {
        foreach (InlineSpan span in block.InlineSpans)
        {
            int start = block.Start + span.InnerStart;
            int end = block.Start + span.InnerEnd;
            if (ResolveCaret(start) is { } first)
            {
                yield return (first.Line, first.Cell, block.Start + span.OuterStart);
                yield return (first.Line, first.Cell, start);
            }
            if (VisibleEnd(block, start, end) is { } last)
            {
                yield return (last.Line, last.Cell, end);
                yield return (last.Line, last.Cell, block.Start + span.OuterEnd);
            }
        }
    }

    // An outer span can end after an inner span's invisible closer. Both
    // closers belong at the position following the last visible cell.
    private (int Line, int Cell)? VisibleEnd(RenderBlock block, int start, int end)
    {
        int lastOffset = block.Runs.SelectMany(run => run.Cells)
            .Where(cell => cell.IsMapped)
            .Select(cell => block.Start + cell.Offset)
            .Where(offset => offset >= start && offset < end)
            .DefaultIfEmpty(-1).Max();
        if (lastOffset < 0 || ResolveCaret(lastOffset) is not { } last) return ResolveCaret(end);
        return NextStop(last.Line, last.Cell);

    }

    private int[] Affinities() => AffinityEdges().Where(e => e.Line == _line && e.Cell == _cell)
        .Select(e => e.Offset).Append(_offset).Distinct().Order().ToArray();

    private bool MoveAffinity(int direction)
    {
        int[] options = Built.BlankOffset(_line) is null ? Affinities() : [];
        int current = InsertionOffset;
        int? next = direction > 0 ? options.Where(x => x > current).Cast<int?>().FirstOrDefault()
            : options.Where(x => x < current).Cast<int?>().LastOrDefault();
        if (next is { } value)
        {
            ChooseInsertionOffset(value);
            SetNeedsDraw();
            UpdateCursor();
            return true;
        }
        (int Line, int Cell)? target = direction > 0 ? NextStop(_line, _cell) : PrevStop(_line, _cell);
        if (target is null) return true;
        int before = _offset, topBefore = _top;
        PlaceCell(target.Value.Line, target.Value.Cell, false);
        options = Affinities();
        ChooseInsertionOffset(direction > 0 ? options[0] : options[^1]);
        Settle(before, topBefore);
        return true;
    }

    private (RenderBlock Block, InlineSpan[] Spans)? ActiveAffinity()
    {
        if (!EditableFormatted || !HasCursor || SelectionRange is not null) return null;
        int index = BlockOfLine(_line);
        if (index < 0) return null;
        RenderBlock block = _document.Blocks[index];
        if (Leaf is { HasUnnormalizedStyle: true, ActiveSpan: { } range } &&
            block.InlineSpans.FirstOrDefault(s => block.Start + s.InnerStart == range.Start) is { } active)
            return (block, [active with { InnerEnd = range.End - block.Start }]);
        int at = InsertionOffset;
        InlineSpan[] spans = block.InlineSpans.Where(span => block.Start + span.InnerStart <= at && at <= block.Start + span.InnerEnd)
            .OrderBy(span => span.OuterEnd - span.OuterStart).ToArray();
        return spans.Length == 0 ? null : (block, spans);
    }

    private static Attribute AffinityHighlight(Attribute attribute, Cell cell, int baseOffset,
        (RenderBlock Block, InlineSpan[] Spans)? active)
    {
        if (active is not { } value || !cell.IsMapped) return attribute;
        int source = baseOffset + cell.Offset;
        InlineSpan inner = value.Spans[0];
        return source >= value.Block.Start + inner.InnerStart && source < value.Block.Start + inner.InnerEnd
            ? attribute with { Style = attribute.Style | TextStyle.DoubleUnderline }
            : attribute;
    }
}
