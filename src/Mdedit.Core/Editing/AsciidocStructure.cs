using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Plans structural edits to AsciiDoc source at rendered caret positions.</summary>
public static class AsciidocStructure
{
    private static readonly Regex Item = new(@"^(?<indent>[ \t]*)(?<marker>\*+|\.+|[0-9]+\.|-|[^\r\n:]+::)(?<space>[ \t]+)(?<task>\[[ xX*]\][ \t]+)?", RegexOptions.Compiled);

    private static (int Start, int End) Line(string text, int at)
    {
        int start = at, end = at;
        while (start > 0 && text[start - 1] is not ('\r' or '\n')) start--;
        while (end < text.Length && text[end] is not ('\r' or '\n')) end++;
        return (start, end);
    }

    private static RenderBlock? Block(RenderDocument doc, int at) =>
        doc.Blocks.FirstOrDefault(b => b.Start <= at && at <= b.End && b.Kind is BlockKind.Paragraph or BlockKind.Code);

    private static bool Safe(RenderBlock block, int at) => !block.InlineSpans.Any(s =>
        block.Start + s.OuterStart < at && at < block.Start + s.OuterEnd);

    private static AsciidocPlan Replace(string text, int start, int length, string value, int caret) =>
        new(text.Remove(start, length).Insert(start, value), caret);

    /// <summary>Splits prose or a list item, or inserts a line break in a listing.</summary>
    public static AsciidocPlan? Enter(RenderDocument doc, int at, bool hard)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (at < 0 || at > doc.Text.Length) return null;
        string text = doc.Text, nl = LineEnding.Of(text);
        var block = Block(doc, at);
        var (start, end) = Line(text, at);
        // The parser can end a paragraph before its editable trailing spaces.
        block ??= doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Paragraph && b.Start >= start &&
            b.End <= at && text.AsSpan(b.End, at - b.End).IndexOfAnyExcept(' ') < 0);
        if (block is null)
        {
            var empty = Item.Match(text[start..end]);
            if (!hard && empty.Success && at == end && string.IsNullOrWhiteSpace(text[(start + empty.Length)..end]))
                return Replace(text, start, end - start, "", start);
            var heading = doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Heading && b.End == at && b.Containers.Length == 0);
            return heading is null || hard ? null : Replace(text, at, 0, nl + nl, at + nl.Length * 2);
        }
        if (!Safe(block, at)) return null;
        if (block.Kind == BlockKind.Code)
        {
            if (at < block.Start || at > block.End || text[start..end].Trim() is "----" or "....") return null;
            return Replace(text, at, 0, nl, at + nl.Length);
        }
        var match = Item.Match(text[start..end]);
        if (match.Success && block.Containers.Length > 0)
        {
            int content = start + match.Length;
            if (at < content) return null;
            if (hard) return Replace(text, at, 0, " +" + nl, at + 2 + nl.Length);
            if (string.IsNullOrWhiteSpace(text[content..end]))
                return Replace(text, start, end - start, "", start);
            string marker = match.Groups["marker"].Value;
            if (marker.EndsWith("::", StringComparison.Ordinal)) return null;
            if (marker.Length > 1 && char.IsDigit(marker[0]) && int.TryParse(marker[..^1], out int n) && n < int.MaxValue)
                marker = (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
            string prefix = match.Groups["indent"].Value + marker + match.Groups["space"].Value +
                (match.Groups["task"].Success ? "[ ] " : "");
            return Replace(text, at, 0, nl + prefix, at + nl.Length + prefix.Length);
        }
        if (block.Containers.Length != 0) return null;
        string insertion = hard ? " +" + nl : nl + nl;
        // A leading blank would turn the new prose line into a literal block.
        if (!hard && at < end && text[at] == ' ') insertion += "{empty}";
        return Replace(text, at, 0, insertion, at + insertion.Length);
    }

    /// <summary>Indents or outdents a list marker or listing line.</summary>
    public static AsciidocPlan? Indent(RenderDocument doc, int at, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (at < 0 || at > doc.Text.Length) return null;
        var block = Block(doc, at);
        if (block is null) return null;
        string text = doc.Text;
        var (start, end) = Line(text, at);
        if (block.Kind == BlockKind.Code)
        {
            if (text[start..end].Trim() is "----" or "....") return null;
            if (!backwards) return Replace(text, start, 0, "    ", at + 4);
            int count = 0;
            if (start < end && text[start] == '\t') count = 1;
            else while (count < 4 && start + count < end && text[start + count] == ' ') count++;
            return count == 0 ? null : Replace(text, start, count, "", Math.Max(start, at - count));
        }
        var m = Item.Match(text[start..end]);
        if (!m.Success || block.Containers.Length == 0 || at < start + m.Length) return null;
        string marker = m.Groups["marker"].Value;
        if (marker.Any(c => c != marker[0]) || marker[0] is not ('*' or '.')) return null;
        int pos = start + m.Groups["marker"].Index;
        if (backwards && marker.Length <= 1) return null;
        if (!backwards)
        {
            if (start == 0) return null;
            int previousEnd = start;
            while (previousEnd > 0 && text[previousEnd - 1] is '\r' or '\n') previousEnd--;
            var (previousStart, _) = Line(text, previousEnd);
            var previous = Item.Match(text[previousStart..previousEnd]);
            if (!previous.Success || previous.Groups["marker"].Value != marker) return null;
        }
        // Keep descendant markers at the same relative depth.
        var positions = new List<int> { pos };
        int next = end;
        while (next < text.Length)
        {
            if (text[next] == '\r') next++;
            if (next < text.Length && text[next] == '\n') next++;
            var (childStart, childEnd) = Line(text, next);
            if (childStart != next || childEnd == childStart) break;
            var child = Item.Match(text[childStart..childEnd]);
            if (!child.Success) break;
            string childMarker = child.Groups["marker"].Value;
            if (childMarker.Any(c => c != marker[0]) || childMarker.Length <= marker.Length) break;
            positions.Add(childStart + child.Groups["marker"].Index);
            next = childEnd;
        }
        string changed = text;
        foreach (int position in positions.AsEnumerable().Reverse())
            changed = backwards ? changed.Remove(position, 1) : changed.Insert(position, marker[..1]);
        return new(changed, at + (backwards ? -1 : 1));
    }

    /// <summary>Joins adjacent prose at its boundary, or unwraps a list item at its start.</summary>
    public static AsciidocPlan? Join(RenderDocument doc, int at, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (at < 0 || at > doc.Text.Length) return null;
        string text = doc.Text;
        var block = Block(doc, at);
        if (block is null || block.Kind != BlockKind.Paragraph || !Safe(block, at)) return null;
        var (start, end) = Line(text, at);
        var item = Item.Match(text[start..end]);
        if (backwards && item.Success && block.Containers.Length > 0 && at == start + item.Length)
        {
            var outdent = Indent(doc, at, true);
            return outdent ?? Replace(text, start, item.Length, "", start);
        }
        if (block.Containers.Length != 0) return null;
        int a, b;
        if (backwards)
        {
            if (at != start || start == 0) return null;
            b = start; a = start;
            while (a > 0 && char.IsWhiteSpace(text[a - 1])) a--;
        }
        else
        {
            if (at != end || end == text.Length) return null;
            a = end; b = end;
            while (b < text.Length && char.IsWhiteSpace(text[b])) b++;
        }
        bool hardBreak = a > 1 && text[a - 1] == '+' && text[a - 2] == ' ';
        int lineBreaks = text[a..b].Count(c => c == '\n') +
            text[a..b].Count(c => c == '\r') - text[a..b].Split("\r\n").Length + 1;
        if (!hardBreak && lineBreaks < 2) return null;
        if (hardBreak) a -= 2;
        var left = doc.Blocks.FirstOrDefault(x => x.Kind == BlockKind.Paragraph && x.Containers.Length == 0 && x.Start <= a && a <= x.End);
        var right = doc.Blocks.FirstOrDefault(x => x.Kind == BlockKind.Paragraph && x.Containers.Length == 0 && x.Start <= b && b <= x.End);
        if (left is null || right is null || !Safe(left, a) || !Safe(right, b)) return null;
        return Replace(text, a, b - a, " ", a + 1);
    }
}
