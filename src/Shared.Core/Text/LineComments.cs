namespace Shared.Core;

/// <summary>
/// One edit of a line: the <see cref="RemoveLength"/> characters at <see cref="Column"/> are replaced with <see cref="Insert"/>. The columns are
/// UTF-16 units within the line, and the edits of one line do not overlap.
/// </summary>
/// <param name="Line">The index of the line.</param>
/// <param name="Column">The column where the edit starts, within the line.</param>
/// <param name="RemoveLength">The number of characters removed at the column; zero for an insertion.</param>
/// <param name="Insert">The text inserted at the column; empty for a removal.</param>
public readonly record struct LineEdit(int Line, int Column, int RemoveLength, string Insert);

/// <summary>
/// The toggling of a line comment on a range of lines, as an editor's Comment command does. Pure: it works on the lines' text and returns the
/// edits, and the caller applies them.
/// </summary>
/// <remarks>
/// A line is blank when it is empty or white space only, and blank lines are never edited. When every other line of the range starts, after its
/// leading white space, with the prefix, the lines are uncommented: the prefix and one space after it, if there is one, are removed from each of
/// them. Otherwise every other line is commented: the prefix and a space are inserted at the smallest leading white space among them, so that the
/// marks line up. When the range is all blank, the prefix and a space are inserted at column 0 of each line.
/// </remarks>
public static class LineComments
{
    /// <summary>The edits that toggle the line comment <paramref name="prefix"/> on the lines <paramref name="firstLine"/> to <paramref name="lastLine"/> inclusive.</summary>
    /// <param name="lines">The lines of the text, without their line breaks.</param>
    /// <param name="firstLine">The index of the first line of the range.</param>
    /// <param name="lastLine">The index of the last line of the range, at or after <paramref name="firstLine"/>.</param>
    /// <param name="prefix">The comment prefix, such as <c>--</c>. It is not empty.</param>
    /// <returns>The edits, in the order of the lines. Never empty: the range has at least one line, and a range with a non-blank line has an edit on each of its non-blank lines.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The prefix is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The range is not inside the lines, or <paramref name="firstLine"/> is after <paramref name="lastLine"/>.</exception>
    public static IReadOnlyList<LineEdit> Toggle(IReadOnlyList<string> lines, int firstLine, int lastLine, string prefix)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(prefix);
        if (prefix.Length == 0)
        {
            throw new ArgumentException("The comment prefix is empty.", nameof(prefix));
        }

        if (firstLine < 0 || lastLine >= lines.Count || firstLine > lastLine)
        {
            throw new ArgumentOutOfRangeException(nameof(firstLine), $"The lines {firstLine} to {lastLine} are not a range of the {lines.Count} lines.");
        }

        var nonBlank = new List<int>();
        for (int line = firstLine; line <= lastLine; line++)
        {
            if (!IsBlank(lines[line]))
            {
                nonBlank.Add(line);
            }
        }

        if (nonBlank.Count == 0)
        {
            return CommentAt(Enumerable.Range(firstLine, lastLine - firstLine + 1), column: 0, prefix);
        }

        if (nonBlank.All(line => StartsWithPrefix(lines[line], prefix)))
        {
            return nonBlank.Select(line => Uncomment(line, lines[line], prefix)).ToList();
        }

        int column = nonBlank.Min(line => LeadingWhiteSpace(lines[line]));
        return CommentAt(nonBlank, column, prefix);
    }

    /// <summary>The insertions of the prefix and a space at one column of each of the lines.</summary>
    /// <param name="lines">The lines to comment.</param>
    /// <param name="column">The column of the insertion.</param>
    /// <param name="prefix">The comment prefix.</param>
    /// <returns>One insertion per line.</returns>
    private static IReadOnlyList<LineEdit> CommentAt(IEnumerable<int> lines, int column, string prefix) =>
        lines.Select(line => new LineEdit(line, column, RemoveLength: 0, Insert: prefix + " ")).ToList();

    /// <summary>The edit that removes the prefix, and one space after it when there is one, from a line that starts with the prefix after its leading white space.</summary>
    /// <param name="index">The index of the line.</param>
    /// <param name="text">The text of the line.</param>
    /// <param name="prefix">The comment prefix.</param>
    /// <returns>The removal.</returns>
    private static LineEdit Uncomment(int index, string text, string prefix)
    {
        int column = LeadingWhiteSpace(text);
        int length = prefix.Length;
        if (column + length < text.Length && text[column + length] == ' ')
        {
            length++;
        }

        return new LineEdit(index, column, length, string.Empty);
    }

    /// <summary>Whether the text is empty or white space only.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for a blank line.</returns>
    private static bool IsBlank(string text) => LeadingWhiteSpace(text) == text.Length;

    /// <summary>Whether the text starts with the prefix after its leading white space.</summary>
    /// <param name="text">The text.</param>
    /// <param name="prefix">The comment prefix.</param>
    /// <returns>True when the prefix is there.</returns>
    private static bool StartsWithPrefix(string text, string prefix) =>
        text.AsSpan(LeadingWhiteSpace(text)).StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>The number of white space characters at the start of the text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The length of the leading white space, which is the text's length for a blank line.</returns>
    private static int LeadingWhiteSpace(string text)
    {
        int count = 0;
        while (count < text.Length && char.IsWhiteSpace(text[count]))
        {
            count++;
        }

        return count;
    }
}
