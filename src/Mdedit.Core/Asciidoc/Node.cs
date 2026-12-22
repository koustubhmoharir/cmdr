using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// A node of the parsed document: what a construct is and which lines it has, before its inline text is read. The tree is built
/// by <see cref="BlockParser"/> and lowered by <see cref="Emitter"/>; a cross reference can name what comes after it, so the
/// whole tree is needed first.
/// </summary>
internal abstract class Node
{
    /// <summary>The offset where the node's block starts.</summary>
    public int Start { get; set; }

    /// <summary>The offset after the node's block.</summary>
    public int End { get; set; }

    /// <summary>The document attributes at the node's place.</summary>
    public required DocumentAttributes Attributes { get; set; }

    /// <summary>The explicit id of the construct, or null.</summary>
    public string? Id { get; set; }

    /// <summary>The text that a cross reference to the construct shows, or null.</summary>
    public string? Reftext { get; set; }

    /// <summary>Whether no blank line is drawn between this block and a neighbour that is tight too.</summary>
    public bool Tight { get; set; }

    /// <summary>The start of the first block lowered from the node, or -1 when there is none.</summary>
    public int EmittedAt { get; set; } = -1;
}

/// <summary>A node with inline text: a paragraph, a heading, a term or a block image.</summary>
internal sealed class TextNode : Node
{
    /// <summary>The lines of text; pieces of one source line have the same <see cref="Line.Break"/>.</summary>
    public required List<Line> Lines { get; init; }

    /// <summary>The level of a heading, 1 to 6; 0 for a paragraph.</summary>
    public int HeadingLevel { get; init; }

    /// <summary>The styles of all the text, such as <see cref="InlineStyle.Strong"/> for a term.</summary>
    public InlineStyle Flags { get; init; }

    /// <summary>Whether each line break is kept.</summary>
    public bool HardBreaks { get; init; }

    /// <summary>Whether the blanks at the start of a line are text (a verse).</summary>
    public bool KeepIndent { get; init; }

    /// <summary>Generated text before the content, such as the dash of an attribution.</summary>
    public string? Prefix { get; init; }

    /// <summary>The <c>[x]</c> of a checklist item, or null.</summary>
    public Line? Checkbox { get; init; }

    /// <summary>Whether the text is an item of a bibliography, where <c>[[[id]]]</c> shows its label.</summary>
    public bool Bibliography { get; init; }

    /// <summary>Whether the lines are one <c>image::</c> block macro.</summary>
    public bool BlockImage { get; init; }

    /// <summary>The <c>subs</c> attribute of the block, or null.</summary>
    public string? Subs { get; init; }

    /// <summary>Whether the text is the term of a description.</summary>
    public bool IsTerm { get; init; }

    /// <summary>Whether the heading is a discrete one, which is not a section.</summary>
    public bool Discrete { get; init; }

    /// <summary>The block title of the construct, which a cross reference shows.</summary>
    public TextNode? Title { get; set; }
}

/// <summary>A code block: a listing, a literal block or a source paragraph.</summary>
internal sealed class CodeNode : Node
{
    public required List<Line> Lines { get; init; }

    /// <summary>The language as written, or null.</summary>
    public string? Language { get; init; }

    /// <summary>The <c>subs</c> attribute of the block, or null.</summary>
    public string? Subs { get; init; }

    /// <summary>The block title of the construct.</summary>
    public TextNode? Title { get; set; }
}

/// <summary>Lines shown dim as written: comments, conditionals, attribute entries, passthroughs and page breaks.</summary>
internal sealed class RawNode : Node
{
    public required List<Line> Lines { get; init; }

    /// <summary>Whether a comment or an entry on the next line joins this node.</summary>
    public bool Open { get; set; }
}

/// <summary>A thematic break.</summary>
internal sealed class BreakNode : Node
{
}

/// <summary>A table.</summary>
internal sealed class TableNode : Node
{
    public required TableData Table { get; init; }

    /// <summary>The block title of the construct.</summary>
    public TextNode? Title { get; set; }
}

/// <summary>An include directive that is a block of its own.</summary>
internal sealed class IncludeNode : Node
{
    /// <summary>The directive's line.</summary>
    public required Line Line { get; init; }

    /// <summary>The target with its attribute references replaced.</summary>
    public required string Target { get; init; }

    /// <summary>The length of the target as written.</summary>
    public required int TargetLength { get; init; }
}

/// <summary>What a container node puts around its children.</summary>
internal enum ContainerShape
{
    /// <summary>Nothing: an open block, which only holds an id.</summary>
    None,
    Quote,
    Alert,
    Bullet,
    Ordered,

    /// <summary>The description of a term.</summary>
    Indent,
}

/// <summary>A node that holds other nodes.</summary>
internal sealed class ContainerNode : Node
{
    public required ContainerShape Shape { get; init; }

    public AlertKind Alert { get; init; }

    /// <summary>The marker of an ordered item.</summary>
    public string? Marker { get; init; }

    /// <summary>Where a written marker is, or -1 for a generated one.</summary>
    public int MarkerOffset { get; init; } = -1;

    public List<Node> Children { get; init; } = [];

    /// <summary>The block title of the construct.</summary>
    public TextNode? Title { get; set; }
}
