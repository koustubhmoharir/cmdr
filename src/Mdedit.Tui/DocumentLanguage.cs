using Mdedit.Core;
using Shared.Tui;
using Terminal.Gui.Editor.Highlighting;

namespace Mdedit.Tui;

/// <summary>A markup language as the document window takes it: its syntax, and how the source editor highlights it.</summary>
/// <param name="Syntax">The syntax of the language.</param>
/// <param name="Highlighting">The highlighting definition of the source editor, or null for no highlighting.</param>
internal sealed record DocumentLanguage(IDocumentSyntax Syntax, IHighlightingDefinition? Highlighting)
{
    /// <summary>Markdown.</summary>
    public static DocumentLanguage Markdown => new(MarkdownSyntax.Instance, SyntaxHighlighting.Markdown);

    /// <summary>AsciiDoc.</summary>
    public static DocumentLanguage Asciidoc => new(AsciidocSyntax.Instance, SyntaxHighlighting.Asciidoc);

    /// <summary>The name of the command that copies the source of the selection or block, such as <c>Copy Markdown</c>.</summary>
    /// <param name="syntax">The syntax of the source.</param>
    public static string CopySourceName(IDocumentSyntax syntax) => $"Copy {syntax.Name}";
}
