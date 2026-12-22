using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Mdedit.Core.Asciidoc;

/// <summary>The id of a section as Asciidoctor's <c>Section.generate_id</c> makes it, before a number makes it unique.</summary>
internal static class SectionIds
{
    /// <summary>
    /// What Asciidoctor's replacements turn into character references before an id is made, which drops them: the copyright
    /// marks, the dash, the ellipsis and the arrows.
    /// </summary>
    private static readonly Regex Replaced = new(
        @"\([CR]\)|\(TM\)|\.\.\.|(?:^| )--(?: |$)|(?<=\w)--(?=\w)|->|=>|<-|<=",
        RegexOptions.CultureInvariant);

    /// <summary>The separator of the words of an id: <c>idseparator</c>, <c>_</c> when unset, none when empty.</summary>
    public static string Separator(DocumentAttributes attributes) =>
        attributes.Get("idseparator") is not { } configured ? "_"
        : configured.Length == 0 ? string.Empty
        : configured[..StringInfo.GetNextTextElementLength(configured)];

    /// <summary>The id of a section whose title shows <paramref name="title"/>.</summary>
    public static string Of(string title, DocumentAttributes attributes)
    {
        string prefix = attributes.Get("idprefix") ?? "_";
        string separator = Separator(attributes);
        string words = Replaced.Replace(title, string.Empty).Replace("\u0130", "i\u0307", StringComparison.Ordinal).ToLowerInvariant();
        var text = new StringBuilder(prefix);
        foreach (Rune rune in words.EnumerateRunes())
        {
            if (rune.Value is ' ' or '.' or '-' || IsWord(rune))
            {
                text.Append(rune.ToString());
            }
        }

        if (separator.Length == 0)
        {
            return text.Replace(" ", string.Empty).ToString();
        }

        string id = Join(text.ToString(), separator);
        id = id.EndsWith(separator, StringComparison.Ordinal) ? id[..^separator.Length] : id;
        return prefix.Length == 0 && id.StartsWith(separator, StringComparison.Ordinal) ? id[separator.Length..] : id;
    }

    /// <summary>
    /// Each run of blanks and of the characters that stand for one, the separator among them, as one separator. The separator
    /// <c>-</c> or <c>.</c> leaves <c>_</c> as it is.
    /// </summary>
    private static string Join(string text, string separator)
    {
        string joined = separator is "-" or "." ? " .-" : " .-" + separator;
        var id = new StringBuilder(text.Length);
        bool separated = false;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (joined.Contains(rune.ToString(), StringComparison.Ordinal))
            {
                if (!separated)
                {
                    id.Append(separator);
                }

                separated = true;
            }
            else
            {
                id.Append(rune.ToString());
                separated = false;
            }
        }

        return id.ToString();
    }

    /// <summary>Ruby's word characters: letters, marks, numbers and connectors, and the circled and squared letters.</summary>
    private static bool IsWord(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.OtherNumber
            or UnicodeCategory.ConnectorPunctuation
        || rune.Value is (>= 0x24B6 and <= 0x24E9) or (>= 0x1F130 and <= 0x1F189);
}
