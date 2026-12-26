using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>The literal insertion and, when a completed construct is recognized, its formatting edit.</summary>
public sealed record MarkdownTypingPlan(ViewEditResult.Replacement Literal, ViewEditResult.Replacement? Format);

/// <summary>Plans literal typing followed by an optional Markdown recognition edit.</summary>
public static class MarkdownTyping
{
    /// <summary>Plans the two edits. Format offsets refer to the document after Literal.</summary>
    public static MarkdownTypingPlan Plan(RenderDocument document, int insertionOffset, string typed, bool preserveAdjacent = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentOutOfRangeException.ThrowIfNegative(insertionOffset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(insertionOffset, document.Text.Length);
        var block = document.Blocks.FirstOrDefault(b => insertionOffset >= b.Start && insertionOffset <= b.End);
        bool raw = block != null && (block.Kind is BlockKind.Code or BlockKind.Html or BlockKind.Raw ||
            block.InlineSpans.Any(s => s.Kind == InlineSpanKind.Code && insertionOffset > block.Start + s.OuterStart && insertionOffset < block.Start + s.OuterEnd));
        string prefix = EditSite.LinePrefix(document.Text, insertionOffset);
        var inserted = new StringBuilder();
        bool mayStartBlock = true;
        foreach (char c in typed)
        {
            // Only line-start punctuation needs the preceding source. Once ordinary text has
            // appeared, later characters in this insertion cannot start a block.
            bool needsPrefix = mayStartBlock && "#>-+=.)".Contains(c);
            string escaped = Escaper.Escape(c.ToString(), needsPrefix ? prefix + inserted : "x", raw, block?.Kind == BlockKind.Table);
            inserted.Append(escaped);
            if (!char.IsAsciiDigit(c) && c is not (' ' or '\t')) mayStartBlock = false;
        }
        string literalText = inserted.ToString();
        var literal = new ViewEditResult.Replacement(insertionOffset, 0, literalText, insertionOffset + literalText.Length);
        if (preserveAdjacent && !raw && block != null && typed.Length > 0 && PreserveAdjacentUnderscore(document, block, insertionOffset, literalText) is { } preserved)
            return new(preserved, null);

        if (raw || typed.Length == 0 || (typed.Length == 1 && !"*_~` )".Contains(typed[0])) ||
            (block != null && block.Kind is not (BlockKind.Paragraph or BlockKind.Heading)))
            return new(literal, null);

        string source = document.Text.Insert(insertionOffset, literalText);
        int caret = literal.Caret;
        int lineStart = source.LastIndexOf('\n', caret - 1) + 1;
        string line = source[lineStart..caret];
        var visible = new StringBuilder();
        var offsets = new List<int>();
        for (int i = 0; i < line.Length; i++)
        {
            offsets.Add(i);
            if (line[i] == '\\' && i + 1 < line.Length && line[i + 1] is >= '!' and <= '~' && !char.IsAsciiLetterOrDigit(line[i + 1])) i++;
            visible.Append(line[i]);
        }
        string text = visible.ToString();
        Match match = Regex.Match(text, @"(?:\*\*[^*\r\n]+\*\*|(?<!\*)\*[^*\r\n]+\*(?!\*)|__[^_\r\n]+__|(?<!_)_[^_\r\n]+_(?!_)|~~[^~\r\n]+~~|`[^`\r\n]+`|\[[^\]\r\n]+\]\([^()\r\n]+\))$", RegexOptions.CultureInvariant);
        bool blockMarker = (block == null || block.Kind == BlockKind.Paragraph && block.Containers.Length == 0) && Regex.IsMatch(text, @"^(?:#{1,6}|[-+*]|1\.|>) $", RegexOptions.CultureInvariant);
        if (blockMarker) match = Regex.Match(text, @"^.+ $", RegexOptions.CultureInvariant);
        if (!match.Success) return new(literal, null);
        int start = lineStart + offsets[match.Index];
        if (match.Index > 0 && "*_~`".Contains(text[match.Index - 1])) return new(literal, null);
        if (block != null && block.InlineSpans.Any(s => block.Start + s.OuterStart < insertionOffset && block.Start + s.OuterEnd > start &&
            !(start >= block.Start + s.InnerStart && insertionOffset <= block.Start + s.InnerEnd)))
            return new(literal, null);
        // Remove escapes on the delimiters only; escapes in the content belong to the user.
        string value = match.Value;
        var delimiterIndexes = new HashSet<int>();
        if (blockMarker)
        {
            for (int i = 0; i < value.Length - 1; i++) delimiterIndexes.Add(i);
        }
        else if (value[0] == '[')
        {
            delimiterIndexes.Add(0);
            delimiterIndexes.Add(value.IndexOf(']'));
        }
        else
        {
            int width = value.StartsWith("**") || value.StartsWith("__") || value.StartsWith("~~") ? 2 : 1;
            for (int i = 0; i < width; i++) { delimiterIndexes.Add(i); delimiterIndexes.Add(value.Length - 1 - i); }
        }
        var replacementBuilder = new StringBuilder();
        for (int i = match.Index; i < visible.Length; i++)
        {
            int from = offsets[i];
            int to = i + 1 < offsets.Count ? offsets[i + 1] : line.Length;
            string part = line[from..to];
            if ((delimiterIndexes.Contains(i - match.Index) || value[0] == '`') && part.Length == 2 && part[0] == '\\')
                replacementBuilder.Append(part[1]);
            else replacementBuilder.Append(part);
        }
        string replacement = replacementBuilder.ToString();
        string candidate = source[..start] + replacement + source[caret..];
        var parsed = RenderDocument.Parse(candidate);
        bool recognized = blockMarker || parsed.Blocks.Any(b => b.InlineSpans.Any(s => b.Start + s.OuterStart == start && b.Start + s.OuterEnd == start + replacement.Length));
        if (!recognized) return new(literal, null);
        return new(literal, new ViewEditResult.Replacement(start, caret - start, replacement, start + replacement.Length));
    }

    /// <summary>Changes underscore delimiters only when adjacent typing would otherwise break the existing span.</summary>
    private static ViewEditResult.Replacement? PreserveAdjacentUnderscore(RenderDocument document, RenderBlock block, int at, string inserted)
    {
        foreach (InlineSpan span in block.InlineSpans)
        {
            if (span.Kind is not (InlineSpanKind.Emphasis or InlineSpanKind.Strong) ||
                span.Opener is not ("_" or "__") || span.Closer != span.Opener)
                continue;

            int start = block.Start + span.OuterStart;
            int end = block.Start + span.OuterEnd;
            if (at != start && at != end) continue;

            bool before = at == start;
            string literal = document.Text.Insert(at, inserted);
            int shiftedStart = start + (before ? inserted.Length : 0);
            if (HasSpan(literal, shiftedStart, end - start, span.Kind)) continue;

            string marker = new('*', span.Opener.Length);
            string inner = document.Text[(block.Start + span.InnerStart)..(block.Start + span.InnerEnd)];
            string formatted = marker + inner + marker;
            string replacement = before ? inserted + formatted : formatted + inserted;
            string candidate = document.Text[..start] + replacement + document.Text[end..];
            if (!HasSpan(candidate, shiftedStart, formatted.Length, span.Kind)) continue;

            int caret = before ? start + inserted.Length : start + replacement.Length;
            return new ViewEditResult.Replacement(start, end - start, replacement, caret);
        }

        return null;
    }

    private static bool HasSpan(string source, int start, int length, InlineSpanKind kind) =>
        RenderDocument.Parse(source).Blocks.Any(block => block.InlineSpans.Any(span => span.Kind == kind &&
            block.Start + span.OuterStart == start && block.Start + span.OuterEnd == start + length));
}
