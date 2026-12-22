using System.Collections.Immutable;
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
    /// Backticks (constrained, then unconstrained), then with a passthrough inside them: <c>+x+</c>, <c>++x++</c> and <c>pass:c[x]</c>.
    /// Plain backticks are not offered for a text that Asciidoctor would change in them (see <see cref="Replaced"/>). A pipe is escaped
    /// in a table cell.
    /// </summary>
    /// <inheritdoc/>
    public IReadOnlyList<string> InlineCodeForms(string code, bool inTableCell)
    {
        ArgumentNullException.ThrowIfNull(code);

        string text = inTableCell ? code.Replace("|", @"\|", StringComparison.Ordinal) : code;
        var contents = new List<string>();
        if (!Replaced.IsMatch(code))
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
        return contents.SelectMany(content => new[] { $"`{content}`", $"``{content}``" }).ToArray();
    }

    /// <summary>
    /// What Asciidoctor substitutes inside backticks although this parser shows it as written: attribute references, the textual
    /// replacements (symbols, dashes, the ellipsis, arrows, apostrophes), character references, superscripts and subscripts.
    /// </summary>
    private static readonly Regex Replaced = new(
        @"\{(?:\w[\w-]*|(?:set|counter2?):[^}]*)\}|\((?:C|R|TM)\)|--|\.\.\.|->|=>|<-|<=|\w'\w|`'|\^\S+?\^|~\S+?~|&(?:#\d+|#[xX][0-9A-Fa-f]+|\w+);",
        RegexOptions.CultureInvariant);
}
