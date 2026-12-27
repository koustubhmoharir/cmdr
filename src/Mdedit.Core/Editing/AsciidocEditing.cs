using System.Text;
using System.Text.RegularExpressions;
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

    /// <summary>Whether the typing style formatted text that was there before, which Backspace then takes back with the typed text.</summary>
    public bool Widened { get; init; }

    /// <summary>The origins of the source after this plan: what the edit changed is authored, the added delimiters are generated.</summary>
    public SourceFragments ProjectOnto(SourceFragments old)
    {
        ArgumentNullException.ThrowIfNull(old);
        string edited = Text;
        foreach (var (at, value, _) in Insertions.Reverse()) edited = edited.Remove(at, value.Length);
        var (start, length, replacement) = TextChange.Of(old.Text, edited);
        var result = old.Replace(start, length, replacement, SourceOrigin.Authored);
        foreach (var (at, value, origin) in Insertions) result = result.Replace(at, 0, value, origin);
        return result;
    }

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
public static partial class AsciidocEditing
{
    /// <summary>Removes exactly a range, such as a line break, and keeps the format of the spans that it brings together.</summary>
    public static AsciidocPlan Join(FormatSource source, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(source);
        // The {empty} that held an item's first line open goes with the break after it, where text takes its place.
        if (source.Text.AsSpan(0, start).EndsWith("{empty}") && EmptyItemAt(source.Text, start) is int empty &&
            end < source.Text.Length && source.Text[end] is not ('\r' or '\n')) start = empty;
        var removed = new bool[source.Text.Length];
        Array.Fill(removed, true, start, end - start);
        UnmarkJoinedTerms(source, removed);
        string text = new(source.Text.Where((_, i) => !removed[i]).ToArray());
        int caret = start;
        var marks = KeepAsShown(source, removed, start, ref text, ref caret, "");
        return KeepLines(source, new(text, caret) { Insertions = marks }, broke: true);
    }

    /// <summary>Inserts a line break, which leaves literal marks literal and formats formats.</summary>
    public static AsciidocPlan Break(FormatSource source, int at, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(lineBreak);
        // An escape that is not shown stays with the character it keeps literal.
        if (at > 0 && at < source.Text.Length && source.Text[at - 1] == '\\' && Characters(source).All(c => c.At != at - 1)) at--;
        // A break at the end of a link's label would show nowhere inside it: it goes after the link.
        foreach (var span in Spans(source, at, at))
            if (span.Value.Kind == InlineSpanKind.Link && at == span.InnerEnd && at > 0 && source.Text[at - 1] != '\n' && span.OuterEnd > at) at = span.OuterEnd;
        string text = source.Text.Insert(at, lineBreak);
        // An empty line ends the paragraph, which would take a link or a macro apart.
        if (Spans(source, at, at).Any(s => s.Value.Kind is InlineSpanKind.Link or InlineSpanKind.Other && s.OuterStart < at &&
                at < s.OuterEnd && BlankLine.IsMatch(text[s.OuterStart..(s.OuterEnd + lineBreak.Length)])))
            return new(source.Text, at, Refusal: EditMessages.CantEdit);
        int caret = at;
        var marks = KeepAsShown(source, null, at, ref text, ref caret, lineBreak);
        return KeepLines(source, new(text, caret + lineBreak.Length) { Insertions = marks }, broke: true);
    }

    /// <summary>
    /// Where whitespace typed at an offset is written: in front of the marks that open there, since a format is not read with
    /// a space just inside them.
    /// </summary>
    public static int OutsideOpening(FormatSource source, int at)
    {
        ArgumentNullException.ThrowIfNull(source);
        var opening = Spans(source, at, at).Where(s => s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis
            or InlineSpanKind.Highlight).OrderByDescending(s => s.OuterStart);
        foreach (var span in opening)
            if (span.InnerStart == at) at = span.OuterStart;
        return at;
    }

    /// <summary>Replaces a visible selection, or inserts at the exact source offset.</summary>
    public static AsciidocPlan Replace(FormatSource source, int start, int end, string typed, AsciidocStyle? style = null, bool paste = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(typed);
        if (start < end && BreaksDelimiters(source, start, end, typed))
            return new(source.Text, start, Refusal: EditMessages.CantEdit);
        // Text that is all of an item's first line, above its other lines: AsciiDoc reads no item with no text there.
        if (start < end && typed.Length == 0 && source.Document.Blocks.FirstOrDefault(b => b.Start <= start && end <= b.End) is { } holder &&
            holder.Containers.Any(c => c.Kind is ContainerKind.BulletItem or ContainerKind.OrderedItem) &&
            BlockSplit.PullUp(source.Document, holder, offset => offset >= start && offset < end,
                value => AsciidocSyntax.Instance.Parse(value)) is var (pulled, caret))
            return new(pulled, caret);
        if (start == end && typed.Length > 0 && !typed.Contains('\n') && !HasMarks(typed) &&
            InsideClosing(source, start) is var (opened, inside, added))
        {
            if (added.Length == 0) start = end = inside;
            else
            {
                var written = Replace(source.Read(opened), inside, inside, typed, style, paste);
                return written with { Insertions = [] };
            }
        }
        if (start == end && typed.Length > 0 && char.IsWhiteSpace(typed[0])) start = end = OutsideOpening(source, start);
        if (start == end && typed.Length > 0 && !typed.Contains('\n'))
            return NoTitle(source, PastMarker(source, Placed(source, start, end, typed, style, paste), typed));
        return Placed(source, start, end, typed, style, paste);
    }

    // A typed delimiter that makes a marker of what is before it leaves the caret at the item's text: a marker is no place
    // for it.
    private static AsciidocPlan PastMarker(FormatSource source, AsciidocPlan plan, string typed)
    {
        if (plan.Refusal is not null || typed is not ("." or ")")) return plan;
        int line = LineStart(plan.Text, plan.Caret);
        var item = ItemMarkerAndBlanks.Match(plan.Text, line);
        if (!item.Success || plan.Caret != line + item.Groups["marker"].Length || LineAt(source.Read(plan.Text), line) is not (_, false))
            return plan;
        return plan with { Caret = line + item.Length };
    }

    private static readonly Regex ItemMarkerAndBlanks = new(@"\G(?<marker>[ \t]*" + AsciidocStructure.ItemMarker + @")[ \t]+(?=[^ \t\r\n])");

    // A line and the delimiter below it, about as long, read as a title of two lines: a blank line keeps the delimiter.
    private static AsciidocPlan NoTitle(FormatSource source, AsciidocPlan plan)
    {
        if (plan.Refusal is not null || plan.Caret > plan.Text.Length) return plan;
        string text = plan.Text;
        int first = LineStart(text, plan.Caret), end = text.IndexOfAny(['\r', '\n'], plan.Caret);
        if (end < 0) return plan;
        var under = UnderlineLine.Match(text, AsciidocStructure.AfterBreak(text, end));
        if (!under.Success || Math.Abs(under.Groups["line"].Length - (end - first)) > 1 ||
            first > 0 && text[LineStart(text, first - 1)] is not ('\r' or '\n' or '_' or '=' or '*' or '-') ||
            LineAt(source.Read(text), first)?.Kind != BlockKind.Heading) return plan;
        string blank = text[end..AsciidocStructure.AfterBreak(text, end)];
        return plan with
        {
            Text = text.Insert(end, blank),
            Literal = plan.Literal is { } literal && end <= literal.Length ? literal.Insert(end, blank) : plan.Literal,
            LiteralCaret = plan.LiteralCaret >= end ? plan.LiteralCaret + blank.Length : plan.LiteralCaret,
            Insertions = [.. plan.Insertions, (end, blank, SourceOrigin.Generated)],
        };
    }

    private static AsciidocPlan Placed(FormatSource source, int start, int end, string typed, AsciidocStyle? style, bool paste)
    {
        if (start != end || typed.Length == 0 || (EmptyItemAt(source.Text, start) ?? PlaceholderAt(source.Text, start) ?? BlockPlaceholderAt(source.Text, start)) is not int empty)
            return KeepLines(source, Splice(source, start, end, typed, style, paste),
                broke: typed.Length == 0 || typed.Contains('\n'));
        // A space is kept behind the {empty}; the first text takes its place.
        if (char.IsWhiteSpace(typed[0])) start = empty + "{empty}".Length;
        else (source, start) = (FormatSource.Of(AsciidocSyntax.Instance, source.Text.Remove(empty, "{empty}".Length)), empty);
        return Splice(source, start, start, typed, style, paste);
    }

    private static AsciidocPlan Splice(FormatSource source, int start, int end, string typed, AsciidocStyle? style, bool paste)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, source.Text.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        int past = 0;
        if (start == end)
        {
            int requested = start;
            start = end = EditSite.InsertionOffset(source, start);
            past = EditSite.PaddingAfter(source.Text, requested, start);
            if (!paste && typed.Contains('`') &&
                InlineCode.TypeInside(AsciidocSyntax.Instance, AsciidocSyntax.Instance.Parse(source.Text), start, typed) is { } code)
                return new(source.Text.Remove(code.Start, code.Length).Insert(code.Start, code.Text), code.Caret);
        }
        AsciidocStyle wanted = style ?? (start < end ? StyleAt(source, start) : new());
        string text = source.Text;
        int caret = start;
        bool[]? removed = null;
        if (start < end)
        {
            removed = new bool[text.Length];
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
            (int Start, int End)? marker = null;
            // The marker of a heading or item goes with a line break that joins it to text before it, so that no part of it is
            // left in that text, whether or not the selection reaches the marker. Where there is no text to join, the marker
            // stays whole, and so does the break that would put typed text in front of it.
            for (int i = start; i < end; i++)
                if (text[i] == '\n' && AsciidocStructure.MarkedAt(source.Document, source.From + i + 1) is var (line, content) &&
                    line == source.From + i + 1)
                {
                    bool joins = TextBefore(text, removed, i);
                    for (int at = i + 1; at < content - source.From; at++) removed[at] = joins;
                    if (joins) continue;
                    if (content - source.From == end) marker = (i + 1, end);
                    if (typed.Length == 0) continue;
                    removed[i] = false;
                    if (i > 0 && text[i - 1] == '\r') removed[i - 1] = false;
                }
            UnmarkJoinedTerms(source, removed);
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
            // A delimited block that is selected whole goes with its delimiters.
            if (DelimiterLine.IsMatch(text[start..end]))
                foreach (var block in Delimited(source).Where(b => start <= b.Start && end >= b.End))
                    Remove(block.Start, block.End);
            // A complete selection includes layout-only source prefixes.
            if (start == 0 && end == text.Length) Array.Fill(removed, true);
            caret = Enumerable.Range(0, start).Count(i => !removed[i]);
            // A selection that took no marker after all leaves the caret after it, in the text.
            if (typed.Length == 0 && marker is var (from, to) && caret == Enumerable.Range(0, from).Count(i => !removed[i]))
                caret = Enumerable.Range(0, to).Count(i => !removed[i]);
            // A {empty} that a join leaves after the text of a line holds nothing.
            const string placeholder = "{empty}";
            var left = Enumerable.Range(0, text.Length).Where(i => !removed[i]).ToArray();
            string joined = new(left.Select(i => text[i]).ToArray());
            if (caret > 0 && joined[caret - 1] != '\n' && joined.AsSpan(caret).StartsWith(placeholder) &&
                (caret + placeholder.Length == joined.Length || joined[caret + placeholder.Length] is '\r' or '\n') &&
                text.AsSpan(start, end - start).Contains('\n') && !BareItem.IsMatch(joined[LineStart(joined, caret)..caret]) &&
                !BareHeading.IsMatch(joined[LineStart(joined, caret)..caret]))
                foreach (int i in left.AsSpan(caret, placeholder.Length)) removed[i] = true;
            text = new string(text.Where((_, i) => !removed[i]).ToArray());
            // Blanks go outside the marks that open or close where they are typed, since a format is not read with them inside.
            if (typed.Length > 0 && typed.All(c => c is ' ' or '\t'))
            {
                int Kept(int offset) => offset - removed.AsSpan(0, offset).Count(true);
                var spans = Spans(source, start, end);
                foreach (var span in spans.Where(s => Spaced(s.Value.Kind) && !removed[s.OuterStart] && !removed[s.OuterEnd - 1] &&
                             !spans.Any(code => code.Value.Kind == InlineSpanKind.Code && code.InnerStart <= s.OuterStart && s.OuterEnd <= code.InnerEnd))
                             .OrderByDescending(s => s.OuterStart))
                {
                    if (Kept(span.InnerStart) == caret) caret = Kept(span.OuterStart);
                    else if (Kept(span.InnerEnd) == caret) caret = Kept(span.OuterEnd);
                }
            }
        }
        // An item or heading that loses the text of its first line stays one, also behind a header, as in a scratchpad's
        // text block. Blanks that are left or typed after the marker stay text behind the {empty}.
        int held = 0;
        if (start < end && typed.All(c => c is ' ' or '\t'))
        {
            int first = caret > 0 ? text.LastIndexOf('\n', caret - 1) + 1 : 0;
            bool restOfDocument = source.From > 0 && source.At(source.From) == 0 &&
                source.Document.Text.AsSpan(source.From).SequenceEqual(source.Text);
            var emptied = source.Document.Blocks.FirstOrDefault(b => b.Start >= source.From && source.At(b.Start) <= start &&
                start <= source.At(b.End) && (b.Kind == BlockKind.Heading ||
                    b.Containers is [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]));
            if ((IsWholeDocument(source) || restOfDocument) && emptied is not null &&
                (caret == text.Length || text[caret] is ' ' or '\t' or '\r' or '\n') &&
                (emptied.Kind == BlockKind.Heading ? BareHeading : BareItem).IsMatch(text[first..caret]) ||
                // So does a quote or other delimited block: with no line left inside it, there is no place to type.
                (IsWholeDocument(source) || restOfDocument) && caret == first && OnlyLineOfABlock.Match(text, LineStart(text, Math.Max(0, first - 1))) is { Success: true } only && only.Groups["inside"].Index == caret)
            {
                text = text.Insert(caret, "{empty}");
                held = "{empty}".Length;
                if (typed.Length > 0)
                    return new(text.Insert(caret + held, typed), caret + held + typed.Length)
                    { Insertions = [(caret, "{empty}", SourceOrigin.Generated)] };
            }
        }
        if (typed.Length == 0)
        {
            // In a whole AsciiDoc document, deleting the start of prose can
            // expose a leading space, which otherwise parses as a literal block.
            // Mapped sources (such as scratchpad) encode their own line text.
            if (held == 0 && start < end && InProse(source, start) && caret == LineStart(text, caret) && caret < text.Length && text[caret] == ' ')
            {
                text = text.Insert(caret, "{empty}");
                caret += "{empty}".Length;
            }
            var widened = KeepAsShown(source, removed, start, ref text, ref caret, typed, held);
            if (held > 0)
            {
                widened.Insert(0, (caret, "{empty}", SourceOrigin.Generated));
                caret += held;
            }
            return new(text, caret) { Insertions = widened };
        }
        if (start == end && char.IsWhiteSpace(typed[0]))
        {
            var ending = Spans(source, start, start).Where(s => s.InnerEnd == start &&
                s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight)
                .OrderByDescending(s => s.OuterEnd).FirstOrDefault();
            if (ending is not null) caret = ending.OuterEnd;
        }
        string result = text.Insert(caret, typed);
        var insertions = KeepAsShown(source, removed, start, ref result, ref caret, typed);
        // A blank that replaces the text a line started with would make it a literal block.
        if (start < end && typed[0] == ' ' && InProse(source, start) && caret == LineStart(result, caret))
            return new(result.Insert(caret, "{empty}"), caret + "{empty}".Length + typed.Length)
            { Insertions = [.. insertions, (caret, "{empty}", SourceOrigin.Generated)] };
        int resultCaret = caret + typed.Length + past;
        // Only a mark, typed or just before the caret, can complete a construct.
        const string marks = "*_`#";
        if (style is null && start == end && !marks.Contains(typed[^1]) && (caret == 0 || !marks.Contains(result[caret - 1])))
            return new(result, resultCaret) { Insertions = insertions };
        string? literal = null;
        int literalCaret = 0;
        // Escape the opener in the undo state when the insertion completed a parsed construct.
        var parsed = source.Read(result);
        // A typed mark that shows stays before the caret, though equal marks beside it leave open which of them it is.
        if (start == end && typed.Length == 1 && HasMarks(typed))
        {
            var (old, read) = (Characters(source), Characters(parsed));
            int index = old.Count(c => c.At < start);
            if (read.Count == old.Count + 1 && index < read.Count && read[index].Text == typed && read[index].At >= resultCaret)
            {
                caret = read[index].At;
                resultCaret = caret + 1;
            }
        }
        // What is typed after a closing mark can complete the construct that ends at the caret.
        var completed = Spans(parsed, caret, resultCaret).Where(s => s.OuterStart <= caret && (s.OuterEnd == resultCaret ||
                s.OuterEnd == caret && !Spans(source, start, start).Any(old => old.OuterEnd == start && old.Value.Kind == s.Value.Kind)) &&
            s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Code or InlineSpanKind.Highlight &&
            // A format that was there before a selection was replaced is not completed by it.
            !(start < end && Spans(source, start, end).Any(old => old.OuterStart == s.OuterStart && old.Value.Kind == s.Value.Kind)))
            .OrderBy(s => s.OuterStart).FirstOrDefault();
        // A format that was widened to stay one is not one that the typing completed.
        if (completed is not null && insertions.Count == 0)
        {
            int escapeAt = completed.OuterStart + InlineFormat.AttributesEnd(completed.Value.Opener);
            literal = result.Insert(escapeAt, "\\");
            literalCaret = resultCaret + 1;
            return new(result, resultCaret, literal, literalCaret);
        }
        if (paste || style is null && !wanted.Bold && !wanted.Italic && wanted.Color is null)
            return new(result, resultCaret) { Insertions = insertions };
        var current = parsed;
        int low = caret, high = resultCaret;
        // The last typed character that is shown: the caret stays after it where a format widens, as around code.
        var shown = Shown(parsed);
        int typedCell = shown.FindLastIndex(cell => cell.Start < resultCaret);
        if (typedCell >= 0 && shown[typedCell].Start < caret) typedCell = -1;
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
        var kept = Characters(source);
        var now = Characters(current);
        int typedCells = now.Count - kept.Count, before = kept.Count(c => c.At < start);
        bool reformatted = start == end && typedCells >= 0 &&
            !Shows(now.Where((_, i) => i < before || i >= before + typedCells).ToList(), kept);
        return new(result, typedCell < 0 ? resultCaret : Shown(current)[typedCell].End) { Widened = reformatted };
    }

    private static readonly Regex Term = new(@"\G[ \t]*(?![ \t:/])[^\r\n]*?(?<marker>::+|;;)(?=[ \t\r\n]|$)");

    // Whether text that stays is before a line break, on the line that the removal leaves there.
    private static bool TextBefore(string text, bool[] removed, int lineBreak)
    {
        for (int at = lineBreak - 1; at >= 0 && (removed[at] || text[at] != '\n'); at--)
            if (!removed[at] && !char.IsWhiteSpace(text[at])) return true;
        return false;
    }

    // A description's term is marked behind its text. Where a removed line break leaves one right after a paragraph, which
    // no list can interrupt, it becomes text of the paragraph and goes without its ::.
    private static void UnmarkJoinedTerms(FormatSource source, bool[] removed)
    {
        string text = source.Text;
        for (int i = 0; i < text.Length; i++)
        {
            if (!removed[i] || text[i] != '\n') continue;
            int line = i + 1;
            while (line < text.Length && text[line] is '\r' or '\n') line++;
            if (Term.Match(text, line) is not { Success: true } term) continue;
            var marker = term.Groups["marker"];
            int before = line - 1, breaks = 0;
            for (; before >= 0 && (removed[before] || char.IsWhiteSpace(text[before])); before--)
                if (!removed[before] && text[before] == '\n') breaks++;
            if (before < 0 || breaks > 1 || Characters(source).Any(c => c.At == marker.Index) ||
                !source.Document.Blocks.Any(b => b.Kind == BlockKind.Paragraph && b.Containers.Length == 0 &&
                    source.At(b.Start) <= before && before < source.At(b.End))) continue;
            Array.Fill(removed, true, marker.Index, marker.Length);
        }
    }
}
