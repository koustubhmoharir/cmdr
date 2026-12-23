namespace Scratchpad.Core;

/// <summary>One line of a source text: its content <c>[Start, End)</c> and where the next line starts.</summary>
internal readonly record struct SourceLine(int Start, int End, int Next);

/// <summary>
/// The lines of a text. A line break is a line feed, a carriage return and line feed, or a carriage return; every other
/// character is content.
/// </summary>
internal sealed class SourceLines
{
    private readonly List<SourceLine> _lines = [];

    public SourceLines(string text)
    {
        Text = text;

        // A byte order mark before the first line is not content.
        int start = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        for (int index = start; index < text.Length; index++)
        {
            char c = text[index];
            if (c is not ('\r' or '\n'))
            {
                continue;
            }

            int next = index + (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1);
            _lines.Add(new SourceLine(start, index, next));
            start = next;
            index = next - 1;
        }

        if (start < text.Length)
        {
            _lines.Add(new SourceLine(start, text.Length, text.Length));
        }
    }

    public string Text { get; }

    public int Count => _lines.Count;

    public SourceLine this[int index] => _lines[index];

    /// <summary>Where a line starts, or the end of the text past the last line.</summary>
    public int Offset(int index) => index < Count ? _lines[index].Start : Text.Length;

    /// <summary>The line as written, without its break.</summary>
    public ReadOnlySpan<char> Raw(int index) => Text.AsSpan(_lines[index].Start, _lines[index].End - _lines[index].Start);

    /// <summary>The line as AsciiDoc reads it, without the blanks at its end.</summary>
    public ReadOnlySpan<char> Content(int index) => Raw(index).TrimEnd(" \t\f\v");

    public bool IsBlank(int index) => Content(index).IsEmpty;

    /// <summary>The first line break of a text, or null.</summary>
    public static string? FirstBreak(string text)
    {
        int index = text.AsSpan().IndexOfAny('\r', '\n');
        return index < 0 ? null
            : text[index] == '\n' ? "\n"
            : index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }
}
