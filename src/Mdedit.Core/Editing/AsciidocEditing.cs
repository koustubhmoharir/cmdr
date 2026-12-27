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

    /// <summary>Removes exactly a range, such as a line break, and keeps the format of the spans that it brings together.</summary>
    public static AsciidocPlan Join(FormatSource source, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(source);
        // The {empty} that held an item's first line open goes with the break after it.
        if (source.Text.AsSpan(0, start).EndsWith("{empty}") && EmptyItemAt(source.Text, start) is int empty) start = empty;
        var removed = new bool[source.Text.Length];
        Array.Fill(removed, true, start, end - start);
        string text = source.Text.Remove(start, end - start);
        int caret = start;
        var marks = KeepAsShown(source, removed, start, ref text, ref caret, "");
        return new(text, caret) { Insertions = marks };
    }

    /// <summary>Inserts a line break, which leaves literal marks literal and formats formats.</summary>
    public static AsciidocPlan Break(FormatSource source, int at, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(lineBreak);
        // An escape that is not shown stays with the character it keeps literal.
        if (at > 0 && at < source.Text.Length && source.Text[at - 1] == '\\' && Characters(source).All(c => c.At != at - 1)) at--;
        string text = source.Text.Insert(at, lineBreak);
        int caret = at;
        var marks = KeepAsShown(source, null, at, ref text, ref caret, lineBreak);
        return new(text, caret + lineBreak.Length) { Insertions = marks };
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
        if (start == end && typed.Length > 0 && char.IsWhiteSpace(typed[0])) start = end = OutsideOpening(source, start);
        if (start != end || typed.Length == 0 || (EmptyItemAt(source.Text, start) ?? PlaceholderAt(source.Text, start)) is not int empty)
            return Splice(source, start, end, typed, style, paste);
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
            // The marker of a heading or item goes with the line break that joins it to text before it, so that no part of it is
            // left in that text; where there is none to join, it stays whole.
            for (int i = start; i < end; i++)
                if (text[i] == '\n' && AsciidocStructure.MarkedAt(source.Document, source.From + i + 1) is var (line, content) &&
                    line == source.From + i + 1 && content - source.From <= end)
                {
                    int above = i == 0 ? 0 : text.LastIndexOf('\n', i - 1) + 1;
                    bool joins = Enumerable.Range(above, i - above).Any(at => !removed[at] && !char.IsWhiteSpace(text[at]));
                    for (int at = i + 1; at < content - source.From; at++) removed[at] = joins;
                    if (!joins && content - source.From == end) marker = (i + 1, end);
                }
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
            // A selection that took no marker after all leaves the caret after it, in the text.
            if (typed.Length == 0 && marker is var (from, to) && caret == Enumerable.Range(0, from).Count(i => !removed[i]))
                caret = Enumerable.Range(0, to).Count(i => !removed[i]);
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
            // An item or heading that loses the text of its first line stays one, also behind a header, as in a scratchpad's
            // text block. Blanks that the loss leaves after the marker stay text behind the {empty}.
            int held = 0;
            bool restOfDocument = source.From > 0 && source.At(source.From) == 0 &&
                source.Document.Text.AsSpan(source.From).SequenceEqual(source.Text);
            var emptied = source.Document.Blocks.FirstOrDefault(b => b.Start >= source.From && source.At(b.Start) <= start &&
                start <= source.At(b.End) && (b.Kind == BlockKind.Heading ||
                    b.Containers is [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]));
            if (start < end && (wholeDocument || restOfDocument) && emptied is not null &&
                (caret == text.Length || text[caret] is ' ' or '\t' or '\r' or '\n') &&
                (emptied.Kind == BlockKind.Heading ? BareHeading : BareItem).IsMatch(text[lineStart..caret]))
            {
                text = text.Insert(caret, "{empty}");
                held = "{empty}".Length;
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
        int resultCaret = caret + typed.Length + past;
        // Only a mark, typed or just before the caret, can complete a construct.
        const string marks = "*_`#";
        if (style is null && start == end && !marks.Contains(typed[^1]) && (caret == 0 || !marks.Contains(result[caret - 1])))
            return new(result, resultCaret) { Insertions = insertions };
        string? literal = null;
        int literalCaret = 0;
        // Escape the opener in the undo state when the insertion completed a parsed construct.
        var parsed = source.Read(result);
        // What is typed after a closing mark can complete the construct that ends at the caret.
        var completed = Spans(parsed, caret, resultCaret).Where(s => s.OuterStart <= caret && (s.OuterEnd == resultCaret ||
                s.OuterEnd == caret && !Spans(source, start, start).Any(old => old.OuterEnd == start && old.Value.Kind == s.Value.Kind)) &&
            s.Value.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Code or InlineSpanKind.Highlight)
            .OrderBy(s => s.OuterStart).FirstOrDefault();
        if (completed is not null)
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

    /// <summary>Whether only an item's marker is on the line before an offset.</summary>
    public static bool FollowsItemMarker(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        return BareItem.IsMatch(text[(at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1)..at]);
    }

    /// <summary>Whether an offset is beside the {empty} that holds an item open: what is typed there takes its place.</summary>
    public static bool HoldsEmptyItem(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        return EmptyItemAt(text, at) is not null;
    }

    private static readonly Regex BareItem = new(@"^[ \t]*(?:\*+|\.+|[0-9]+\.|-)[ \t]+(?:\[[ xX*]\][ \t]+)?$");

    private static readonly Regex BareHeading = new(@"^(?:=+|#+)[ \t]+$");

    private static readonly Regex EmptyItem = new(@"^[ \t]*(?:=+|#+|\*+|\.+|[0-9]+\.|-)[ \t]+(?:\[[ xX*]\][ \t]+)?(?<empty>\{empty\})$");

    private static readonly Regex Placeholder = new(@"^[ \t]*(?:=+|#+|\*+|\.+|[0-9]+\.|-)[ \t]+(?<empty>\{empty\})(?=[ \t])");

    // A {empty} that holds a marker in front of the blanks and text its first word left: only typing right beside it takes its place.
    private static int? PlaceholderAt(string text, int at)
    {
        int start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        var item = Placeholder.Match(text[start..]);
        int empty = start + item.Groups["empty"].Index;
        return item.Success && (at == empty || at == empty + "{empty}".Length) ? empty : null;
    }

    /// <summary>Where the {empty} is, when an offset is beside one that is the whole text of its item.</summary>
    private static int? EmptyItemAt(string text, int at)
    {
        int start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        int end = text.IndexOfAny(['\r', '\n'], at);
        var item = EmptyItem.Match(text[start..(end < 0 ? text.Length : end)]);
        int empty = start + item.Groups["empty"].Index;
        return item.Success && at >= empty ? empty : null;
    }

    /// <summary>The source ranges of the shown characters, in order.</summary>
    private static List<(int Start, int End)> Shown(FormatSource source) => source.Document.Blocks.SelectMany(block =>
        block.Runs.SelectMany(run => run.Cells.Select((cell, i) => (cell, i))
            .Where(x => x.cell.IsMapped && block.Start + x.cell.Offset >= source.From)
            .Select(x => (source.At(block.Start + x.cell.Offset),
                source.At(block.Start + x.cell.Offset + SourceLength.Of(source.Document, block, run, x.i)))))).ToList();

    private const string MarkCharacters = "*_`#\\";

    /// <summary>Whether a text has a character that can be a format's mark or escape one.</summary>
    internal static bool HasMarks(ReadOnlySpan<char> text) => text.IndexOfAny(MarkCharacters) >= 0;

    private readonly record struct Character(int At, string Text, InlineStyle? Style);

    private static List<Character> Characters(FormatSource source) => source.Document.Blocks.SelectMany(block =>
        block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped && block.Start + cell.Offset >= source.From &&
                !string.IsNullOrWhiteSpace(cell.Text))
            .Select(cell => new Character(source.At(block.Start + cell.Offset), cell.Text, cell.Style.Inline))).ToList();

    private static bool Shows(List<Character> read, List<Character> expected) => read.Count == expected.Count &&
        read.Zip(expected).All(pair => pair.First.Text == pair.Second.Text &&
            (pair.Second.Style is null || pair.First.Style == pair.Second.Style));

    // An edit changes only what it removes and types: literal marks stay literal and formats stay formats. A constrained mark
    // ceases to delimit when a word is put against it, by typing or by deleting what separated them, so both marks of a span
    // that no longer reads are doubled. An escape that no longer hides goes, and marks that a deletion brought together are
    // escaped. The edit has already been made in result, where typed starts at caret.
    private static List<(int At, string Value, SourceOrigin Origin)> KeepAsShown(FormatSource source, bool[]? removed, int start,
        ref string result, ref int caret, string typed, int held = 0)
    {
        // What the edit has put at the caret: the typed text, or a placeholder that shows nothing.
        int at = caret, length = typed.Length + held;
        // Typed marks are syntax that is meant to be read.
        if (HasMarks(typed)) return [];
        int lineStart = start == 0 ? 0 : source.Text.LastIndexOf('\n', start - 1) + 1;
        int lineEnd = source.Text.IndexOf('\n', Math.Min(source.Text.Length, start + (removed?.Count(gone => gone) ?? 0)));
        if (!HasMarks(source.Text.AsSpan(lineStart, (lineEnd < 0 ? source.Text.Length : lineEnd) - lineStart))) return [];

        bool Intact(int from, int to) => removed is null || !removed.AsSpan(from, to - from).Contains(true);
        // How much of the text before each offset is gone.
        var goneBefore = new int[(removed?.Length ?? 0) + 1];
        for (int i = 0; i < removed?.Length; i++) goneBefore[i + 1] = goneBefore[i] + (removed[i] ? 1 : 0);
        int Kept(int offset) => removed is null ? offset : offset - goneBefore[offset];
        var kept = Characters(source).Where(c => removed is null || c.At >= removed.Length || !removed[c.At]).ToList();
        List<Character> expected = [.. kept.Where(c => c.At < start),
            .. typed.EnumerateRunes().Where(r => !Rune.IsWhiteSpace(r)).Select(r => new Character(-1, r.ToString(), null)),
            .. kept.Where(c => c.At >= start)];
        // The spans that are still whole, where the edit left their marks.
        var whole = Spans(source).Where(s => Intact(s.OuterStart, s.InnerStart) && Intact(s.InnerEnd, s.OuterEnd) &&
            Kept(s.InnerStart) < Kept(s.InnerEnd) + (s.InnerStart <= start && start <= s.InnerEnd ? length : 0))
            .Select(s => new Span(Shift(Kept(s.OuterStart), Kept(s.OuterStart) >= at), Shift(Kept(s.InnerStart), Kept(s.InnerStart) > at),
                Shift(Kept(s.InnerEnd), Kept(s.InnerEnd) >= at), Shift(Kept(s.OuterEnd), Kept(s.OuterEnd) > at), s.Value)).ToList();
        int Shift(int offset, bool after) => after ? offset + length : offset;

        static (InlineSpanKind, int, int, int, int) Place(Span span) =>
            (span.Value.Kind, span.OuterStart, span.InnerStart, span.InnerEnd, span.OuterEnd);
        static bool AllRead(List<Span> read, IEnumerable<Span> spans) => read.Select(Place).ToHashSet() is var places &&
            spans.All(span => places.Contains(Place(span)));
        var read = source.Read(result);
        var shown = Characters(read);
        var parsed = Spans(read);
        // A format can be shown the same where its marks are read otherwise, and then not after the next edit.
        if (Shows(shown, expected) && AllRead(parsed, whole)) return [];

        // Escapes that show now go.
        var backslashes = Characters(source).Where(c => c.Text == "\\" && (removed is null || !removed[c.At]))
            .Select(c => Shift(Kept(c.At), Kept(c.At) >= at)).ToHashSet();
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i].Text != "\\" || backslashes.Contains(shown[i].At)) continue;
            int gone = shown[i].At;
            result = result.Remove(gone, 1);
            if (gone < at) at = --caret;
            int Back(int offset) => offset > gone ? offset - 1 : offset;
            whole = whole.Select(s => new Span(Back(s.OuterStart), Back(s.InnerStart), Back(s.InnerEnd), Back(s.OuterEnd), s.Value)).ToList();
            backslashes = backslashes.Select(Back).ToHashSet();
            read = source.Read(result);
            (shown, parsed) = (Characters(read), Spans(read));
            i--;
        }
        if (Shows(shown, expected) && AllRead(parsed, whole)) return [];

        var marks = new List<(int At, string Value, SourceOrigin Origin, bool Opens)>();
        var doubled = new List<Span>();
        // Spans that the edit has brought together can need wider marks on both sides.
        var places = parsed.Select(Place).ToHashSet();
        bool broken = !whole.All(s => places.Contains(Place(s)));
        foreach (var span in whole.Where(s => !places.Contains(Place(s)) || broken && (s.OuterEnd == at || s.OuterStart == at + length))
                     .OrderByDescending(s => s.OuterStart))
        {
            string opener = span.Value.Opener[InlineFormat.AttributesEnd(span.Value.Opener)..];
            if (opener.Length != 1 || span.Value.Closer != opener) continue;
            doubled.Add(span);
            marks.Add((span.InnerEnd, opener, SourceOrigin.Generated, false));
            marks.Add((span.InnerStart, opener, SourceOrigin.Generated, true));
        }
        if (doubled.Count > 0)
        {
            string widened = marks.OrderByDescending(mark => mark.At).Aggregate(result, (text, mark) => text.Insert(mark.At, mark.Value));
            int Before(int offset) => marks.Count(mark => mark.At < offset);
            parsed = Spans(source.Read(widened));
            if (!AllRead(parsed, doubled.Select(s => new Span(s.OuterStart + Before(s.OuterStart), s.InnerStart + Before(s.InnerStart + 1),
                    s.InnerEnd + Before(s.InnerEnd), s.OuterEnd + Before(s.OuterEnd), s.Value))))
                return [];

            result = widened;
            caret += marks.Count(mark => mark.At < at || mark.At == at && mark.Opens);
            var insertions = marks.OrderByDescending(mark => mark.At).Select(mark => (mark.At, mark.Value, mark.Origin)).ToList();
            if (length > 0) insertions.Insert(0, (at, typed, SourceOrigin.Authored));
            return insertions;
        }

        // Marks that a deletion brought together stay the text that they were.
        // A line break is no syntax that the user typed, unlike a space that completes some.
        if (typed.Length > 0 && !typed.Contains('\n')) return [];
        string escaped = result;
        int moved = caret;
        var old = whole.Select(s => s.OuterStart).ToHashSet();
        foreach (var span in parsed.Where(s => !old.Contains(s.OuterStart)).OrderByDescending(s => s.OuterStart))
        {
            int escape = span.OuterStart + InlineFormat.AttributesEnd(span.Value.Opener);
            escaped = escaped.Insert(escape, "\\");
            if (escape < caret) moved++;
        }
        if (escaped != result && Shows(Characters(source.Read(escaped)), expected)) (result, caret) = (escaped, moved);
        return [];
    }
}
