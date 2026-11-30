using System.Globalization;
using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Makes a JSON Schema <c>pattern</c> readable where cfgedit shows it. A character escape (<c>\uXXXX</c>, <c>\u{…}</c>, <c>\xHH</c>) that denotes a
/// visible character is written as that character, and the tab, line feed, vertical tab, form feed and carriage return become their letter
/// escapes. Every other escape stays exactly as the schema wrote it. This is for display only: validation, saved files and the pattern text
/// itself keep the original.
/// </summary>
internal static class PatternText
{
    // The names of the invisible characters that have one: the C0 controls and the spaces, separators and format characters a reader cannot see.
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x00] = "null",
        [0x01] = "start of heading",
        [0x02] = "start of text",
        [0x03] = "end of text",
        [0x04] = "end of transmission",
        [0x05] = "enquiry",
        [0x06] = "acknowledge",
        [0x07] = "bell",
        [0x08] = "backspace",
        [0x09] = "tab",
        [0x0A] = "line feed",
        [0x0B] = "vertical tab",
        [0x0C] = "form feed",
        [0x0D] = "carriage return",
        [0x0E] = "shift out",
        [0x0F] = "shift in",
        [0x10] = "data link escape",
        [0x11] = "device control one",
        [0x12] = "device control two",
        [0x13] = "device control three",
        [0x14] = "device control four",
        [0x15] = "negative acknowledge",
        [0x16] = "synchronous idle",
        [0x17] = "end of transmission block",
        [0x18] = "cancel",
        [0x19] = "end of medium",
        [0x1A] = "substitute",
        [0x1B] = "escape",
        [0x1C] = "file separator",
        [0x1D] = "group separator",
        [0x1E] = "record separator",
        [0x1F] = "unit separator",
        [0x7F] = "delete",
        [0x85] = "next line (NEL)",
        [0xA0] = "no-break space",
        [0xAD] = "soft hyphen",
        [0x1680] = "ogham space mark",
        [0x180E] = "mongolian vowel separator",
        [0x2000] = "en quad",
        [0x2001] = "em quad",
        [0x2002] = "en space",
        [0x2003] = "em space",
        [0x2004] = "three-per-em space",
        [0x2005] = "four-per-em space",
        [0x2006] = "six-per-em space",
        [0x2007] = "figure space",
        [0x2008] = "punctuation space",
        [0x2009] = "thin space",
        [0x200A] = "hair space",
        [0x200B] = "zero width space",
        [0x200C] = "zero width non-joiner",
        [0x200D] = "zero width joiner",
        [0x200E] = "left-to-right mark",
        [0x200F] = "right-to-left mark",
        [0x2028] = "line separator",
        [0x2029] = "paragraph separator",
        [0x202A] = "left-to-right embedding",
        [0x202B] = "right-to-left embedding",
        [0x202C] = "pop directional formatting",
        [0x202D] = "left-to-right override",
        [0x202E] = "right-to-left override",
        [0x202F] = "narrow no-break space",
        [0x205F] = "medium mathematical space",
        [0x2060] = "word joiner",
        [0x2061] = "function application",
        [0x2062] = "invisible times",
        [0x2063] = "invisible separator",
        [0x2064] = "invisible plus",
        [0x2066] = "left-to-right isolate",
        [0x2067] = "right-to-left isolate",
        [0x2068] = "first strong isolate",
        [0x2069] = "pop directional isolate",
        [0x3000] = "ideographic space",
        [0xFEFF] = "zero width no-break space (BOM)",
    };

    /// <summary>
    /// The pattern with each character escape that denotes a visible character written as that character. A regex syntax character becomes
    /// backslash-escaped, and the escape of U+0000 becomes <c>\0</c> unless a digit follows it. The result is used only when parsing it gives the
    /// same expression tree as the original, so an escape whose meaning depends on its neighbours (<c>\10</c>, <c>a{1}</c>, <c>\cA</c>) and an
    /// unparsable pattern come back unchanged.
    /// </summary>
    /// <param name="pattern">The pattern as the schema wrote it.</param>
    /// <returns>The pattern to show. The original text when nothing changes or the change could alter what the pattern matches.</returns>
    public static string Readable(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        string rewritten = Rewrite(pattern);
        if (rewritten == pattern)
        {
            return pattern;
        }

        if (TryParse(pattern) is not { } original || TryParse(rewritten) is not { } changed)
        {
            return pattern;
        }

        return SameTree(original, changed) ? rewritten : pattern;
    }

    /// <summary>
    /// The character escapes still present in a readable pattern that denote an invisible or unclear character: <c>\uXXXX</c>, <c>\u{…}</c>,
    /// <c>\xHH</c>, <c>\v</c>, <c>\f</c> and <c>\0</c>, but not <c>\t</c>, <c>\n</c> and <c>\r</c>, nor the class escapes such as <c>\s</c>. Each
    /// code point is listed once, in the order of its first appearance, with the escape as it is written and the name of the character.
    /// </summary>
    /// <param name="readable">A pattern as <see cref="Readable"/> returns it.</param>
    /// <returns>The escapes with their names: the name of the character, or its category and code point when it has no name here.</returns>
    public static IReadOnlyList<(string Escape, string Name)> InvisibleEscapes(string readable)
    {
        ArgumentNullException.ThrowIfNull(readable);
        var result = new List<(string Escape, string Name)>();
        var seen = new HashSet<int>();
        int index = 0;
        while (index < readable.Length)
        {
            if (readable[index] != '\\')
            {
                index++;
                continue;
            }

            if (!TryReadEscape(readable, index, out int length, out int codePoint))
            {
                index += Math.Min(2, readable.Length - index);
                continue;
            }

            if (IsListed(codePoint) && seen.Add(codePoint))
            {
                result.Add((readable.Substring(index, length), NameOf(codePoint)));
            }

            index += length;
        }

        return result;
    }

    // Rewrites the character escapes of the pattern; every other character, and every other escape, is copied as written.
    private static string Rewrite(string pattern)
    {
        var result = new StringBuilder(pattern.Length);
        bool inClass = false;
        int index = 0;
        while (index < pattern.Length)
        {
            char c = pattern[index];
            if (c == '\\')
            {
                if (TryReadEscape(pattern, index, out int length, out int codePoint))
                {
                    string source = pattern.Substring(index, length);
                    char next = index + length < pattern.Length ? pattern[index + length] : '\0';
                    result.Append(ReadableOf(codePoint, source, next, inClass));
                    index += length;
                    continue;
                }

                // Any other escape: its backslash and the character after it, copied so the escaped character is not read again.
                result.Append(c);
                if (index + 1 < pattern.Length)
                {
                    result.Append(pattern[index + 1]);
                }

                index += 2;
                continue;
            }

            if (c == '[' && !inClass)
            {
                inClass = true;
            }
            else if (c == ']' && inClass)
            {
                inClass = false;
            }

            result.Append(c);
            index++;
        }

        return result.ToString();
    }

    // The text that shows one escaped code point: the letter escape, the visible character (escaped when it is a syntax character), or the
    // escape as written when the character is invisible.
    private static string ReadableOf(int codePoint, string source, char next, bool inClass)
    {
        switch (codePoint)
        {
            case 0x09:
                return "\\t";
            case 0x0A:
                return "\\n";
            case 0x0B:
                return "\\v";
            case 0x0C:
                return "\\f";
            case 0x0D:
                return "\\r";
            case 0x00 when !char.IsAsciiDigit(next):
                return "\\0";
        }

        if (!IsVisible(codePoint))
        {
            return source;
        }

        string literal = char.ConvertFromUtf32(codePoint);
        return IsSyntax(codePoint, inClass) ? "\\" + literal : literal;
    }

    // The characters that must stay escaped in the pattern: the regex syntax, and inside a class the class syntax.
    private static bool IsSyntax(int codePoint, bool inClass) => inClass
        ? codePoint is '-' or ']' or '\\' or '^'
        : codePoint is '^' or '$' or '\\' or '.' or '*' or '+' or '?' or '(' or ')' or '[' or ']' or '{' or '}' or '|' or '/';

    // The escapes a readable pattern lists: every escape of an invisible code point. The tab, line feed and carriage return have their letters.
    private static bool IsListed(int codePoint) => codePoint is not (0x09 or 0x0A or 0x0D) && !IsVisible(codePoint);

    // A visible character is a letter, number, punctuation mark or symbol. Marks, separators, controls, formats, private use, surrogates and unassigned are not.
    private static bool IsVisible(int codePoint) => CharUnicodeInfo.GetUnicodeCategory(codePoint) switch
    {
        UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber
            or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
            or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
            or UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or UnicodeCategory.ModifierSymbol
            or UnicodeCategory.OtherSymbol => true,
        _ => false,
    };

    // The table's name, else the category of the character, with its code point.
    private static string NameOf(int codePoint)
    {
        if (Names.TryGetValue(codePoint, out string? name))
        {
            return name;
        }

        string category = CharUnicodeInfo.GetUnicodeCategory(codePoint) switch
        {
            UnicodeCategory.Control => "control character",
            UnicodeCategory.Format => "format character",
            UnicodeCategory.PrivateUse => "private-use character",
            UnicodeCategory.Surrogate => "surrogate",
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark => "combining mark",
            UnicodeCategory.OtherNotAssigned => "unassigned",
            UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator => "space character",
            _ => "character",
        };
        return category + " U+" + codePoint.ToString("X4", CultureInfo.InvariantCulture);
    }

    // Reads the character escape at the backslash: \uXXXX (a surrogate pair written as two escapes is one code point), \u{…}, \xHH, and the
    // letter escapes \t \n \v \f \r \0. Any other escape is not a character escape here.
    private static bool TryReadEscape(string text, int index, out int length, out int codePoint)
    {
        length = 0;
        codePoint = 0;
        if (index + 1 >= text.Length)
        {
            return false;
        }

        switch (text[index + 1])
        {
            case 't':
                (length, codePoint) = (2, 0x09);
                return true;
            case 'n':
                (length, codePoint) = (2, 0x0A);
                return true;
            case 'v':
                (length, codePoint) = (2, 0x0B);
                return true;
            case 'f':
                (length, codePoint) = (2, 0x0C);
                return true;
            case 'r':
                (length, codePoint) = (2, 0x0D);
                return true;
            case '0':
                (length, codePoint) = (2, 0x00);
                return true;
            case 'x':
                if (index + 3 < text.Length && IsHex(text[index + 2]) && IsHex(text[index + 3]))
                {
                    (length, codePoint) = (4, HexValue(text[index + 2]) * 16 + HexValue(text[index + 3]));
                    return true;
                }

                return false;
            case 'u':
                return TryReadUnicodeEscape(text, index, out length, out codePoint);
            default:
                return false;
        }
    }

    // The \u part of TryReadEscape: four hex digits, a surrogate pair of two of them, or {hex digits} up to U+10FFFF.
    private static bool TryReadUnicodeEscape(string text, int index, out int length, out int codePoint)
    {
        length = 0;
        codePoint = 0;
        int start = index + 2;
        if (start < text.Length && text[start] == '{')
        {
            long value = 0;
            int digits = 0;
            int position = start + 1;
            while (position < text.Length && IsHex(text[position]))
            {
                value = value * 16 + HexValue(text[position]);
                if (value > 0x10FFFF)
                {
                    return false;
                }

                digits++;
                position++;
            }

            if (digits == 0 || position >= text.Length || text[position] != '}')
            {
                return false;
            }

            (length, codePoint) = (position + 1 - index, (int)value);
            return true;
        }

        if (!IsFourHexAt(text, start))
        {
            return false;
        }

        int high = ReadFourHex(text, start);
        (length, codePoint) = (6, high);
        int second = index + 6;
        if (high is >= 0xD800 and <= 0xDBFF && second + 1 < text.Length && text[second] == '\\' && text[second + 1] == 'u'
            && IsFourHexAt(text, second + 2))
        {
            int low = ReadFourHex(text, second + 2);
            if (low is >= 0xDC00 and <= 0xDFFF)
            {
                (length, codePoint) = (12, 0x10000 + ((high - 0xD800) << 10) + (low - 0xDC00));
            }
        }

        return true;
    }

    private static bool IsHex(char c) => char.IsAsciiHexDigit(c);

    private static int HexValue(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    private static bool IsFourHexAt(string text, int start) =>
        start + 4 <= text.Length && IsHex(text[start]) && IsHex(text[start + 1]) && IsHex(text[start + 2]) && IsHex(text[start + 3]);

    private static int ReadFourHex(string text, int start) =>
        int.Parse(text.AsSpan(start, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    // The parse of a pattern, or null when it is not valid or cannot be translated.
    private static EcmaPattern? TryParse(string text)
    {
        try
        {
            return EcmaPatternParser.Parse(text);
        }
        catch (EcmaRegexException)
        {
            return null;
        }
        catch (EcmaUntranslatableException)
        {
            return null;
        }
    }

    // The same groups and the same tree: the guard that the readable text means what the original means.
    private static bool SameTree(EcmaPattern original, EcmaPattern changed) =>
        original.GroupCount == changed.GroupCount && SameNode(original.Root, changed.Root);

    private static bool SameNode(EcmaNode? a, EcmaNode? b) => (a, b) switch
    {
        (null, null) => true,
        (CharSetNode x, CharSetNode y) => SameSet(x.Set, y.Set),
        (SequenceNode x, SequenceNode y) => SameList(x.Items, y.Items),
        (AlternationNode x, AlternationNode y) => SameList(x.Branches, y.Branches),
        (GroupNode x, GroupNode y) => x.Index == y.Index && SameNode(x.Body, y.Body),
        (RepeatNode x, RepeatNode y) => x.Min == y.Min && x.Max == y.Max && x.Greedy == y.Greedy && SameNode(x.Body, y.Body),
        (AssertionNode x, AssertionNode y) => x.Kind == y.Kind && SameNode(x.Body, y.Body),
        (BackreferenceNode x, BackreferenceNode y) => x.Name == y.Name && x.Number == y.Number && x.Index == y.Index,
        _ => false,
    };

    private static bool SameList(IReadOnlyList<EcmaNode> a, IReadOnlyList<EcmaNode> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int index = 0; index < a.Count; index++)
        {
            if (!SameNode(a[index], b[index]))
            {
                return false;
            }
        }

        return true;
    }

    // Two sets are the same when their ranges are: a set is kept as sorted, merged ranges, so the ranges compare the members.
    private static bool SameSet(CodePointSet a, CodePointSet b)
    {
        if (a.Ranges.Count != b.Ranges.Count)
        {
            return false;
        }

        for (int index = 0; index < a.Ranges.Count; index++)
        {
            if (a.Ranges[index] != b.Ranges[index])
            {
                return false;
            }
        }

        return true;
    }
}
