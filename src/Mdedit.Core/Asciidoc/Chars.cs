using System.Globalization;

namespace Mdedit.Core.Asciidoc;

/// <summary>The character classes of the AsciiDoc rules, and the scanning they share.</summary>
internal static class Chars
{
    /// <summary>A space or a tab.</summary>
    public static bool IsBlank(char c) => c is ' ' or '\t';

    /// <summary>The white space of the rules: a blank or a line break. A no-break space is not one.</summary>
    public static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f' or '\v';

    /// <summary>A word character: a letter, a mark, a decimal digit or a connector such as <c>_</c>.</summary>
    public static bool IsWord(char c)
    {
        if (c < 128)
        {
            return char.IsAsciiLetterOrDigit(c) || c == '_';
        }

        return char.GetUnicodeCategory(c) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;
    }

    /// <summary>The number of blanks at the start of <paramref name="text"/> from <paramref name="from"/>.</summary>
    public static int Blanks(ReadOnlySpan<char> text, int from = 0)
    {
        int index = from;
        while (index < text.Length && IsBlank(text[index]))
        {
            index++;
        }

        return index - from;
    }

    /// <summary>The number of times <paramref name="c"/> repeats in <paramref name="text"/> from <paramref name="from"/>.</summary>
    public static int Repeats(ReadOnlySpan<char> text, char c, int from = 0)
    {
        int index = from;
        while (index < text.Length && text[index] == c)
        {
            index++;
        }

        return index - from;
    }

    /// <summary>
    /// A name of an anchor or an id: a letter, <c>_</c> or <c>:</c>, then word characters, <c>-</c>, <c>:</c> and <c>.</c>. Returns its
    /// length at <paramref name="from"/>, 0 when there is none.
    /// </summary>
    public static int IdLength(ReadOnlySpan<char> text, int from)
    {
        if (from >= text.Length || !(char.IsLetter(text[from]) || text[from] is '_' or ':'))
        {
            return 0;
        }

        int index = from + 1;
        while (index < text.Length && (IsWord(text[index]) || text[index] is '-' or ':' or '.'))
        {
            index++;
        }

        return index - from;
    }
}
