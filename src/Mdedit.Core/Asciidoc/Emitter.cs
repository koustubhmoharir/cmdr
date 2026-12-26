using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Lowers the tree of a document to the leaf blocks of the render model, in document order. This part walks the tree and makes
/// the blocks of text; code and includes, and tables, are in the other parts.
/// </summary>
internal sealed partial class Emitter
{
    private readonly string _text;
    private readonly ICodeColorizer? _colorizer;
    private readonly Catalog _catalog;
    private readonly InlineParser _inlines;
    private readonly ContainerStack _containers = new();
    private readonly List<RenderBlock> _blocks = [];
    private bool _tightNext;

    private Emitter(string text, Catalog catalog, ICodeColorizer? colorizer, IIncludeSource? includes)
    {
        _text = text;
        _catalog = catalog;
        _colorizer = colorizer;
        _includes = includes;
        _inlines = new InlineParser(text, catalog);
    }

    /// <summary>Parses and lowers a document.</summary>
    public static RenderDocument Lower(string text, ICodeColorizer? colorizer, IIncludeSource? includes)
    {
        List<Node> nodes = BlockParser.Parse(text);
        Catalog catalog = Catalog.Build(text, nodes);
        var emitter = new Emitter(text, catalog, colorizer, includes);
        emitter.Visit(nodes);

        ImmutableArray<HeadingAnchor> anchors = catalog.Anchors
            .Where(anchor => anchor.Node.EmittedAt >= 0)
            .Select(anchor => new HeadingAnchor(anchor.Id, anchor.Node.EmittedAt))
            .OrderBy(anchor => anchor.Start)
            .ToImmutableArray();
        var document = new RenderDocument(text, emitter._blocks.ToImmutableArray()) { Anchors = anchors };
        return document with { ExpansionEnds = Expansions.Find(document) };
    }

    private void Visit(List<Node> nodes)
    {
        foreach (Node node in nodes)
        {
            int first = _blocks.Count;
            switch (node)
            {
                case TextNode text:
                    Text(text);
                    break;
                case CodeNode code:
                    Code(code);
                    break;
                case RawNode raw:
                    Raw(raw, raw.Lines, raw.Start, raw.End);
                    break;
                case BreakNode:
                    Add(node, BlockKind.ThematicBreak, node.Start, node.End, ImmutableArray<Run>.Empty);
                    break;
                case TableNode table:
                    Table(table);
                    break;
                case IncludeNode include:
                    Include(include);
                    break;
                case ContainerNode container:
                    Container(container);
                    break;
            }

            if (_blocks.Count > first)
            {
                node.EmittedAt = _blocks[first].Start;
            }
        }
    }

    private void Container(ContainerNode node)
    {
        _tightNext |= node.Title is not null;
        Container? entry = node.Shape switch
        {
            ContainerShape.Quote => Render.Container.Quote(isFirstLeaf: false),
            ContainerShape.Alert => Render.Container.ForAlert(node.Alert, isFirstLeaf: false),
            ContainerShape.Bullet => Render.Container.Bullet(_containers.BulletDepth, isFirstLeaf: false),
            ContainerShape.Ordered when node.MarkerOffset >= 0 => Render.Container.Ordered(node.MarkerOffset, node.Marker!, isFirstLeaf: false),
            ContainerShape.Ordered => Render.Container.GeneratedOrdered(node.Marker!, isFirstLeaf: false),
            ContainerShape.Indent => Render.Container.Indent(isFirstLeaf: false),
            _ => null,
        };
        if (entry is not { } opened)
        {
            Visit(node.Children);
            return;
        }

        _containers.Open(opened, listIsLoose: false);
        int leaves = _containers.LeafCount;
        Visit(node.Children);
        if (_containers.LeafCount == leaves && node.Shape is not (ContainerShape.Quote or ContainerShape.Indent))
        {
            // An empty item or admonition still needs a line for its marker or title. An empty description needs none: its
            // block would lie over the term's.
            Add(node, BlockKind.Paragraph, node.Start, node.End, ImmutableArray.Create(new Run(ImmutableArray<Cell>.Empty, 0)));
        }

        _containers.Close();
    }

    private void Text(TextNode node)
    {
        _inlines.StartBlock();
        bool heading = node.HeadingLevel > 0;
        var options = new InlineOptions
        {
            Attributes = node.Attributes,
            Flags = node.Flags,
            HardBreaks = node.HardBreaks,
            KeepIndent = node.KeepIndent,
            Bibliography = node.Bibliography,
            BlockImage = node.BlockImage,
            Subs = BlockSubstitutions.Resolve(node.Subs, Substitutions.Normal),
        };
        var builder = new RunBuilder(node.Start);
        var body = new CellStyle(heading ? StyleRole.Heading : StyleRole.Body, node.Flags, node.HeadingLevel);
        if (node.Checkbox is { } checkbox)
        {
            builder.AddText(_text[checkbox.Start..checkbox.End], Offsets(checkbox.Start, checkbox.Length), new CellStyle(StyleRole.TaskBox), -1);
            builder.AddSynthetic(" ", body);
        }

        if (node.Prefix is { } prefix)
        {
            builder.AddSynthetic(prefix, body);
        }

        Write(builder, _inlines.Parse(node.Lines, options), body, options.KeepIndent);
        Add(
            node,
            heading ? BlockKind.Heading : BlockKind.Paragraph,
            node.Start,
            node.End,
            builder.Finish(),
            node.HeadingLevel,
            spans: Relative(_inlines.Spans, node.Start),
            links: _inlines.Links);
    }

    private static int[] Offsets(int start, int length)
    {
        var offsets = new int[length];
        for (int index = 0; index < length; index++)
        {
            offsets[index] = start + index;
        }

        return offsets;
    }

    private static ImmutableArray<InlineSpan> Relative(IEnumerable<InlineSpan> spans, int start) =>
        spans.Select(span => span with
        {
            OuterStart = span.OuterStart - start,
            OuterEnd = span.OuterEnd - start,
            InnerStart = span.InnerStart - start,
            InnerEnd = span.InnerEnd - start,
        }).ToImmutableArray();

    /// <summary>
    /// Adds the atoms of an inline text to the builder, a line at a time: a kept line break ends the run, another is a space. The
    /// blanks at both ends of a line are not text unless <paramref name="keepIndent"/> or marks made them code.
    /// </summary>
    private static void Write(RunBuilder builder, InlineText text, CellStyle body, bool keepIndent)
    {
        var shown = new List<Atom>(text.Count);
        for (int index = 0; index < text.Count; index++)
        {
            if (!text[index].IsHidden)
            {
                shown.Add(text[index]);
            }
        }

        int start = 0;
        for (int index = 0; index <= shown.Count; index++)
        {
            bool end = index == shown.Count;
            if (!end && !(shown[index].Char == '\n' && shown[index].HardBreak))
            {
                continue;
            }

            int from = start;
            int to = index;
            while (!keepIndent && from < to && IsLineBlank(shown[from]))
            {
                from++;
            }

            while (!keepIndent && to > from && IsLineBlank(shown[to - 1]))
            {
                to--;
            }

            WriteLine(builder, shown, from, to, body);
            if (!end)
            {
                builder.HardBreak(Math.Max(0, shown[index].Offset));
            }

            start = index + 1;
        }
    }

    /// <summary>
    /// Whether an atom at an end of a line is a blank of the line. A blank inside the marks of code is part of the code, as
    /// Asciidoctor keeps it.
    /// </summary>
    private static bool IsLineBlank(Atom atom) => Chars.IsSpace(atom.Char) && (atom.Flags & InlineStyle.Code) == 0;

    /// <summary>Adds the atoms <c>[from, to)</c>, those that share a style and a link together.</summary>
    private static void WriteLine(RunBuilder builder, List<Atom> atoms, int from, int to, CellStyle body)
    {
        while (from < to)
        {
            Atom first = atoms[from];
            int end = from + 1;
            while (end < to && atoms[end].Role == first.Role && atoms[end].Flags == first.Flags && atoms[end].Link == first.Link)
            {
                end++;
            }

            var characters = new char[end - from];
            var offsets = new int[end - from];
            for (int index = from; index < end; index++)
            {
                characters[index - from] = atoms[index].Char is '\n' or '\t' or '\r' ? ' ' : atoms[index].Char;
                offsets[index - from] = atoms[index].Offset < 0 ? Cell.Synthetic : atoms[index].Offset;
            }

            CellStyle style = body with
            {
                Role = first.Role == StyleRole.Body ? body.Role : first.Role,
                Inline = body.Inline | first.Flags,
            };
            builder.AddText(new string(characters), offsets, style, first.Link);
            from = end;
        }
    }

    /// <summary>Lines shown as written, dim.</summary>
    private void Raw(Node node, List<Line> lines, int start, int end)
    {
        var style = new CellStyle(StyleRole.Html);
        ImmutableArray<Run> runs = lines.Select(line => RunBuilder.Line(_text, line.Start, line.End, style, start)).ToImmutableArray();
        Add(node, BlockKind.Raw, start, end, runs);
    }

    /// <summary>Adds a leaf block with the containers it sits in.</summary>
    private void Add(
        Node node,
        BlockKind kind,
        int start,
        int end,
        ImmutableArray<Run> runs,
        int headingLevel = 0,
        string? language = null,
        string? languageId = null,
        TableModel? table = null,
        ImmutableArray<InlineSpan> spans = default,
        ImmutableArray<LinkInfo> links = default)
    {
        (ImmutableArray<Container> chain, _, bool firstInItem) = _containers.Leaf(start);
        bool tight = node.Tight || _tightNext;
        _tightNext = false;
        _blocks.Add(new RenderBlock(kind, start, end, chain, runs, headingLevel, language, languageId, tight, firstInItem, table)
        {
            InlineSpans = spans.IsDefault ? ImmutableArray<InlineSpan>.Empty : spans,
            Links = links.IsDefault ? ImmutableArray<LinkInfo>.Empty : links,
            ContentKey = ContentKey.Of(runs, table),
        });
    }
}
