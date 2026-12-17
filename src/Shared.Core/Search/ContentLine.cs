namespace Shared.Core;

/// <summary>
/// One line of a file that matched a content search: its number, the text to show, and the matches inside that text.
/// </summary>
/// <param name="LineNumber">The line's number in the file, counted from 1.</param>
/// <param name="Text">The line without its line break. A line longer than 500 UTF-16 units is cut to a window around its first match.</param>
/// <param name="TextStart">The offset in the full decoded line where <paramref name="Text"/> starts. It is 0 when the line was not cut.</param>
/// <param name="Matches">The matches in <paramref name="Text"/>, in UTF-16 units of <paramref name="Text"/>.</param>
public sealed record ContentLine(int LineNumber, string Text, int TextStart, IReadOnlyList<SearchMatch> Matches)
{
    /// <summary>The longest text that is shown. A longer line is cut around its first match, so a huge line costs little to show.</summary>
    public const int MaxTextLength = 500;

    /// <summary>How many units before the first match the cut window starts, so the match is not at its very edge.</summary>
    private const int ContextBefore = 100;

    /// <summary>
    /// Builds the shown form of a matching line. A line of at most <see cref="MaxTextLength"/> units is kept whole. A longer one
    /// is cut to a window that starts <see cref="ContextBefore"/> units before its first match and never splits a surrogate pair.
    /// The matches are shifted into the window, and those that do not lie inside it are dropped. The first match is the
    /// exception: when it runs past the window's end it is kept clipped to the end, so a match that is longer than the window
    /// is still shown. The caller passes at least one match.
    /// </summary>
    /// <param name="lineNumber">The line's number, counted from 1.</param>
    /// <param name="line">The full decoded line, without its line break.</param>
    /// <param name="matches">The matches on the full line, in order, as <see cref="SearchPattern.Matches"/> returns them.</param>
    internal static ContentLine Create(int lineNumber, string line, IReadOnlyList<SearchMatch> matches)
    {
        if (line.Length <= MaxTextLength)
        {
            return new ContentLine(lineNumber, line, 0, matches);
        }

        int firstStart = matches[0].Start;
        int start = Math.Max(0, firstStart - ContextBefore);
        if (start > 0 && char.IsLowSurrogate(line[start]))
        {
            start--;
        }

        int end = Math.Min(line.Length, start + MaxTextLength);
        if (end < line.Length && char.IsHighSurrogate(line[end - 1]))
        {
            end--;
        }

        int length = end - start;
        var kept = new List<SearchMatch>(matches.Count);
        for (int i = 0; i < matches.Count; i++)
        {
            SearchMatch match = matches[i];
            int relativeStart = match.Start - start;
            int relativeEnd = match.End - start;
            if (relativeStart < 0 || relativeStart >= length)
            {
                continue;
            }

            if (relativeEnd <= length)
            {
                kept.Add(new SearchMatch(relativeStart, match.Length));
            }
            else if (i == 0)
            {
                kept.Add(new SearchMatch(relativeStart, length - relativeStart));
            }
        }

        return new ContentLine(lineNumber, line.Substring(start, length), start, kept);
    }
}
