namespace Dbx.Core.Execution;

/// <summary>
/// Maps a character offset of a text to the line it is on. Lines are split at <c>\n</c>; a <c>\r\n</c> is one break.
/// </summary>
/// <remarks>
/// Placeholder substitution never adds or removes line breaks except inside the text of a <c>{{...}}</c> placeholder. So a line of
/// the rendered SQL is the same line of the template when no placeholder spans lines, and an error's line in the sent text maps
/// to the editor's line by adding the editor's first line minus one.
/// </remarks>
internal static class SourceLines
{
    /// <summary>The one-based line that holds the character at <paramref name="offset"/>; an offset past the end is the last line.</summary>
    /// <param name="text">The text.</param>
    /// <param name="offset">The zero-based index of the character.</param>
    public static int LineOf(string text, int offset)
    {
        int end = Math.Clamp(offset, 0, text.Length);
        int line = 1;
        for (int i = 0; i < end; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }
}
