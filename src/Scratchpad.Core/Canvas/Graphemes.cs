using System.Globalization;
using System.Text;

namespace Scratchpad.Core.Canvas;

/// <summary>Grapheme boundaries and word moves in the source of a text.</summary>
internal static class Graphemes
{
    private enum WordClass
    {
        Blank,
        Letters,
        Symbols,

        /// <summary>The end of a line.</summary>
        End,
    }

    public static IEnumerable<string> Of(string text)
    {
        for (int index = 0; index < text.Length;)
        {
            int length = StringInfo.GetNextTextElementLength(text.AsSpan(index));
            yield return text.Substring(index, length);
            index += length;
        }
    }

    /// <summary>The first boundary at or after an offset.</summary>
    public static int Snap(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);

        // A line break always ends a cluster, so that the line holds everything that decides.
        int index = offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;
        while (index < offset)
        {
            index += StringInfo.GetNextTextElementLength(text.AsSpan(index));
        }

        return index;
    }

    public static int Next(string text, int offset) =>
        offset >= text.Length ? text.Length : offset + StringInfo.GetNextTextElementLength(text.AsSpan(offset));

    public static int Previous(string text, int offset)
    {
        if (offset <= 0)
        {
            return 0;
        }

        int index = text.LastIndexOf('\n', offset - 1);
        if (index == offset - 1)
        {
            return index;
        }

        index++;
        while (true)
        {
            int next = index + StringInfo.GetNextTextElementLength(text.AsSpan(index));
            if (next >= offset)
            {
                return index;
            }

            index = next;
        }
    }

    /// <summary>
    /// The start of the next word, by the rules of mdedit's rendered view: a word is a run of letters, digits and underscores,
    /// or of other visible characters, and the end of a line is a stop of its own.
    /// </summary>
    public static int NextWord(string text, int offset)
    {
        WordClass word = ClassAt(text, offset);
        offset = Next(text, offset);
        while (word is WordClass.Letters or WordClass.Symbols && ClassAt(text, offset) == word)
        {
            offset = Next(text, offset);
        }

        return SkipBlanks(text, offset);
    }

    public static int SkipBlanks(string text, int offset)
    {
        while (ClassAt(text, offset) == WordClass.Blank)
        {
            offset = Next(text, offset);
        }

        return offset;
    }

    public static int PreviousWord(string text, int offset)
    {
        offset = Previous(text, offset);
        while (offset > 0 && ClassAt(text, offset) == WordClass.Blank)
        {
            offset = Previous(text, offset);
        }

        WordClass word = ClassAt(text, offset);
        while (word is WordClass.Letters or WordClass.Symbols && offset > 0 && ClassAt(text, Previous(text, offset)) == word)
        {
            offset = Previous(text, offset);
        }

        return offset;
    }

    /// <summary>The word at an offset, by the same rules; empty on a blank and at the end of a line.</summary>
    public static (int Start, int End) WordAt(string text, int offset)
    {
        WordClass word = ClassAt(text, offset);
        int start = offset;
        int end = offset;
        if (word is WordClass.Letters or WordClass.Symbols)
        {
            while (start > 0 && ClassAt(text, Previous(text, start)) == word)
            {
                start = Previous(text, start);
            }

            while (ClassAt(text, end) == word)
            {
                end = Next(text, end);
            }
        }

        return (start, end);
    }

    private static WordClass ClassAt(string text, int offset)
    {
        if (offset >= text.Length || text[offset] == '\n')
        {
            return WordClass.End;
        }

        if (char.IsWhiteSpace(text[offset]))
        {
            return WordClass.Blank;
        }

        Rune.DecodeFromUtf16(text.AsSpan(offset), out Rune rune, out _);
        return Rune.IsLetterOrDigit(rune) || rune.Value == '_' ? WordClass.Letters : WordClass.Symbols;
    }
}
