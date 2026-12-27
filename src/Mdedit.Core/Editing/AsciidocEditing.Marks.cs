using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

// Formats and their marks: what an edit shows, and how it is kept.
public static partial class AsciidocEditing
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

    // The formats whose marks are not read with a blank just inside them.
    private static bool Spaced(InlineSpanKind kind) => kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight;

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

        // Escapes that show now go. While a format here does not read, one on another line shows only until its marks are mended.
        var backslashes = Characters(source).Where(c => c.Text == "\\" && (removed is null || !removed[c.At]))
            .Select(c => Shift(Kept(c.At), Kept(c.At) >= at)).ToHashSet();
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i].Text != "\\" || backslashes.Contains(shown[i].At)) continue;
            int end = result.IndexOf('\n', Math.Min(result.Length, at + length));
            bool elsewhere = shown[i].At < LineStart(result, at) || end >= 0 && shown[i].At > end;
            if (elsewhere && !AllRead(parsed, whole)) continue;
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
        string? wide = null;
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
            string widened = wide = marks.OrderByDescending(mark => mark.At).Aggregate(result, (text, mark) => text.Insert(mark.At, mark.Value));
            int Before(int offset) => marks.Count(mark => mark.At < offset);
            var wider = source.Read(widened);
            if (AllRead(Spans(wider), doubled.Select(s => new Span(s.OuterStart + Before(s.OuterStart), s.InnerStart + Before(s.InnerStart + 1),
                    s.InnerEnd + Before(s.InnerEnd), s.OuterEnd + Before(s.OuterEnd), s.Value))) && Shows(Characters(wider), expected))
            {
                result = widened;
                caret += marks.Count(mark => mark.At < at || mark.At == at && mark.Opens);
                var insertions = marks.OrderByDescending(mark => mark.At).Select(mark => (mark.At, mark.Value, mark.Origin)).ToList();
                if (length > 0) insertions.Insert(0, (at, typed, SourceOrigin.Authored));
                return insertions;
            }
        }

        // Marks that a deletion brought together, or that typing a word put a character between, stay the text that they
        // were. A mark, a space or punctuation that is only inserted can complete syntax that the user types.
        if (typed.Length > 0 && !typed.Contains('\n') && !typed.Any(char.IsLetterOrDigit) && removed?.Contains(true) != true) return [];
        string escaped = result;
        int moved = caret;
        var old = whole.Select(s => s.OuterStart).ToHashSet();
        foreach (var span in parsed.Where(s => !old.Contains(s.OuterStart)).OrderByDescending(s => s.OuterStart))
        {
            int escape = span.OuterStart + InlineFormat.AttributesEnd(span.Value.Opener);
            escaped = escaped.Insert(escape, "\\");
            if (escape < caret) moved++;
        }
        if (escaped != result && Shows(Characters(source.Read(escaped)), expected))
        {
            (result, caret) = (escaped, moved);
            return [];
        }

        // Else {empty} keeps apart what the edit put together, on the one side or the other of what it wrote.
        // The wider marks may need it too.
        int[] starts = removed?.Contains(true) == true && !ListItemLine.IsMatch(source.Text, lineStart) ? [LineStart(result, at)] : [];
        foreach (string? candidate in typed.Contains('\n') ? [] : new[] { result, wide })
        // At the line's start it keeps marks there from reading as a list's marker.
        foreach (int place in new[] { at, at + length }.Concat(starts).Distinct())
        {
            if (candidate is null) continue;
            int before = candidate == result ? 0 : marks.Count(mark => mark.At < place);
            var apart = source.Read(candidate.Insert(place + before, "{empty}"));
            if (!Shows(Characters(apart), expected)) continue;
            if (candidate != result) caret += marks.Count(mark => mark.At < at);
            if (place < at || place == at && length > 0) caret += "{empty}".Length;
            result = apart.Text;
            return [];
        }

        return [];
    }
}
