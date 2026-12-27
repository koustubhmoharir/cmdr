using System.Globalization;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>A logical edit together with the minimal source replacement for its projection.</summary>
public sealed record TextTransaction(ViewEditResult.Replacement Change, EditableText After);

/// <summary>
/// Immutable editable leaf of a prose block. Each leaf has one stack of inline formats.
/// Delimiters belong to the containing spans, never to Text. Position is a stop in Text,
/// whereas Caret belongs to the serialized document (including any displaced delimiters).
/// Structural commands end the leaf transaction and import their resulting structure afresh.
/// </summary>
public sealed class EditableText
{
    private readonly record struct Mark(int Start, int End, InlineSpanKind Kind);
    private readonly Mark[] formats;
    private readonly int start;
    private readonly string closing;
    // Whether a span that needs a word boundary touches the run's start, and its end.
    private readonly (bool Start, bool End) edges;
    private readonly bool asciidoc;
    private readonly int displaced;

    private EditableText(object identity, string text, int position, int start, Mark[] formats,
        string closing, (bool Start, bool End) edges, bool asciidoc)
    {
        Identity = identity;
        Text = text;
        Position = position;
        this.start = start;
        this.formats = formats;
        this.closing = closing;
        this.edges = edges;
        this.asciidoc = asciidoc;
        // A whitespace-adjacent closing delimiter would cease to parse. Keep it before
        // the whitespace in snapshots, while the entire leaf retains its formats.
        displaced = closing.Length == 0 ? 0 : text.Length - text.AsSpan().TrimEnd(' ').Length;
    }

    // The unstyled run owns any still-live punctuation on its neighbouring
    // span. Keeping the original fragment lets deletion undo the displacement
    // exactly, including the author's choice of emphasis delimiters.
    private sealed record Edge(string Original, string Projected, int Start, bool Before, int Count, InlineStyle Style);
    private Edge? Boundary { get; init; }

    internal static EditableText OutsideEmphasis(string original, string projected, int start, bool before,
        string inserted, int count, InlineStyle style) =>
        new(new object(), inserted, inserted.Length, before ? start : start + projected.Length, [], "", default, false)
        {
            Boundary = new(original, projected, start, before, count, style)
        };

    public InlineStyle AdditionalStyle(int offset)
    {
        if (Boundary is not { } edge) return InlineStyle.None;
        int first = edge.Before ? Caret : start - edge.Count;
        return first <= offset && offset < first + edge.Count ? edge.Style : InlineStyle.None;
    }

    public ViewEditResult.Replacement? DeleteAdjacentText(int? wordStart)
    {
        if (Boundary is not { } edge || Position == 0) return null;
        int from = wordStart ?? start + StringInfo.ParseCombiningCharacters(Text)[^1];
        if (from != start) return null;
        string current = edge.Before ? Text + edge.Projected : edge.Projected + Text;
        var change = TextChange.Of(current, edge.Original);
        return new(edge.Start + change.Start, change.Length, change.Text,
            edge.Before ? edge.Start : edge.Start + edge.Original.Length);
    }

    public object Identity { get; }
    public string Text { get; }
    public int Position { get; }
    public int Caret => start + Position + (displaced > 0 && Position > Text.Length - displaced ? closing.Length : 0);
    public bool HasFormat(InlineSpanKind kind) => formats.Any(mark => mark.Kind == kind);
    public bool HasUnnormalizedStyle => displaced != 0;
    public (int Start, int End)? ActiveSpan => formats.Length == 0 ? null :
        (formats[0].Start, formats[0].End + (displaced > 0 ? closing.Length : 0));

    /// <summary>Import one run. All coordinates are local to the host, even for embedded AsciiDoc.</summary>
    public static EditableText? At(FormatSource source, int caret, bool asciidoc, EditableText? previous = null)
    {
        if (previous != null && previous.Caret == caret && previous.Matches(source.Text)) return previous;
        if (caret < 0 || caret > source.Text.Length) return null;
        caret = EditSite.InsertionOffset(source, caret);
        var block = source.Document.Blocks.FirstOrDefault(b => b.End >= source.From &&
            source.At(Math.Max(b.Start, source.From)) <= caret && source.At(b.End) >= caret);
        if (block is null || block.Kind is not (BlockKind.Paragraph or BlockKind.Heading)) return null;
        int Map(int relative) => source.At(Math.Max(source.From, block.Start + relative));
        string value = source.Text;
        int left = caret, right = caret;
        int firstOffset = Map(0), lastOffset = Math.Min(value.Length, Map(block.End - block.Start));
        while (left > firstOffset && value[left - 1] is not ('\n' or '\r')) left--;
        while (right < lastOffset && value[right] is not ('\n' or '\r')) right++;
        var active = new List<Mark>();
        int closeEnd = caret;
        foreach (var span in block.InlineSpans.OrderBy(s => s.OuterEnd - s.OuterStart))
        {
            int outer = Map(span.OuterStart), end = Map(span.OuterEnd);
            int first = Map(span.InnerStart), last = Map(span.InnerEnd);
            if (caret <= outer || caret >= end)
            {
                if (caret <= outer) right = Math.Min(right, outer);
                else left = Math.Max(left, end);
                continue;
            }
            if (caret < first || caret > last || span.Kind is not (InlineSpanKind.Strong or
                InlineSpanKind.Emphasis or InlineSpanKind.Strikethrough or InlineSpanKind.Highlight)) return null;
            active.Add(new(first, last, span.Kind));
            left = Math.Max(left, first);
            right = Math.Min(right, last);
            if (last == closeEnd) closeEnd = end;
        }
        if (left > caret || right < caret || closeEnd > value.Length) return null;
        bool spaceInside = closeEnd > caret && caret > left && value[caret - 1] == ' ';
        var bounded = block.InlineSpans.Where(s => asciidoc || s.Kind is InlineSpanKind.Emphasis or InlineSpanKind.Strong).ToArray();
        return new(new object(), value[left..right], caret - left, left, active.ToArray(), value[caret..closeEnd],
            (bounded.Any(s => Map(s.OuterEnd) == left), bounded.Any(s => Map(s.OuterStart) == right)), asciidoc)
        {
            SpaceInside = spaceInside
        };
    }

    // The source has a space inside the closing marks, before the caret, which is not where the leaf would write it. It can
    // be removed by itself; the language adapter makes every other edit.
    private bool SpaceInside { get; init; }

    private bool Matches(string source)
    {
        int length = Text.Length + closing.Length;
        return start + length <= source.Length && source.AsSpan(start, length).SequenceEqual(Project());
    }

    private string Project() => Text.Insert(Text.Length - displaced, closing);

    /// <summary>Syntax recognition, special objects and constrained outer edges use the language adapter.</summary>
    public TextTransaction? Insert(string typed)
    {
        if (SpaceInside || typed.Length == 0 || typed.Any(c => c is '\r' or '\n' or '\t')) return null;
        // A space at the start of a format is not read inside its marks: the language adapter writes it outside.
        if (typed[0] == ' ' && Position == 0 && formats.Any(mark => mark.Start == start)) return null;
        // A separator before the opener restores its original flanking.
        if (Boundary is { Before: true } edge && typed == " ")
        {
            var next = new EditableText(Identity, Text + typed, Position + 1, start, formats, "", (false, true), false);
            return new(new(Caret, edge.Projected.Length, typed + edge.Original, next.Caret), next);
        }
        if (!HasUnnormalizedStyle && typed.Any(c => !char.IsLetterOrDigit(c) && c != ' ')) return null;
        // Text beside literal marks and escapes can change what they are, which the language adapter reads back.
        // A {empty} beside the caret can be a placeholder, which the adapter replaces.
        if (asciidoc && (AsciidocEditing.HasMarks(Text) || Text.Contains("{empty}", StringComparison.Ordinal))) return null;
        // A word put directly against such a span would stop its marks from being read.
        if (edges.Start && Position == 0 && typed[0] != ' ' || edges.End && Position == Text.Length && typed[^1] != ' ') return null;
        if (typed[0] == ' ' && closing.Length == 0 && (Position == 0 ||
            Text[Position - 1] != ' ' && !char.IsLetterOrDigit(Text[Position - 1]))) return null;
        if (HasUnnormalizedStyle && !asciidoc)
            typed = Escaper.Escape(typed, "x", raw: false);
        return Replace(Position, 0, typed);
    }

    /// <summary>Moving among the trailing spaces stays in the same formatting range.</summary>
    public EditableText? StepInWhitespace(bool forward)
    {
        int next = Position + (forward ? 1 : -1);
        if (SpaceInside || !HasUnnormalizedStyle || next < Text.Length - displaced || next > Text.Length) return null;
        return new(Identity, Text, next, start, formats, closing, edges, asciidoc);
    }

    public TextTransaction? Backspace()
    {
        if (Position == 0) return null;
        if (SpaceInside)
        {
            var shorter = new EditableText(Identity, Text[..(Position - 1)], Position - 1, start, formats, closing, edges, asciidoc);
            return new(new(start + Position - 1, 1, "", start + Position - 1), shorter);
        }
        if (Boundary != null)
        {
            int from = StringInfo.ParseCombiningCharacters(Text)[^1];
            return Replace(from, Position - from, "");
        }
        if (closing.Length == 0) return null;
        if (Position > Text.Length - displaced) return Replace(Position - 1, 1, "");
        int previous = StringInfo.ParseCombiningCharacters(Text[..Position])[^1];
        return DeleteBackTo(start + previous);
    }

    /// <summary>Delete a visible suffix inside the active format. The language
    /// adapter handles atomic objects, escapes and removal of the span itself.</summary>
    public TextTransaction? DeleteBackTo(int offset)
    {
        int at = offset - start;
        if (SpaceInside || closing.Length == 0 || displaced != 0 || at <= 0 || at >= Position ||
            Text.AsSpan(0, at).TrimEnd(' ').IsEmpty ||
            Text.AsSpan().IndexOfAny("\\&{}[]<>") >= 0) return null;
        return Replace(at, Position - at, "");
    }

    private TextTransaction Replace(int at, int length, string inserted)
    {
        string changed = Text.Remove(at, length).Insert(at, inserted);
        var ranges = Array.ConvertAll(formats, m => m with { End = m.End + inserted.Length - length });
        var after = new EditableText(Identity, changed, at + inserted.Length, start, ranges, closing, edges, asciidoc) { Boundary = Boundary };
        // Diff only the affected tail. Identical surrounding source, including authored
        // HTML and alternate delimiter spellings, is never passed through a serializer.
        if (displaced == 0 && after.displaced == 0)
            return new(new(start + at, length, inserted, after.Caret), after);
        if (displaced + inserted.Length - length == after.displaced)
            return new(new(start + at + closing.Length, length, inserted, after.Caret), after);
        int from = Math.Min(at, Math.Min(Text.Length - displaced, after.Text.Length - after.displaced));
        int tail = Text.Length - at - length;
        if (closing.Length != 0) tail = 0;
        string projection = after.Project();
        return new(new(start + from, Text.Length + closing.Length - from - tail,
            projection[from..(projection.Length - tail)], after.Caret), after);
    }
}
