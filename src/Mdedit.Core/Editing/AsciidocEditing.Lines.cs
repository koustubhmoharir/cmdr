using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

// What the lines of an edited document are read as, and what holds an empty one open.
public static partial class AsciidocEditing
{
    private static readonly Regex UndoneByALetter = new(@"\G(?::[^:\s][^:\r\n]*:|(?:-{2}|-{4,}|\.{4,}|={4,}|_{4,}|\*{4,}|\+{4,}|/{4,})[ \t]*(?=\r|\n|\z))");

    /// <summary>
    /// Whether the line at an offset is syntax that a letter typed in it can turn into text, as an attribute entry or a
    /// delimiter: deleting that letter would then have to keep the line text, so Backspace right after typing it takes the
    /// typing back instead.
    /// </summary>
    public static bool IsSyntaxALetterBreaks(string text, int at)
    {
        ArgumentNullException.ThrowIfNull(text);
        return UndoneByALetter.IsMatch(text, LineStart(text, Math.Min(at, text.Length)));
    }

    private static readonly Regex BlankLine = new(@"\n[ \t\r]*\n");

    private static int LineStart(string text, int at) => at > 0 ? text.LastIndexOf('\n', at - 1) + 1 : 0;

    private static bool InProse(FormatSource source, int at) => IsWholeDocument(source) && source.Document.Blocks.Any(b =>
        b.Kind == BlockKind.Paragraph && b.Containers.Length == 0 && b.Start <= at && at <= b.End);

    private static bool IsWholeDocument(FormatSource source) => source.From == 0 && source.Document.Text == source.Text &&
        source.At(0) == 0 && source.At(source.Document.Text.Length) == source.Text.Length;

    private static readonly Regex ListItemLine = new(@"\G[ \t]*" + AsciidocStructure.ItemMarker + @"[ \t]+[^ \t\r\n]");

    // What a line can start with that makes it something else than the text of the line before it.
    private static readonly Regex BlockSyntaxStart = new(@"\G(?:(?:" + AsciidocStructure.ItemMarker + @"|=+|#+)[ \t]|:[^:\s][^:\r\n]*:(?=[ \t\r\n]|\z)|" +
        @"(?:-{4,}|\.{4,}|={4,}|_{4,}|\*{4,}|\+{4,}|/{4,}|--|\|===|'''|<<<)[ \t]*(?=\r|\n|\z)|\.[^ .\t\r\n]|\[|//|>|```|" +
        @"[^\r\n]*[^:\r\n]::(?=[ \t\r\n]|\z)|[ \t]+(?=[^ \t\r\n]))");

    /// <summary>
    /// Keeps what the lines at and after an edit are. Block syntax that the edit would leave right after text, such as the
    /// marker of a heading or item, keeps a line break before it, so that it is not shown. Where the edit removed or broke
    /// lines, a line of text that would now be read as something else is kept text behind {empty}.
    /// </summary>
    internal static AsciidocPlan KeepLines(FormatSource source, AsciidocPlan plan, bool broke)
    {
        if (plan.Refusal is not null || plan.Text == source.Text) return plan;
        var (start, length, replacement) = TextChange.Of(source.Text, plan.Text);
        bool lines = replacement.Contains('\n') || source.Text.AsSpan(start, length).Contains('\n');
        string text = plan.Text;
        // The line of the edit's start, those it wrote and the one after it.
        var starts = new List<int> { LineStart(text, start) };
        for (int at = text.IndexOf('\n', start); at >= 0; at = text.IndexOf('\n', at + 1))
        {
            starts.Add(at + 1);
            if (at + 1 > start + replacement.Length) break;
        }

        FormatSource? read = null;
        bool broken = replacement.Contains('\n');
        for (int i = starts.Count - 1; i >= 0; i--)
        {
            int n = starts[i];
            if (n >= text.Length || !BlockSyntaxStart.IsMatch(text, n)) continue;
            // Where the line was, when its start is no part of what the edit wrote. What the edit removed from in front of it
            // leaves a line that the user's own text starts.
            int old = n < start ? n : n >= start + replacement.Length ? n - replacement.Length + length : -1;
            if (old < 0 || old >= source.Text.Length || source.Text[old] != text[n] ||
                !broken && old > 0 && source.Text[old - 1] != '\n') continue;
            // Typing within a line makes of it what the user's text reads as. A removal that brings syntax together does not.
            if (!lines && n == starts[0] && replacement.Length > 0) continue;
            // Only its own text, the line breaks and whether the line above is empty decide what a line is.
            if (!lines && n > start + replacement.Length &&
                !text.AsSpan(LineStart(text, n - 1), n - LineStart(text, n - 1)).IsWhiteSpace() &&
                !source.Text.AsSpan(LineStart(source.Text, old - 1), old - LineStart(source.Text, old - 1)).IsWhiteSpace()) continue;
            // An item right under an item stays one, which needs no reading.
            if (n > 1 && ListItemLine.IsMatch(text, n) && ListItemLine.IsMatch(text, LineStart(text, n - 1))) continue;
            int indent = 0;
            while (text[n + indent] is ' ' or '\t') indent++;
            var was = LineAt(source, old + indent);
            bool prose = was is (BlockKind.Paragraph, _);
            // Only a removed or broken line can make something else of a line of text.
            if (was is (BlockKind.Paragraph, true) && !broke) continue;
            read ??= source.Read(plan.Text);
            var now = LineAt(read, n + indent);
            // Hidden syntax, as the marker of an item, that would now be text keeps a line break before it.
            bool revealed = indent == 0 && now is (BlockKind.Paragraph, true) && was is not (BlockKind.Paragraph, true) &&
                old > 0 && source.Text[old - 1] == '\n';
            if (!revealed && prose && broke && (now?.Kind != BlockKind.Paragraph || was!.Value.First && !now.Value.First))
            {
                var held = Inserted(plan, n, "{empty}", moves: plan.Caret >= n);
                if (LineAt(source.Read(held.Text), n + "{empty}".Length + indent) == was) plan = held;
            }
            else if (revealed)
            {
                plan = Inserted(plan, n, LineEnding.Of(source.Text), moves: plan.Caret > n);
            }
        }
        return plan;

        static AsciidocPlan Inserted(AsciidocPlan plan, int at, string value, bool moves) => plan with
        {
            Text = plan.Text.Insert(at, value),
            Caret = moves ? plan.Caret + value.Length : plan.Caret,
            Literal = plan.Literal is { } literal && at <= literal.Length ? literal.Insert(at, value) : plan.Literal,
            LiteralCaret = plan.LiteralCaret >= at ? plan.LiteralCaret + value.Length : plan.LiteralCaret,
            Insertions = [.. plan.Insertions, (at, value, SourceOrigin.Generated)],
        };
    }

    // The kind of the block that shows the first text on a line from an offset on, and whether that text is at the offset;
    // null where the line shows nothing.
    private static (BlockKind Kind, bool First)? LineAt(FormatSource source, int at)
    {
        int end = source.Text.IndexOf('\n', at);
        if (end < 0) end = source.Text.Length;
        (int At, BlockKind Kind)? first = null;
        foreach (var block in source.Document.Blocks)
        {
            if (source.At(block.End) < at || source.At(block.Start) > end) continue;
            foreach (var cell in block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped))
            {
                int offset = source.At(block.Start + cell.Offset);
                if (offset >= at && offset < end && (first is null || offset < first.Value.At)) first = (offset, block.Kind);
            }
        }
        return first is var (where, kind) ? (kind, where == at) : null;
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

    private static readonly Regex BareItem = new(@"^[ \t]*" + AsciidocStructure.ItemMarker + @"[ \t]+(?:\[[ xX*]\][ \t]+)?$");

    private static readonly Regex BareHeading = new(@"^(?:=+|#+)[ \t]+$");

    private static readonly Regex EmptyItem = new(@"^[ \t]*(?:=+|#+|" + AsciidocStructure.ItemMarker + @")[ \t]+(?:\[[ xX*]\][ \t]+)?(?<empty>\{empty\})$");

    private static readonly Regex Placeholder = new(@"^[ \t]*(?:=+|#+|" + AsciidocStructure.ItemMarker + @")[ \t]+(?<empty>\{empty\})(?=[ \t])");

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
}
