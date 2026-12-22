using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Asciidoc;
using Mdedit.Core.Render;

namespace Mdedit.Core;

/// <summary>
/// AsciiDoc, read by the rules of Asciidoctor and shown as written: the text is not converted, so that every shown character
/// keeps its place in the source. Its rendered view is read only. Its anchors are the ids of the document and of its sections.
/// </summary>
public sealed class AsciidocSyntax : IDocumentSyntax
{
    private AsciidocSyntax()
    {
    }

    /// <summary>The shared instance.</summary>
    public static AsciidocSyntax Instance { get; } = new();

    /// <inheritdoc/>
    public string Name => "AsciiDoc";

    /// <inheritdoc/>
    public bool CanEditView => false;

    /// <inheritdoc/>
    public RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Emitter.Lower(text, colorizer, includes);
    }

    /// <summary>
    /// The source of <c>[start, end)</c> with the markup of the inline containers it is cut from added again; a range inside a
    /// table is as written. No prefix of the containers around the range is added.
    /// </summary>
    /// <inheritdoc/>
    public string CopySource(RenderDocument doc, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(doc);

        start = Math.Clamp(start, 0, doc.Text.Length);
        end = Math.Clamp(end, start, doc.Text.Length);
        foreach (RenderBlock block in doc.Blocks)
        {
            if (block.Table is not null && block.Start <= start && end <= block.End)
            {
                return doc.Text[start..end];
            }
        }

        return SpanCopy.Of(doc, start, end);
    }

    /// <inheritdoc/>
    public ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);

        return doc.Anchors;
    }

    /// <summary>
    /// Backticks (constrained, then unconstrained), then with a passthrough inside them: <c>+x+</c>, <c>++x++</c>, <c>pass:c[x]</c> and
    /// <c>$$x$$</c>. Last, backticks around the text with its troublesome characters written as character references, which a document
    /// cannot redefine as it can attributes: a few characters first, then more. Where the marks would run into what is beside them,
    /// <c>{empty}</c> keeps them apart. Plain backticks are not offered for a text that Asciidoctor would change in them (see
    /// <see cref="Replaced"/>). A pipe is escaped in a table cell.
    /// </summary>
    /// <inheritdoc/>
    public IReadOnlyList<string> InlineCodeForms(string code, bool inTableCell)
    {
        ArgumentNullException.ThrowIfNull(code);

        string text = inTableCell ? code.Replace("|", @"\|", StringComparison.Ordinal) : code;
        var contents = new List<string>();
        if (!Replaced.IsMatch(code) && !code.Contains('\t'))
        {
            contents.Add(text);
        }

        contents.Add($"+{text}+");

        // A plus at an end would make "+++", which passes the text to the output as markup.
        if (!code.StartsWith('+') && !code.EndsWith('+'))
        {
            contents.Add($"++{text}++");
        }

        contents.Add($"pass:c[{text.Replace("]", @"\]", StringComparison.Ordinal)}]");

        // "$$" in the text would end the passthrough early.
        if (!$"${code}$".Contains("$$", StringComparison.Ordinal))
        {
            contents.Add($"$${text}$$");
        }

        foreach (string escaped in Escapings.Select(escaping => Escape(code, escaping, inTableCell)))
        {
            if (!contents.Contains(escaped))
            {
                contents.Add(escaped);
            }
        }

        string[] marked = contents.SelectMany(content => new[] { $"`{content}`", $"``{content}``" }).ToArray();
        string[] apart = contents.SelectMany(content => new[] { $"{{empty}}``{content}``", $"``{content}``{{empty}}", $"{{empty}}``{content}``{{empty}}" })
            .ToArray();
        return [.. marked, .. apart];
    }

    /// <summary>
    /// The characters that are written as references, from the fewest to all that are no letter, digit or space. Each set has the
    /// characters that Asciidoctor's replacements are made of where they occur.
    /// </summary>
    private static readonly string[] Escapings =
    [
        "",
        "`",
        "`+$\\",
        "`+$\\*_#^~\"'",
        "`+$\\*_#^~\"'[]{}<>()",
        "`+$\\*_#^~\"'[]{}<>():@.|!=-;,?/%&",
    ];

    /// <summary>
    /// A text with character references for the given characters, for one character of each thing that Asciidoctor would replace
    /// (see <see cref="Replaced"/>), for a tab, and in the last set for every character that is no letter, digit or space.
    /// </summary>
    private static string Escape(string code, string characters, bool inTableCell)
    {
        var references = new HashSet<int>();
        foreach (Match match in Replaced.Matches(code))
        {
            // Matches do not overlap, but what follows one can hold another: every position is tried.
            for (int start = match.Index; start < match.Index + match.Length; start++)
            {
                Match at = Replaced.Match(code, start);
                if (at.Success && at.Index == start)
                {
                    int symbol = Enumerable.Range(start, at.Length).FirstOrDefault(index => !char.IsLetterOrDigit(code[index]), start);
                    references.Add(symbol);
                }
            }
        }

        bool all = characters == Escapings[^1];
        var written = new StringBuilder();
        int index = 0;
        foreach (Rune rune in code.EnumerateRunes())
        {
            char first = code[index];
            bool reference = references.Contains(index) || first == '\t' || characters.Contains(first)
                || (all && !Rune.IsLetterOrDigit(rune) && first != ' ' && rune.IsAscii);
            if (reference)
            {
                // Asciidoctor reads a numeric reference only with two digits or more.
                written.Append(CultureInfo.InvariantCulture, $"&#{rune.Value:00};");
            }
            else if (first == '|' && inTableCell)
            {
                written.Append(@"\|");
            }
            else
            {
                written.Append(rune.ToString());
            }

            index += rune.Utf16SequenceLength;
        }

        return written.ToString();
    }

    /// <summary>
    /// What Asciidoctor substitutes inside backticks although this parser shows it as written: attribute references, the textual
    /// replacements (symbols, dashes, the ellipsis, arrows, apostrophes), character references, superscripts and subscripts, and an address at sign, after which Asciidoctor may see an email address.
    /// </summary>
    private static readonly Regex Replaced = new(
        @"\{(?:\w[\w-]*|(?:set|counter2?):[^}]*)\}|\((?:C|R|TM)\)|--|\.\.\.|->|=>|<-|<=|\w'\w|`'|\^\S+?\^|~\S+?~|@(?=[\w.-]*\.[a-zA-Z]{2,5}(?![a-zA-Z0-9_]))|&(?:#\d+|#[xX][0-9A-Fa-f]+|\w+);",
        RegexOptions.CultureInvariant);
}
