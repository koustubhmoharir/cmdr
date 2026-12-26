using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Removes redundant editor-added delimiter characters at an explicit save.</summary>
public static class AsciidocNormalization
{
    /// <summary>Positions to remove in descending order. Authored or saved characters are never candidates.</summary>
    public static IReadOnlyList<int> RedundantMarks(RenderDocument document, SourceFragments source)
    {
        if (!source.Regions.Any(r => r is { Saved: false, Origin: SourceOrigin.Generated })) return [];
        string text = document.Text;
        var remove = new SortedSet<int>();
        foreach (RenderBlock block in document.Blocks)
        {
            if (block.Kind is not (BlockKind.Paragraph or BlockKind.Heading)) continue;
            foreach (InlineSpan span in block.InlineSpans)
            {
                if (span.Closer is not ("**" or "__" or "##") ||
                    span.Opener[InlineFormat.AttributesEnd(span.Opener)..] != span.Closer) continue;
                int start = block.Start + span.OuterStart, end = block.Start + span.OuterEnd;
                int open = block.Start + span.InnerStart - 1, close = block.Start + span.InnerEnd;
                // Only demote a freestanding simple word. Punctuation, nesting and
                // multiline text need the more permissive unconstrained syntax.
                if (start < 0 || end > text.Length || open + 1 >= close ||
                    start > 0 && !char.IsWhiteSpace(text[start - 1]) ||
                    end < text.Length && !char.IsWhiteSpace(text[end]) ||
                    !source.CanSimplify(open, 1) || !source.CanSimplify(close, 1) ||
                    !text[(open + 1)..close].All(char.IsLetterOrDigit)) continue;
                remove.Add(open);
                remove.Add(close);
            }
        }
        return remove.Reverse().ToArray();
    }
}
