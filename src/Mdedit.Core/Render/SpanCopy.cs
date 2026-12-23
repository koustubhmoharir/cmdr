using System.Text;

namespace Mdedit.Core.Render;

/// <summary>A source slice made valid on its own: the delimiters of the inline containers it is cut from are added again.</summary>
internal static class SpanCopy
{
    /// <summary>The source of <c>[start, end)</c> with the openers and closers it lacks.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="start">The first offset of the range, already clamped.</param>
    /// <param name="end">The offset after the range, already clamped.</param>
    public static string Of(RenderDocument doc, int start, int end)
    {
        var openers = new StringBuilder();
        var closers = new List<string>();
        foreach (RenderBlock block in doc.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans)
            {
                int outerStart = block.Start + span.OuterStart;
                int outerEnd = block.Start + span.OuterEnd;
                int innerStart = block.Start + span.InnerStart;
                int innerEnd = block.Start + span.InnerEnd;

                // A range that starts inside the container gets the part of its opener the range does not have, and a range that
                // ends inside it gets the rest of its closer. Openers go outermost first, closers innermost first.
                // Markup that shows a character of its opener, such as the bracket of a footnote, is closed once it is opened.
                bool opened = outerStart < start && start < innerEnd;
                if (opened)
                {
                    int head = Math.Clamp(Math.Min(start, innerStart) - outerStart, 0, span.Opener.Length);
                    openers.Append(span.Opener.AsSpan(0, head));
                }

                if ((innerStart < end || opened) && end < outerEnd)
                {
                    int tail = Math.Clamp(end - innerEnd, 0, span.Closer.Length);
                    closers.Add(span.Closer.Substring(tail));
                }
            }
        }

        closers.Reverse();
        openers.Append(doc.Text.AsSpan(start, end - start));
        openers.AppendJoin(string.Empty, closers);
        return openers.ToString();
    }
}
