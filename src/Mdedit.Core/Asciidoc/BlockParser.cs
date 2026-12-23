namespace Mdedit.Core.Asciidoc;

/// <summary>Where a block is read from, which decides what a line can start.</summary>
/// <param name="TextOnly">Whether only text is read: the lines right after a list item's marker line.</param>
/// <param name="List">The kind of list whose item the lines are in, or null.</param>
/// <param name="Sections">Whether a section title is one here: at the level of the document, not inside a block or an item.</param>
internal readonly record struct BlockContext(bool TextOnly = false, ListKind? List = null, bool Sections = false);

/// <summary>
/// Builds the tree of a document, following the block rules of Asciidoctor. This part reads metadata lines and chooses what a
/// block is; the delimited blocks, paragraphs, lists and the header are in the other parts.
/// </summary>
/// <remarks>
/// Nothing is evaluated: a conditional directive is a raw line and both of its branches are read, and an include directive is a
/// node that the lowering resolves. Blocks and lists nest to <see cref="MaxDepth"/>; beyond that their lines are paragraphs.
/// </remarks>
internal sealed partial class BlockParser
{
    /// <summary>The deepest nesting of delimited blocks, lists and quotes.</summary>
    public const int MaxDepth = 32;

    private readonly string _text;
    private DocumentAttributes _attributes = DocumentAttributes.Default;
    private int _depth;
    private int _cellDepth;
    private bool _bibliography;

    private BlockParser(string text) => _text = text;

    /// <summary>The nodes of a document, in source order.</summary>
    public static List<Node> Parse(string text)
    {
        var parser = new BlockParser(text);
        var reader = new LineReader(text, LineReader.Split(text));
        var nodes = new List<Node>();
        parser.Header(reader, nodes);
        parser.Sequence(reader, nodes, new BlockContext(Sections: true));
        return nodes;
    }

    private void Sequence(LineReader reader, List<Node> nodes, BlockContext context)
    {
        while (reader.HasMore)
        {
            int before = reader.Position;
            Next(reader, nodes, context);
            if (reader.Position == before)
            {
                // No rule took the line; it is shown as written, so that reading always ends.
                AddRaw(nodes, reader.Read());
            }
        }
    }

    /// <summary>Reads the metadata lines at the reader and the block after them, if any.</summary>
    private void Next(LineReader reader, List<Node> nodes, BlockContext context)
    {
        int skipped = SkipBlank(reader, nodes);
        var metadata = new BlockMetadata();
        while (reader.HasMore && TryMetadata(reader, nodes, metadata, context.TextOnly))
        {
            SkipBlank(reader, nodes);
        }

        if (!reader.HasMore)
        {
            return;
        }

        CloseRaw(nodes);
        if (context.Sections && metadata.Style is not ("discrete" or "float") && TrySectionTitle(reader, out SectionTitle title))
        {
            nodes.Add(Heading(title, metadata, discrete: false));
            return;
        }

        int count = nodes.Count;
        Block(reader, nodes, metadata, context with { TextOnly = context.TextOnly && skipped == 0 }, skipped);
        if (metadata.Title is not null && nodes.Count > count)
        {
            Titled(nodes[count], metadata.Title);
        }
    }

    private static void Titled(Node node, TextNode title)
    {
        switch (node)
        {
            case TextNode text:
                text.Title = title;
                text.Tight = true;
                break;
            case CodeNode code:
                code.Title = title;
                code.Tight = true;
                break;
            case TableNode table:
                table.Title = title;
                table.Tight = true;
                break;
            case ContainerNode container:
                container.Title = title;
                break;
        }
    }

    private static int SkipBlank(LineReader reader, List<Node> nodes)
    {
        int skipped = reader.SkipBlank();
        if (skipped > 0)
        {
            CloseRaw(nodes);
        }

        return skipped;
    }

    private static void CloseRaw(List<Node> nodes)
    {
        if (nodes.Count > 0 && nodes[^1] is RawNode raw)
        {
            raw.Open = false;
        }
    }

    /// <summary>Adds a line that is shown as written, joined to the raw node just before it.</summary>
    private void AddRaw(List<Node> nodes, Line line)
    {
        if (nodes.Count > 0 && nodes[^1] is RawNode { Open: true } raw)
        {
            raw.Lines.Add(line);
            raw.End = line.End;
            return;
        }

        nodes.Add(new RawNode { Attributes = _attributes, Lines = [line], Start = line.Start, End = line.End, Open = true });
    }

    /// <summary>Takes the next line when it is metadata of the block after it or a line with no block of its own.</summary>
    private bool TryMetadata(LineReader reader, List<Node> nodes, BlockMetadata metadata, bool textOnly)
    {
        Line line = reader.Peek();
        ReadOnlySpan<char> content = reader.Content(line);
        if (content.IsEmpty)
        {
            return false;
        }

        if (content[0] == '[' && LineRules.IsBlockAttributes(content))
        {
            reader.Position++;
            ApplyAttributeLine(content, metadata);
            if (metadata.AttributeStart < 0)
            {
                metadata.AttributeStart = line.Start;
            }

            return true;
        }

        if (content[0] == '/' && TryComment(reader, nodes))
        {
            metadata.AttributeStart = -1;
            return true;
        }

        if (textOnly)
        {
            return false;
        }

        if (LineRules.IsConditional(content))
        {
            reader.Position++;
            AddRaw(nodes, line);
            metadata.AttributeStart = -1;
            return true;
        }

        if (content[0] == ':' && TryAttributeEntry(reader, nodes))
        {
            metadata.AttributeStart = -1;
            return true;
        }

        if (LineRules.IsBlockTitle(content))
        {
            reader.Position++;
            CloseRaw(nodes);
            var title = new TextNode
            {
                Attributes = _attributes,
                Lines = [line.Skip(1)],
                Flags = Render.InlineStyle.Emphasis,
                Start = line.Start,
                End = line.End,
                Tight = true,
            };
            nodes.Add(title);
            metadata.Title = title;
            metadata.AttributeStart = -1;
            return true;
        }

        return false;
    }

    private void ApplyAttributeLine(ReadOnlySpan<char> content, BlockMetadata metadata)
    {
        if (LineRules.TryBlockAnchor(content, out string id, out string? reftext))
        {
            if (id.Length > 0)
            {
                metadata.Id = id;
                metadata.Reftext = reftext is null ? metadata.Reftext : _attributes.Substitute(reftext);
            }

            return;
        }

        metadata.Apply(AttributeList.Parse(_attributes.Substitute(content[1..^1].ToString())));
    }

    /// <summary>A line comment, or a whole comment block, as raw lines.</summary>
    private bool TryComment(LineReader reader, List<Node> nodes)
    {
        ReadOnlySpan<char> content = reader.Content(reader.Peek());
        if (LineRules.IsLineComment(content))
        {
            AddRaw(nodes, reader.Read());
            return true;
        }

        if (LineRules.Delimiter(content) != DelimiterKind.Comment)
        {
            return false;
        }

        Line opening = reader.Read();
        AddRaw(nodes, opening);
        while (reader.HasMore)
        {
            Line line = reader.Read();
            AddRaw(nodes, line);
            if (reader.Content(line).SequenceEqual(reader.Content(opening)))
            {
                break;
            }
        }

        return true;
    }

    /// <summary>An attribute entry with its continuation lines: the lines are raw, and the attribute holds from here on.</summary>
    private bool TryAttributeEntry(LineReader reader, List<Node> nodes)
    {
        if (!DocumentAttributes.TryEntry(reader.Content(reader.Peek()), out string name, out string? value))
        {
            return false;
        }

        AddRaw(nodes, reader.Read());
        if (value is not null && (value.EndsWith(" \\", StringComparison.Ordinal) || value.EndsWith(" +", StringComparison.Ordinal)))
        {
            value = ContinuedValue(reader, nodes, value);
        }

        Define(name, value);
        return true;
    }

    private string ContinuedValue(LineReader reader, List<Node> nodes, string first)
    {
        string marker = first[^2..];
        var value = new System.Text.StringBuilder(first[..^2].TrimEnd());
        while (reader.HasMore && !reader.Peek().IsEmpty)
        {
            Line line = reader.Read();
            AddRaw(nodes, line);
            string next = reader.Content(line).TrimStart().ToString();
            bool open = next.EndsWith(marker, StringComparison.Ordinal);
            if (open)
            {
                next = next[..^2].TrimEnd();
            }

            if (value.Length <= DocumentAttributes.MaxValueLength)
            {
                value.Append(value.Length > 1 && value[^2] == ' ' && value[^1] == '+' ? '\n' : ' ').Append(next);
            }

            if (!open)
            {
                break;
            }
        }

        return value.ToString();
    }

    private void Define(string name, string? value)
    {
        if (value is not null)
        {
            // pass:[…] keeps its content as it is; anything else has its attribute references replaced now.
            int open = value.IndexOf('[');
            value = value.StartsWith("pass:", StringComparison.Ordinal) && open > 0 && value.EndsWith(']')
                ? value[(open + 1)..^1]
                : _attributes.Substitute(value);
            if (name == "leveloffset" && value.Length > 1 && value[0] is '+' or '-' && int.TryParse(value, out int relative))
            {
                value = (LevelOffset(_attributes) + relative).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        _attributes = _attributes.With(name, value);
    }

    private static int LevelOffset(DocumentAttributes attributes) =>
        int.TryParse(attributes.Get("leveloffset"), out int offset) ? Math.Clamp(offset, -6, 6) : 0;

    /// <summary>The block that the next line starts, after its metadata.</summary>
    private void Block(LineReader reader, List<Node> nodes, BlockMetadata metadata, BlockContext context, int skipped)
    {
        Line line = reader.Peek();
        ReadOnlySpan<char> content = reader.Content(line);
        bool indented = content.Length > 0 && Chars.IsBlank(content[0]);
        string? style = metadata.Style;
        bool verbatim = style is "literal" or "listing" or "source" or "verse";

        if (!verbatim && LineRules.TryInclude(content, out int targetLength))
        {
            reader.Position++;
            nodes.Add(Include(line, targetLength, metadata));
            return;
        }

        if (_depth < MaxDepth && LineRules.Delimiter(content) is { } delimiter)
        {
            Delimited(reader, nodes, metadata, delimiter);
            return;
        }

        if (verbatim)
        {
            VerbatimParagraph(reader, nodes, metadata, style!);
            return;
        }

        if (!context.TextOnly && (TryBreak(reader, nodes, metadata) || (!indented && TryBlockMacro(reader, nodes, metadata))))
        {
            return;
        }

        if (_depth < MaxDepth && LineRules.ListItem(content) is { } item && (item.Kind != ListKind.Callout || !indented))
        {
            List(reader, nodes, metadata, item);
            return;
        }

        if (style is "float" or "discrete" && TrySectionTitle(reader, out SectionTitle title))
        {
            nodes.Add(Heading(title, metadata, discrete: true));
            return;
        }

        if (style is not null && style != "normal" && TryStyledParagraph(reader, nodes, metadata, context, skipped))
        {
            return;
        }

        if (indented && (style is null || !IsParagraphStyle(style)) && style != "normal")
        {
            IndentedParagraph(reader, nodes, metadata, context, skipped);
            return;
        }

        Paragraph(reader, nodes, metadata, context, skipped);
    }

    /// <summary>A thematic break, <c>'''</c> and the Markdown forms, or a page break, <c>&lt;&lt;&lt;</c>.</summary>
    private bool TryBreak(LineReader reader, List<Node> nodes, BlockMetadata metadata)
    {
        Line line = reader.Peek();
        ReadOnlySpan<char> content = reader.Content(line);
        ReadOnlySpan<char> trimmed = content.TrimStart(' ');
        if (content.Length - trimmed.Length > 3 || trimmed.Length < 3)
        {
            return false;
        }

        bool indented = trimmed.Length < content.Length;
        char first = trimmed[0];
        bool run = first is '\'' or '<' && !indented && Chars.Repeats(trimmed, first) == trimmed.Length;
        if (!run && !IsMarkdownBreak(trimmed))
        {
            return false;
        }

        reader.Position++;
        Node node = first == '<'
            ? new RawNode { Attributes = _attributes, Lines = [line] }
            : new BreakNode { Attributes = _attributes };
        nodes.Add(Placed(node, line.Start, line.End, metadata));
        return true;
    }

    /// <summary>Three of <c>-</c>, <c>*</c> or <c>_</c>, evenly spaced.</summary>
    private static bool IsMarkdownBreak(ReadOnlySpan<char> line)
    {
        char mark = line[0];
        if (mark is not ('-' or '*' or '_'))
        {
            return false;
        }

        int gap = line.Length > 1 ? Chars.Repeats(line, ' ', 1) : 0;
        int length = 3 + (2 * gap);
        return line.Length == length && line[gap + 1] == mark && line[^1] == mark && Chars.Repeats(line, ' ', gap + 2) == gap;
    }

    /// <summary><c>image::</c>, <c>video::</c>, <c>audio::</c> and <c>toc::</c>.</summary>
    private bool TryBlockMacro(LineReader reader, List<Node> nodes, BlockMetadata metadata)
    {
        Line line = reader.Peek();
        ReadOnlySpan<char> content = reader.Content(line);
        if (content.Length < 7 || content[^1] != ']')
        {
            return false;
        }

        bool image = content.StartsWith("image::");
        bool other = content.StartsWith("video::") || content.StartsWith("audio::") || content.StartsWith("toc::[");
        int bracket = image ? content.IndexOf('[') : 0;
        if (!other && (!image || bracket <= 7 || Chars.IsBlank(content[7]) || Chars.IsBlank(content[bracket - 1])))
        {
            return false;
        }

        reader.Position++;
        Node node = image
            ? new TextNode { Attributes = _attributes, Lines = [line], BlockImage = true }
            : new RawNode { Attributes = _attributes, Lines = [line] };
        nodes.Add(Placed(node, line.Start, line.End, metadata));
        return true;
    }

    private IncludeNode Include(Line line, int targetLength, BlockMetadata metadata)
    {
        string target = _attributes.Substitute(_text.Substring(line.Start + 9, targetLength));
        var node = new IncludeNode { Attributes = _attributes, Line = line, Target = target, TargetLength = targetLength };
        return Placed(node, line.Start, line.End, metadata);
    }

    private static T Placed<T>(T node, int start, int end, BlockMetadata metadata)
        where T : Node
    {
        node.Start = start;
        node.End = end;
        node.Id = metadata.Id;
        node.Reftext = metadata.Reftext;
        return node;
    }
}
