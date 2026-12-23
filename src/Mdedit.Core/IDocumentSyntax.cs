using System.Collections.Immutable;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core;

/// <summary>A way to write inline code: the marks, and what stands between them.</summary>
/// <param name="Open">The source before the content.</param>
/// <param name="Content">The text, as it is written between the marks.</param>
/// <param name="Close">The source after the content.</param>
public sealed record InlineCodeForm(string Open, string Content, string Close)
{
    /// <summary>The whole source of the form.</summary>
    public string Text => Open + Content + Close;
}

/// <summary>
/// A markup language that the document window shows: how its source becomes a <see cref="RenderDocument"/>, and the few operations that depend on
/// the markup. Everything else (layout, caret, search, folds, outline) works on the render model and is the same for every syntax. Implementations
/// have no state and are shared.
/// </summary>
public interface IDocumentSyntax
{
    /// <summary>The name shown to the user, such as <c>Markdown</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Whether the rendered view can be edited. When it cannot, the document has read mode and edit mode (the source) only.
    /// </summary>
    bool CanEditView { get; }

    /// <summary>Parses the source and lowers it to the render model.</summary>
    /// <param name="text">The source.</param>
    /// <param name="colorizer">The colorizer of the code blocks that have a language, or null for no colouring.</param>
    /// <param name="includes">Reads the files the source includes, or null to show each include as written. A syntax without includes ignores it.</param>
    RenderDocument Parse(string text, ICodeColorizer? colorizer = null, IIncludeSource? includes = null);

    /// <summary>
    /// The source of <c>[start, end)</c> made valid on its own: the markup of the inline containers that the range is cut from is added again.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="start">The offset of the first character of the range.</param>
    /// <param name="end">The offset after the last character of the range.</param>
    string CopySource(RenderDocument doc, int start, int end);

    /// <summary>The places a <c>#fragment</c> can name, in document order. See <see cref="HeadingAnchors.Find"/>.</summary>
    /// <param name="doc">The document.</param>
    ImmutableArray<HeadingAnchor> Anchors(RenderDocument doc);

    /// <summary>
    /// The ways to write a text as inline code, the lightest markup first. A form need not work where it is written: the caller takes the
    /// first one that reads back as that text (see <see cref="Editing.InlineCode"/>).
    /// </summary>
    /// <param name="code">The text the code shows: one line, not empty.</param>
    /// <param name="inTableCell">Whether the code is written in a table cell.</param>
    /// <param name="around">The source of the paragraph the code is written in.</param>
    IReadOnlyList<InlineCodeForm> InlineCodeForms(string code, bool inTableCell, string around);

    /// <summary>
    /// The marks that write a format, the usual ones first; empty when the syntax does not have the format. A mark need not work where it is
    /// written (see <see cref="Editing.InlineFormatter"/>).
    /// </summary>
    /// <param name="kind">The format.</param>
    ImmutableArray<InlineMark> FormatMarks(InlineFormatKind kind);
}
