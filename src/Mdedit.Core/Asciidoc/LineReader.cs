using System.Collections.Immutable;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// One source line, or what is left of it after a marker or an indentation: the content <c>[Start, End)</c> without trailing
/// white space, and the offset of the line break after it (the text's length for the last line).
/// </summary>
/// <param name="Start">The offset of the first character of the content.</param>
/// <param name="End">The offset after the last character of the content; equal to <paramref name="Start"/> for an empty line.</param>
/// <param name="Break">The offset of the line break that ends the line.</param>
internal readonly record struct Line(int Start, int End, int Break)
{
    /// <summary>Whether the line has no content.</summary>
    public bool IsEmpty => End <= Start;

    /// <summary>The number of characters of the content.</summary>
    public int Length => Math.Max(0, End - Start);

    /// <summary>
    /// Whether the line is a list continuation: a <c>+</c> line that a list item's reader has seen, or the empty line that
    /// took its place. See <see cref="BlockParser"/>.
    /// </summary>
    public bool IsContinuation { get; init; }

    /// <summary>The line without its first <paramref name="count"/> characters.</summary>
    public Line Skip(int count) => this with { Start = Math.Min(End, Start + count) };
}

/// <summary>A position in a list of lines of one source text. The lines of a nested block are a reader of their own.</summary>
internal sealed class LineReader
{
    private readonly string _text;
    private readonly IReadOnlyList<Line> _lines;

    /// <summary>Starts a reader at the first of <paramref name="lines"/>.</summary>
    public LineReader(string text, IReadOnlyList<Line> lines)
    {
        _text = text;
        _lines = lines;
    }

    /// <summary>The index of the next line.</summary>
    public int Position { get; set; }

    /// <summary>Whether there is a next line.</summary>
    public bool HasMore => Position < _lines.Count;

    /// <summary>The next line, which must exist.</summary>
    public Line Peek() => _lines[Position];

    /// <summary>The line <paramref name="ahead"/> lines after the next one, or null past the end.</summary>
    public Line? PeekAt(int ahead) => Position + ahead < _lines.Count ? _lines[Position + ahead] : null;

    /// <summary>Takes the next line, which must exist.</summary>
    public Line Read() => _lines[Position++];

    /// <summary>The content of a line.</summary>
    public ReadOnlySpan<char> Content(Line line) => _text.AsSpan(line.Start, line.Length);

    /// <summary>Skips the empty lines and returns how many there were.</summary>
    public int SkipBlank()
    {
        int skipped = 0;
        while (HasMore && Peek().IsEmpty)
        {
            Position++;
            skipped++;
        }

        return skipped;
    }

    /// <summary>
    /// The lines of a text: a line break is a line feed, a carriage return and line feed, or a carriage return. Trailing spaces
    /// and tabs are not content, and neither is a byte order mark before the first line.
    /// </summary>
    public static ImmutableArray<Line> Split(string text)
    {
        var lines = ImmutableArray.CreateBuilder<Line>();
        int start = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        for (int index = start; index < text.Length; index++)
        {
            char c = text[index];
            if (c is not ('\r' or '\n'))
            {
                continue;
            }

            lines.Add(Trimmed(text, start, index));
            if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                index++;
            }

            start = index + 1;
        }

        if (start < text.Length)
        {
            lines.Add(Trimmed(text, start, text.Length));
        }

        return lines.ToImmutable();
    }

    private static Line Trimmed(string text, int start, int lineBreak)
    {
        int end = lineBreak;
        while (end > start && text[end - 1] is ' ' or '\t' or '\f' or '\v')
        {
            end--;
        }

        return new Line(start, end, lineBreak);
    }
}
