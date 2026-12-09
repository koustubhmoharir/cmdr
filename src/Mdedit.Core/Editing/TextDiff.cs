namespace Mdedit.Core.Editing;

/// <summary>
/// The differences between two texts, as replacements of the current text. A reload of a file changed on disk replaces the buffer's text
/// with the file's, and the folds, the caret and the scroll offset are anchors in the buffer: a replacement that covers only the lines that
/// differ keeps the anchors of every other line where they are.
/// </summary>
public static class TextDiff
{
    /// <summary>
    /// The most lines that the line diff may change. A text that changes more lines than this is replaced as one, with the same replacement
    /// as <see cref="Middle"/>, so that the diff's work and memory stay small.
    /// </summary>
    internal const int MaxEditLines = 1000;

    /// <summary>
    /// The one replacement that turns <paramref name="current"/> into <paramref name="target"/>: the text before and after the first and last
    /// difference is kept, so the rest of the text does not move. A surrogate pair is never split.
    /// </summary>
    /// <returns>The offset of the replacement, how many characters it removes, and the text it inserts.</returns>
    public static (int Start, int Removed, string Inserted) Middle(string current, string target)
    {
        int shorter = Math.Min(current.Length, target.Length);
        int prefix = 0;
        while (prefix < shorter && current[prefix] == target[prefix])
        {
            prefix++;
        }

        if (prefix > 0 && prefix < current.Length && char.IsHighSurrogate(current[prefix - 1]))
        {
            prefix--;
        }

        int suffix = 0;
        while (suffix < shorter - prefix && current[^(suffix + 1)] == target[^(suffix + 1)])
        {
            suffix++;
        }

        if (suffix > 0 && char.IsLowSurrogate(current[^suffix]))
        {
            suffix--;
        }

        int removed = current.Length - prefix - suffix;
        string inserted = target.Substring(prefix, target.Length - prefix - suffix);
        return (prefix, removed, inserted);
    }

    /// <summary>
    /// The replacements that turn <paramref name="current"/> into <paramref name="target"/>, each covering only the characters that differ within
    /// the lines that differ. A line's key is its text without its line break, so a line whose only change is its line break (CRLF for LF, say)
    /// is replaced by the line break alone. The replacements are in ascending order, do not overlap, and are applied from the last to the first.
    /// When the lines that differ are more than <see cref="MaxEditLines"/>, the text is one replacement, as <see cref="Middle"/> gives it.
    /// </summary>
    /// <returns>The offset of each replacement in <paramref name="current"/>, how many characters it removes, and the text it inserts. Empty when the texts are equal.</returns>
    public static IReadOnlyList<(int Start, int Removed, string Inserted)> Replacements(string current, string target)
    {
        if (current == target)
        {
            return [];
        }

        List<string> oldLines = SplitLines(current);
        List<string> newLines = SplitLines(target);
        List<(int Old, int New)>? pairs = MatchedLines(oldLines, newLines);
        if (pairs is null)
        {
            return [Middle(current, target)];
        }

        // Each hunk is refined before any are merged: two lines that differ only in their line breaks are next to each other in the text, and
        // the refinement makes each of them an insertion of its own "\r", which is kept apart from the other by the "\n" between them.
        int[] oldOffsets = Offsets(oldLines);
        int[] newOffsets = Offsets(newLines);
        var replacements = new List<(int Start, int Removed, string Inserted)>();
        foreach (Hunk hunk in Hunks(oldLines, newLines, pairs))
        {
            string oldText = current.Substring(oldOffsets[hunk.OldFrom], oldOffsets[hunk.OldTo] - oldOffsets[hunk.OldFrom]);
            string newText = target.Substring(newOffsets[hunk.NewFrom], newOffsets[hunk.NewTo] - newOffsets[hunk.NewFrom]);
            (int start, int removed, string inserted) = Middle(oldText, newText);
            if (removed > 0 || inserted.Length > 0)
            {
                Add(replacements, (oldOffsets[hunk.OldFrom] + start, removed, inserted));
            }
        }

        return replacements;
    }

    // A run of lines of the current text (OldFrom to OldTo, exclusive) that becomes the lines NewFrom to NewTo of the target.
    private readonly record struct Hunk(int OldFrom, int OldTo, int NewFrom, int NewTo);

    // The lines with their line breaks: \r\n, \n or a lone \r. The last line may have none.
    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = start;
            while (end < text.Length && text[end] is not ('\r' or '\n'))
            {
                end++;
            }

            if (end < text.Length)
            {
                end += text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1;
            }

            lines.Add(text[start..end]);
            start = end;
        }

        return lines;
    }

    // A line's text without its line break: the key that lines are matched by.
    private static string Key(string line) => line.TrimEnd('\r', '\n');

    // The offset of each line's start, and the text's length after the last line: the offset of line i is offsets[i].
    private static int[] Offsets(List<string> lines)
    {
        var offsets = new int[lines.Count + 1];
        for (int i = 0; i < lines.Count; i++)
        {
            offsets[i + 1] = offsets[i] + lines[i].Length;
        }

        return offsets;
    }

    // The lines that the two texts share, as pairs of line indices in ascending order, or null when the lines that differ exceed MaxEditLines.
    // The lines that the ends share are matched first, which is cheap; the diff runs on the lines between them.
    private static List<(int Old, int New)>? MatchedLines(List<string> oldLines, List<string> newLines)
    {
        string[] oldKeys = oldLines.Select(Key).ToArray();
        string[] newKeys = newLines.Select(Key).ToArray();

        int head = 0;
        while (head < oldKeys.Length && head < newKeys.Length && oldKeys[head] == newKeys[head])
        {
            head++;
        }

        int tail = 0;
        while (tail < oldKeys.Length - head && tail < newKeys.Length - head && oldKeys[^(tail + 1)] == newKeys[^(tail + 1)])
        {
            tail++;
        }

        List<(int Old, int New)>? middle = Myers(oldKeys[head..^tail], newKeys[head..^tail]);
        if (middle is null)
        {
            return null;
        }

        var pairs = new List<(int Old, int New)>();
        for (int i = 0; i < head; i++)
        {
            pairs.Add((i, i));
        }

        pairs.AddRange(middle.Select(pair => (pair.Old + head, pair.New + head)));
        for (int i = 0; i < tail; i++)
        {
            pairs.Add((oldKeys.Length - tail + i, newKeys.Length - tail + i));
        }

        return pairs;
    }

    // The hunks between the matched pairs (the lines between two pairs that differ on either side), and each matched pair whose lines differ
    // in their line breaks, in ascending order.
    private static List<Hunk> Hunks(List<string> oldLines, List<string> newLines, List<(int Old, int New)> pairs)
    {
        var hunks = new List<Hunk>();
        (int Old, int New) previous = (-1, -1);
        foreach ((int Old, int New) pair in pairs.Append((oldLines.Count, newLines.Count)))
        {
            if (pair.Old > previous.Old + 1 || pair.New > previous.New + 1)
            {
                hunks.Add(new Hunk(previous.Old + 1, pair.Old, previous.New + 1, pair.New));
            }

            if (pair.Old < oldLines.Count && oldLines[pair.Old] != newLines[pair.New])
            {
                hunks.Add(new Hunk(pair.Old, pair.Old + 1, pair.New, pair.New + 1));
            }

            previous = pair;
        }

        return hunks;
    }

    // Adds a replacement, merged into the last one when it starts where that one ends in the current text.
    private static void Add(List<(int Start, int Removed, string Inserted)> replacements, (int Start, int Removed, string Inserted) replacement)
    {
        if (replacements.Count > 0 && replacements[^1].Start + replacements[^1].Removed == replacement.Start)
        {
            (int start, int removed, string inserted) = replacements[^1];
            replacements[^1] = (start, removed + replacement.Removed, inserted + replacement.Inserted);
        }
        else
        {
            replacements.Add(replacement);
        }
    }

    // The matched pairs of an O(ND) diff (Myers, 1986) of two key sequences: the pairs of equal keys of a longest common subsequence, in
    // ascending order. Null when the edit distance exceeds MaxEditLines. The furthest reaching path of each step is kept for the backtrack.
    private static List<(int Old, int New)>? Myers(string[] a, string[] b)
    {
        int n = a.Length;
        int m = b.Length;
        int limit = Math.Min(n + m, MaxEditLines);
        int offset = limit + 1;
        int[] v = new int[(2 * limit) + 3];
        var trace = new List<int[]>();
        for (int d = 0; d <= limit; d++)
        {
            // The furthest x of each diagonal k in [-d, d] before this step, indexed by k + d.
            var before = new int[(2 * d) + 1];
            for (int k = -d; k <= d; k++)
            {
                before[k + d] = v[k + offset];
            }

            trace.Add(before);
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[k - 1 + offset] < v[k + 1 + offset]) ? v[k + 1 + offset] : v[k - 1 + offset] + 1;
                int y = x - k;
                while (x < n && y < m && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                v[k + offset] = x;
                if (x >= n && y >= m)
                {
                    return Backtrack(trace, d, n, m);
                }
            }
        }

        return null;
    }

    // Walks the trace back from the end to the start and collects the diagonal runs of matched pairs.
    private static List<(int Old, int New)> Backtrack(List<int[]> trace, int distance, int n, int m)
    {
        var pairs = new List<(int Old, int New)>();
        int x = n;
        int y = m;
        for (int d = distance; d > 0; d--)
        {
            int[] before = trace[d];
            int k = x - y;
            int previousK = k == -d || (k != d && before[k - 1 + d] < before[k + 1 + d]) ? k + 1 : k - 1;
            int previousX = before[previousK + d];
            int startX = previousK == k + 1 ? previousX : previousX + 1;
            for (int i = x - 1; i >= startX; i--)
            {
                pairs.Add((i, i - k));
            }

            x = previousX;
            y = previousX - previousK;
        }

        for (int i = x - 1; i >= 0; i--)
        {
            pairs.Add((i, i));
        }

        pairs.Reverse();
        return pairs;
    }
}
