using System.Collections.Immutable;
using Markdig.Syntax;

namespace Mdedit.Core.Render;

/// <summary>
/// The render model of a whole document: its source text and its leaf blocks in document order. Built once from the
/// Markdig AST by <see cref="Lower"/> (or <see cref="Parse"/>); immutable.
/// </summary>
/// <param name="Text">The source text the offsets refer to.</param>
/// <param name="Blocks">The leaf blocks, in document order.</param>
/// <param name="ReferenceKey">
/// The normalized labels of the document's link reference definitions, sorted and joined with line feeds (empty when there are
/// none). A block's lowering can depend on them, so a layout cache keys on it as well as on the block's text.
/// </param>
public sealed record RenderDocument(string Text, ImmutableArray<RenderBlock> Blocks, string ReferenceKey = "")
{
    /// <summary>Source intervals of generated text such as an AsciiDoc reference, indexed by start.</summary>
    public ImmutableDictionary<int, int> ExpansionEnds { get; init; } = ImmutableDictionary<int, int>.Empty;

    // The fold units, computed on first use. Not copied by a with-expression (see the copy constructor), since a copy may have other
    // blocks.
    private ImmutableArray<FoldUnit>? _foldUnits;

    /// <summary>Copies a document for a with-expression, without the cached fold units.</summary>
    private RenderDocument(RenderDocument original)
    {
        Text = original.Text;
        Blocks = original.Blocks;
        ReferenceKey = original.ReferenceKey;
        Anchors = original.Anchors;
        ExpansionEnds = original.ExpansionEnds;
    }

    /// <summary>
    /// The anchors the parser found, in document order, for a syntax whose anchors are written in the source or depend on its attributes. Empty
    /// for Markdown, whose anchors <see cref="HeadingAnchors.Of"/> computes from the headings.
    /// </summary>
    public ImmutableArray<HeadingAnchor> Anchors { get; init; } = ImmutableArray<HeadingAnchor>.Empty;

    /// <summary>
    /// The fold units of the document in order of their head blocks: a section for each container-free heading and a code unit
    /// for each code block. Computed on first use and kept, since the document is immutable.
    /// </summary>
    public ImmutableArray<FoldUnit> FoldUnits => _foldUnits ??= FoldUnitFinder.Of(this);

    /// <summary>Lowers a parsed document to its leaf blocks.</summary>
    /// <param name="text">The source text <paramref name="ast"/> was parsed from. Its offsets are indexes into this string.</param>
    /// <param name="ast">The document, from <c>MdPipeline.Parse(text)</c>.</param>
    /// <param name="colorizer">
    /// The colorizer of the code blocks that have a language, or null for no colouring. It is called once per such block; the
    /// result sets the token of each code cell.
    /// </param>
    public static RenderDocument Lower(string text, MarkdownDocument ast, ICodeColorizer? colorizer = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(ast);

        var lowerer = new Lowerer(text, colorizer);
        ImmutableArray<RenderBlock> blocks = lowerer.Lower(ast);
        return new RenderDocument(text, blocks, lowerer.ReferenceKey);
    }

    /// <summary>Parses <paramref name="text"/> with the mdedit pipeline and lowers it.</summary>
    /// <param name="text">The Markdown source.</param>
    /// <param name="colorizer">The colorizer of the code blocks that have a language, or null for no colouring.</param>
    public static RenderDocument Parse(string text, ICodeColorizer? colorizer = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        return Lower(text, MdPipeline.Parse(text), colorizer);
    }
}
