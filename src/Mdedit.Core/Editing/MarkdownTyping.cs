using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>The literal insertion and, when a completed construct is recognized, its formatting edit.</summary>
public sealed record MarkdownTypingPlan(ViewEditResult.Replacement Literal, ViewEditResult.Replacement? Format)
{
    public EditableText? Live { get; init; }
}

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
        int requested = insertionOffset;
        insertionOffset = EditSite.InsertionOffset(document, insertionOffset);
        if (preserveAdjacent && typed.Contains('`') && InlineCode.TypeInside(MarkdownSyntax.Instance, document, insertionOffset, typed) is { } code)
            return new(code, null);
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
        var literal = new ViewEditResult.Replacement(insertionOffset, 0, literalText,
            insertionOffset + literalText.Length + EditSite.PaddingAfter(document.Text, requested, insertionOffset));
        if (preserveAdjacent && !raw && block != null && typed.Length > 0 && AdjacentEmphasis(document, block, insertionOffset, literalText) is { } preserved)
            return preserved;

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

    // Delimiter flanking is a serialization constraint. A word immediately outside
    // _word_ needs asterisks. At **word:** even an asterisk cannot close before
    // a letter. Keep the punctuation styled in the live run and project it just
    // outside the marks until the caret leaves or the boundary becomes legal.
    private static MarkdownTypingPlan? AdjacentEmphasis(RenderDocument document, RenderBlock block, int at, string inserted)
    {
        foreach (var span in block.InlineSpans)
        {
            if (span.Kind is not (InlineSpanKind.Emphasis or InlineSpanKind.Strong)) continue;
            int start = block.Start + span.OuterStart, end = block.Start + span.OuterEnd;
            if (at != start && at != end) continue;
            bool before = at == start;
            char adjacent = before ? inserted[^1] : inserted[0];
            if (char.IsWhiteSpace(adjacent)) continue;
            int shifted = start + (before ? inserted.Length : 0);
            if (HasSpan(RenderDocument.Parse(document.Text.Insert(at, inserted)), shifted, end - start, span.Kind)) continue;

            // Treat coextensive nested marks as a stack. Punctuation belongs
            // to the entire stack, including both marks in ***word!***.
            var stack = new List<InlineSpan> { span };
            while (block.InlineSpans.FirstOrDefault(s => s.OuterStart == stack[^1].InnerStart &&
                s.OuterEnd == stack[^1].InnerEnd && s.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis) is { } child)
                stack.Add(child);

            string original = document.Text[start..end];
            int open = stack[^1].InnerStart - span.OuterStart;
            int close = span.OuterEnd - stack[^1].InnerEnd;
            string inner = original[open..^close];
            int count = 0;
            while (count < inner.Length)
            {
                char c = before ? inner[count] : inner[inner.Length - count - 1];
                if (!char.IsPunctuation(c) && !char.IsSymbol(c) && !char.IsWhiteSpace(c)) break;
                count++;
            }

            int left = before ? count : 0;
            int right = before ? inner.Length : inner.Length - count;
            string content = inner[left..right];
            // Keep authored delimiters around the remaining word where possible.
            string formatted = count == 0 ? new string('*', open) + inner + new string('*', close)
                : content.Length == 0 ? "" : original[..open] + content + original[^close..];
            string projected = inner[..left] + formatted + inner[right..];
            string replacement = before ? inserted + projected : projected + inserted;
            var candidate = RenderDocument.Parse(document.Text[..start] + replacement + document.Text[end..]);
            if (formatted.Length > 0 && stack.Any(s => !HasSpan(candidate, shifted + left + s.OuterStart - span.OuterStart,
                s.OuterEnd - s.OuterStart - count, s.Kind))) continue;
            if (!PreservesText(document, candidate, block, at, inserted)) continue;

            int caret = before ? start + inserted.Length : start + replacement.Length;
            var change = TextChange.Of(original, replacement);
            var plan = new MarkdownTypingPlan(new(start + change.Start, change.Length, change.Text, caret), null);
            if (count == 0) return plan;
            var style = InlineStyle.None;
            foreach (var mark in stack)
                style |= mark.Kind == InlineSpanKind.Strong ? InlineStyle.Strong : InlineStyle.Emphasis;
            return plan with { Live = EditableText.OutsideEmphasis(original, projected, start, before, inserted, count, style) };
        }
        return null;
    }

    private static bool PreservesText(RenderDocument document, RenderDocument candidate, RenderBlock block, int at, string inserted)
    {
        var (before, after) = BlockText.Split(block, at);
        var shapes = BlockShape.Of(document).ToArray();
        int index = document.Blocks.IndexOf(block);
        shapes[index] = shapes[index] with { Text = before + inserted + after };
        return EditVerifier.Holds(shapes, candidate);
    }

    private static bool HasSpan(RenderDocument source, int start, int length, InlineSpanKind kind) =>
        source.Blocks.Any(block => block.InlineSpans.Any(span => span.Kind == kind &&
            block.Start + span.OuterStart == start && block.Start + span.OuterEnd == start + length));
}
