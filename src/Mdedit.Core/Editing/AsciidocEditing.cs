using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Formatting requested for newly inserted text.</summary>
public sealed record AsciidocStyle(bool Bold = false, bool Italic = false, string? Color = null);

/// <summary>A planned source edit and its optional literal undo state.</summary>
public sealed record AsciidocPlan(string Text, int Caret, string? Literal = null, int LiteralCaret = 0, string? Refusal = null)
{
    /// <summary>Insertions in application order when constrained delimiters were widened.
    /// Retains the original source fragments between the two ends of the span.</summary>
    public IReadOnlyList<(int At, string Value, SourceOrigin Origin)> Insertions { get; init; } = [];

    /// <summary>The replacement that applies this plan.</summary>
    public ViewEditResult.Replacement ChangeOf(string old)
    {
        var (start, length, replacement) = TextChange.Of(old, Text);
        return new(start, length, replacement, Caret);
    }

    /// <summary>The replacement for the intermediate literal undo state, if any.</summary>
    public ViewEditResult.Replacement? LiteralChangeOf(string old)
    {
        if (Literal is null) return null;
        var (start, length, replacement) = TextChange.Of(old, Literal);
        return new(start, length, replacement, LiteralCaret);
    }
}

/// <summary>Plans edits to rendered AsciiDoc inline text.</summary>
public static class AsciidocEditing
{
    private sealed record Span(int OuterStart, int InnerStart, int InnerEnd, int OuterEnd, InlineSpan Value);

    private static List<Span> Spans(FormatSource source, int? low = null, int? high = null) => source.Document.Blocks
        .Where(block => (low is null || source.At(block.End) >= low) && (high is null || source.At(block.Start) <= high))
        .SelectMany(block =>
        block.InlineSpans.Where(span => block.Start + span.OuterStart >= source.From).Select(span => new Span(
            source.At(block.Start + span.OuterStart), source.At(block.Start + span.InnerStart),
            source.At(block.Start + span.InnerEnd), source.At(block.Start + span.OuterEnd), span))).ToList();

    /// <summary>Returns the styles surrounding an exact source insertion point.</summary>
    public static AsciidocStyle StyleAt(FormatSource source, int at)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(at, source.Text.Length);
        var spans = Spans(source, at, at).Where(s => s.InnerStart <= at && at <= s.InnerEnd)
            .OrderBy(s => s.OuterStart).ThenByDescending(s => s.OuterEnd).ToList();
        return new(spans.Any(s => s.Value.Kind == InlineSpanKind.Strong),
            spans.Any(s => s.Value.Kind == InlineSpanKind.Emphasis),
            spans.Select(s => AsciidocColors.Format.RoleOf(s.Value.Opener)).LastOrDefault(s => s is not null));
    }

    /// <summary>Replaces a visible selection, or inserts at the exact source offset.</summary>
    public static AsciidocPlan Replace(FormatSource source, int start, int end, string typed, AsciidocStyle? style = null, bool paste = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, source.Text.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        AsciidocStyle wanted = style ?? (start < end ? StyleAt(source, start) : new());
        string text = source.Text;
        int caret = start;
        if (start < end)
        {
            var removed = new bool[text.Length];
            void Remove(int from, int to)
            {
                for (int i = Math.Max(0, from); i < Math.Min(removed.Length, to); i++) removed[i] = true;
            }
            var mapped = source.Document.Blocks.Where(b => source.At(b.End) >= start && source.At(b.Start) <= end)
                .SelectMany(b => b.Runs.SelectMany(r => r.Cells.Where(c => c.IsMapped).Select(c => b.Start + c.Offset))).ToHashSet();
            foreach (var block in source.Document.Blocks.Where(b => source.At(b.End) >= start && source.At(b.Start) <= end))
            foreach (var run in block.Runs)
            {
                var others = new MappedOffsets(run);
                for (int i = 0; i < run.Cells.Length; i++)
                {
                    var cell = run.Cells[i];
                    int offset = block.Start + cell.Offset;
                    if (!cell.IsMapped || offset < source.From) continue;
                    int a = source.At(offset);
                    int b = source.At(source.Document.ExpansionEnds.TryGetValue(offset, out int expansionEnd)
                        ? expansionEnd : offset + SourceLength.Of(source.Document, block, run, i, others));
                    if (offset > 0 && source.Document.Text[offset - 1] == '\\' && !mapped.Contains(offset - 1) && a > 0) a = source.At(offset - 1);
                    if (a < end && b > start) Remove(a, b);
                }
            }
            // Trailing spaces can be omitted by layout even when other selected cells are mapped.
            for (int i = start; i < end; i++)
                if (text[i] is ' ' or '\t' or '\r' or '\n') removed[i] = true;
            var remaining = mapped.Select(source.At).Where(p => p >= 0 && p < text.Length && !removed[p]).Order().ToArray();
            foreach (var span in Spans(source, start, end).OrderBy(s => s.OuterEnd - s.OuterStart))
            {
                int first = Math.Max(0, span.InnerStart);
                int last = Math.Min(text.Length, span.InnerEnd);
                bool hasSelected = first < last && removed.AsSpan(first, last - first).Contains(true);
                int index = Array.BinarySearch(remaining, span.InnerStart);
                if (index < 0) index = ~index;
                bool hasRemaining = index < remaining.Length && remaining[index] < span.InnerEnd;
                if (typed.Length > 0 && span.Value.Kind == InlineSpanKind.Code && start >= span.InnerStart && end <= span.InnerEnd) continue;
                if (hasSelected && !hasRemaining)
                {
                    Remove(span.OuterStart, span.InnerStart);
                    Remove(span.InnerEnd, span.OuterEnd);
                }
            }
            // A complete selection includes layout-only source prefixes.
            if (start == 0 && end == text.Length) Array.Fill(removed, true);
            caret = Enumerable.Range(0, start).Count(i => !removed[i]);
            text = new string(text.Where((_, i) => !removed[i]).ToArray());
        }
        if (typed.Length == 0)
        {
            // In a whole AsciiDoc document, deleting the start of prose can
            // expose a leading space, which otherwise parses as a literal block.
            // Mapped sources (such as scratchpad) encode their own line text.
            int lineStart = caret > 0 ? text.LastIndexOf('\n', caret - 1) + 1 : 0;
            bool wholeDocument = source.From == 0 && source.Document.Text == source.Text &&
                source.At(0) == 0 && source.At(source.Document.Text.Length) == source.Text.Length;
            bool prose = source.Document.Blocks.Any(b => b.Kind == BlockKind.Paragraph && b.Containers.Length == 0 &&
                b.Start <= start && start <= b.End);
            if (start < end && wholeDocument && prose && caret == lineStart && caret < text.Length && text[caret] == ' ')
            {
                text = text.Insert(caret, "{empty}");
                caret += "{empty}".Length;
            }
            return new(text, caret);
        }
        List<(int, string, SourceOrigin)>? insertions = null;
        // A constrained mark ceases to delimit a word when a letter is put just outside it.
        // Widen both marks before inserting, so the original text keeps its style.
        if (start == end && char.IsLetterOrDigit(typed[0]))
        {
            foreach (var span in Spans(source, start, start).Where(s => s.OuterStart == start || s.OuterEnd == start)
                .OrderByDescending(s => s.OuterStart))
            {
                int attributes = InlineFormat.AttributesEnd(span.Value.Opener);
                string opener = span.Value.Opener[attributes..];
                if (span.Value.Kind is not (InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight)
                    || opener.Length != 1 || span.Value.Closer != opener) continue;
                insertions ??= [];
                insertions.Add((span.InnerEnd, opener, SourceOrigin.Generated));
                insertions.Add((span.InnerStart, opener, SourceOrigin.Generated));
                text = text.Insert(span.InnerEnd, opener).Insert(span.InnerStart, opener);
                if (span.InnerStart <= caret) caret++;
                if (span.InnerEnd <= start) caret++;
            }
        }
        if (start == end && char.IsWhiteSpace(typed[0]))
        {
            var ending = Spans(source, start, start).Where(s => s.InnerEnd == start &&
                s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight)
                .OrderByDescending(s => s.OuterEnd).FirstOrDefault();
            if (ending is not null) caret = ending.OuterEnd;
        }
        string result = text.Insert(caret, typed);
        int resultCaret = caret + typed.Length;
        if (style is null && start == end && !"*_`#".Contains(typed[^1]))
        {
            insertions?.Add((caret, typed, SourceOrigin.Authored));
            return new(result, resultCaret) { Insertions = insertions ?? [] };
        }
        string? literal = null;
        int literalCaret = 0;
        // Escape the opener in the undo state when the insertion completed a parsed construct.
        var parsed = source.Read(result);
        var completed = Spans(parsed, caret, resultCaret).Where(s => s.OuterEnd == resultCaret && s.OuterStart <= caret &&
            s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Code or InlineSpanKind.Highlight)
            .OrderBy(s => s.OuterStart).FirstOrDefault();
        if (completed is not null)
        {
            int escapeAt = completed.OuterStart + InlineFormat.AttributesEnd(completed.Value.Opener);
            literal = result.Insert(escapeAt, "\\");
            literalCaret = resultCaret + 1;
            return new(result, resultCaret, literal, literalCaret);
        }
        if (paste || style is null && !wanted.Bold && !wanted.Italic && wanted.Color is null) return new(result, resultCaret);
        var current = parsed;
        int low = caret, high = resultCaret;
        foreach (var (format, value) in new[] { (InlineFormat.Bold, wanted.Bold ? InlineFormat.On : null),
            (InlineFormat.Italic, wanted.Italic ? InlineFormat.On : null), (AsciidocColors.Format, wanted.Color) })
        {
            var formatted = InlineFormatter.Set(AsciidocSyntax.Instance, current, low, high, format, value);
            if (formatted.Refusal is not null && !string.IsNullOrWhiteSpace(typed))
                return new(source.Text, start, Refusal: formatted.Refusal);
            if (formatted.Refusal is null)
            {
                result = formatted.Text; low = formatted.Start; high = formatted.End; resultCaret = high;
                current = source.Read(result);
            }
        }
        return new(result, resultCaret);
    }

}
