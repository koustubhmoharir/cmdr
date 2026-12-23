using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mdedit.Core.Asciidoc;
using Mdedit.Core.Editing;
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

    /// <inheritdoc/>
    public ImmutableArray<InlineMark> FormatMarks(InlineFormatKind kind) => kind switch
    {
        InlineFormatKind.Bold => [new("*", "*", true), new("**", "**", false)],
        InlineFormatKind.Italic => [new("_", "_", true), new("__", "__", false)],
        _ => [new("#", "#", true), new("##", "##", false)],
    };

    /// <summary>
    /// Backticks (constrained, then unconstrained), then with a passthrough inside them: <c>+x+</c>, <c>++x++</c>, <c>pass:c[x]</c> and
    /// <c>$$x$$</c>. Last, backticks around the text with its troublesome characters written as character references, which a document
    /// cannot redefine as it can attributes: a few characters first, then more. A tab is written as it is, and as a reference only in the
    /// last of those. Where the marks would run into what is beside them,
    /// <c>{empty}</c> keeps them apart. Plain backticks are not offered for a text that Asciidoctor would change in them (see
    /// <see cref="Replaced"/>). A pipe is escaped in a table cell.
    /// </summary>
    /// <inheritdoc/>
    public IReadOnlyList<InlineCodeForm> InlineCodeForms(string code, bool inTableCell, string around)
    {
        ArgumentNullException.ThrowIfNull(code);

        string text = inTableCell ? code.Replace("|", @"\|", StringComparison.Ordinal) : code;
        var contents = new List<string>();
        HashSet<int> symbols = Symbols(code);
        if (symbols.Count == 0)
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

        foreach (string escaped in Escapings.Select(escaping => Escape(code, symbols, escaping, inTableCell)))
        {
            if (!contents.Contains(escaped))
            {
                contents.Add(escaped);
            }
        }

        IEnumerable<InlineCodeForm> marked = contents.SelectMany(content => Marks.Select(mark => new InlineCodeForm(mark.Open, content, mark.Close)));
        IEnumerable<InlineCodeForm> apart = contents.SelectMany(content => Apart.Select(mark => new InlineCodeForm(mark.Open, content, mark.Close)));
        return [.. marked, .. apart];
    }

    private static readonly (string Open, string Close)[] Marks = [("`", "`"), ("``", "``")];

    private static readonly (string Open, string Close)[] Apart = [("{empty}``", "``"), ("``", "``{empty}"), ("{empty}``", "``{empty}")];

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
    /// (see <see cref="Symbols"/>), and in the last set for every character that is no letter, digit or space, and for a tab.
    /// </summary>
    private static string Escape(string code, HashSet<int> symbols, string characters, bool inTableCell)
    {
        bool all = characters == Escapings[^1];
        var written = new StringBuilder();
        int index = 0;
        foreach (Rune rune in code.EnumerateRunes())
        {
            char first = code[index];
            bool reference = symbols.Contains(index) || characters.Contains(first)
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
    /// One character of each thing in a text that Asciidoctor would replace (see <see cref="Replaced"/>): its first character that is
    /// no letter or digit. Every position is looked at once.
    /// </summary>
    private static HashSet<int> Symbols(string code)
    {
        var symbols = new HashSet<int>();
        foreach (Match match in Replaced.Matches(code))
        {
            Group found = match.Groups["found"];
            int symbol = found.Index;
            while (symbol < found.Index + found.Length - 1 && char.IsLetterOrDigit(code[symbol]))
            {
                symbol++;
            }

            symbols.Add(symbol);
        }

        // These take any text up to a closing brace, so one search for the last brace serves all of them.
        int brace = code.LastIndexOf('}');
        foreach (Match match in Setters.Matches(code))
        {
            if (match.Index + match.Length <= brace)
            {
                symbols.Add(match.Index);
            }
        }

        return symbols;
    }

    /// <summary>
    /// What Asciidoctor substitutes inside backticks although this parser shows it as written: attribute references, the textual
    /// replacements (symbols, dashes, the ellipsis, arrows, apostrophes), character references, superscripts and subscripts, the
    /// formulas of <c>stem:</c>, <c>latexmath:</c> and <c>asciimath:</c>, and an address at sign, after which Asciidoctor may see an
    /// email address, and a quoted menu path ("File &gt; Save"), which a document with <c>experimental</c> set shows as a menu. The pattern is a lookahead, so that things that overlap are all found.
    /// </summary>
    private static readonly Regex Replaced = new(
        @"(?=(?<found>\{\w[\w-]*\}|\((?:C|R|TM)\)|--|\.\.\.|->|=>|<-|<=|\w'\w|`'|\^\S+?\^|~\S+?~|(?:stem|latexmath|asciimath):(?:[a-z]+(?:,[a-z-]+)*)?\[|@(?=[\w.-]*\.[a-zA-Z]{2,5}(?![a-zA-Z0-9_]))|&(?:#\d+|#[xX][0-9A-Fa-f]+|\w+);|""(?=[\w&][^""]*"")[^""]*?(?<= )>(?= )[^""]*""))",
        RegexOptions.CultureInvariant);

    /// <summary>The starts of the attribute references that set a value or count.</summary>
    private static readonly Regex Setters = new(@"\{(?:set|counter2?):", RegexOptions.CultureInvariant);
}
