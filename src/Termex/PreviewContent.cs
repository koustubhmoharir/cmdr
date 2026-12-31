namespace Termex;

/// <summary>
/// What a preview displays of a file: its text as it is, or formatted (see <see cref="StructureFormatter"/>). The display's lines are those of
/// this text, and a display offset is read back as an offset of the file's text through it.
/// </summary>
/// <param name="Kind">The kind the text was to be formatted as, or null for the text as it is.</param>
/// <param name="Text">The text displayed.</param>
/// <param name="Layout">The display of <paramref name="Text"/>, with its long lines cut.</param>
/// <param name="Map">The offsets of the file's text and of <paramref name="Text"/>, or null when this is the file's text.</param>
/// <param name="Error">Why the file is shown as it is although it was to be formatted, or null.</param>
internal sealed record PreviewContent(StructureKind? Kind, string Text, PreviewLayout Layout, OffsetMap? Map, string? Error)
{
    /// <summary>Whether <see cref="Text"/> is the formatted one.</summary>
    public bool IsFormatted => Map is not null;

    /// <summary>The file's text as it is.</summary>
    internal static PreviewContent Original(PreviewFile file) => new(null, file.Text, file.Layout, null, null);

    /// <summary>The content of a file for a kind, or its text as it is with a null kind. Formatting can take a while.</summary>
    internal static PreviewContent Of(PreviewFile file, StructureKind? kind)
    {
        if (kind is not { } wanted) return Original(file);
        FormatResult result = StructureFormatter.Format(file.Text, wanted, file.Cut);
        return result.Text is { } text
            ? new PreviewContent(wanted, text, PreviewText.Layout(text), result.Map, null)
            : new PreviewContent(wanted, file.Text, file.Layout, null, result.Error);
    }

    /// <summary>The offset in the file's text of an offset of the display.</summary>
    internal int SourceOffset(int displayOffset)
    {
        // The inserted breaks before the offset are not characters of the text.
        int low = 0;
        int high = Layout.BreakOffsets.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Layout.BreakOffsets[middle] < displayOffset) low = middle + 1;
            else high = middle;
        }

        int offset = displayOffset - low;
        return Map?.ToSource(offset) ?? offset;
    }

    /// <summary>The offset of the display of an offset in the file's text.</summary>
    internal int DisplayOffset(int sourceOffset)
    {
        int offset = Map?.ToFormatted(sourceOffset) ?? sourceOffset;

        // The break at index i of the display comes before the text's character at BreakOffsets[i] - i.
        int low = 0;
        int high = Layout.BreakOffsets.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Layout.BreakOffsets[middle] - middle <= offset) low = middle + 1;
            else high = middle;
        }

        return offset + low;
    }
}

/// <summary>The lines and columns of a text, whose lines end with <c>\n</c>.</summary>
internal static class TextPlaces
{
    /// <summary>The line (from 1) and the column (from 0, in UTF-16 units) of an offset of a text.</summary>
    internal static (int Line, int Column) PlaceOf(string text, int offset)
    {
        ReadOnlySpan<char> before = text.AsSpan(0, Math.Clamp(offset, 0, text.Length));
        return (before.Count('\n') + 1, before.Length - (before.LastIndexOf('\n') + 1));
    }

    /// <summary>The offset of a line and column of a text. A line or column past the end stops at it, before the line break.</summary>
    internal static int OffsetOf(string text, int line, int column)
    {
        int start = 0;
        for (int current = 1; current < line; current++)
        {
            int next = text.IndexOf('\n', start);
            if (next < 0) break;
            start = next + 1;
        }

        int end = text.IndexOf('\n', start);
        if (end < 0) end = text.Length;
        else if (end > start && text[end - 1] == '\r') end--;
        return start + Math.Clamp(column, 0, end - start);
    }
}
