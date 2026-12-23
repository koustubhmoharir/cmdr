using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>The section titles, the delimited blocks and the paragraphs.</summary>
internal sealed partial class BlockParser
{
    /// <summary>The level of the section that started the bibliography, or -1 when the reader is not in one.</summary>
    private int _bibliographyLevel = -1;

    /// <summary>A section title: its level before the offset, its text and the lines it covers.</summary>
    private readonly record struct SectionTitle(int Level, Line Text, int Start, int End);

    /// <summary>Reads a section title at the reader when there is one.</summary>
    private static bool TrySectionTitle(LineReader reader, out SectionTitle title)
    {
        Line line = reader.Peek();
        ReadOnlySpan<char> content = reader.Content(line);
        if (LineRules.TryAtxTitle(content, out int level, out int start, out int end))
        {
            reader.Position++;
            title = new SectionTitle(level, line with { Start = line.Start + start, End = line.Start + end }, line.Start, line.End);
            return true;
        }

        if (reader.PeekAt(1) is { } underline && (level = LineRules.SetextLevel(content, reader.Content(underline))) >= 0)
        {
            reader.Position += 2;
            title = new SectionTitle(level, line, line.Start, underline.End);
            return true;
        }

        title = default;
        return false;
    }

    private TextNode Heading(SectionTitle title, BlockMetadata metadata, bool discrete)
    {
        int level = Math.Max(0, title.Level + LevelOffset(_attributes));
        Line text = WithoutInlineAnchor(title.Text, out string? id, out string? reftext);
        var node = Placed(
            new TextNode
            {
                Attributes = _attributes,
                Lines = [text],
                HeadingLevel = Math.Clamp(level + 1, 1, 6),
                Discrete = discrete,
            },
            title.Start,
            title.End,
            metadata);
        node.Id ??= id;
        node.Reftext ??= reftext;

        if (!discrete)
        {
            if (metadata.Style == "bibliography")
            {
                _bibliography = true;
                _bibliographyLevel = level;
            }
            else if (level <= _bibliographyLevel)
            {
                _bibliography = false;
                _bibliographyLevel = -1;
            }
        }

        return node;
    }

    /// <summary>The title without a <c> [[id]]</c> or <c> [[id,reftext]]</c> at its end.</summary>
    private Line WithoutInlineAnchor(Line title, out string? id, out string? reftext)
    {
        id = null;
        reftext = null;
        ReadOnlySpan<char> text = _text.AsSpan(title.Start, title.Length);
        if (!text.EndsWith("]]"))
        {
            return title;
        }

        int open = text.LastIndexOf(" [[");
        if (open < 0 || !LineRules.TryBlockAnchor(text[(open + 1)..], out string found, out string? label) || found.Length == 0)
        {
            return title;
        }

        id = found;
        reftext = label;
        int end = title.Start + open;
        while (end > title.Start && Chars.IsBlank(_text[end - 1]))
        {
            end--;
        }

        return title with { End = end };
    }

    private void Delimited(LineReader reader, List<Node> nodes, BlockMetadata metadata, DelimiterKind kind)
    {
        Line opening = reader.Read();
        var content = new List<Line>();
        Line? closing = null;
        while (reader.HasMore)
        {
            Line line = reader.Read();
            ReadOnlySpan<char> text = reader.Content(line);
            if (kind == DelimiterKind.Fenced ? text is "```" : text.SequenceEqual(reader.Content(opening)))
            {
                closing = line;
                break;
            }

            content.Add(line);
        }

        int end = closing?.End ?? (content.Count > 0 ? Math.Max(opening.End, content[^1].End) : opening.End);
        int start = metadata.AttributeStart >= 0 ? metadata.AttributeStart : opening.Start;
        string context = Masquerade(kind, metadata.Style);
        switch (context)
        {
            case "table":
                Table(nodes, metadata, opening, content, start, end);
                break;

            case "fenced":
                nodes.Add(Code(content, FenceLanguage(opening), metadata, start, end));
                break;

            case "listing" or "source":
                nodes.Add(Code(content, SourceLanguage(context, metadata), metadata, start, end));
                break;

            case "literal":
                nodes.Add(Code(content, null, metadata, start, end));
                break;

            case "comment":
                AddRaw(nodes, opening);
                content.ForEach(line => AddRaw(nodes, line));
                if (closing is { } last)
                {
                    AddRaw(nodes, last);
                }

                break;

            case "pass" or "stem" or "latexmath" or "asciimath":
                if (content.Count > 0)
                {
                    nodes.Add(Placed(new RawNode { Attributes = _attributes, Lines = content }, start, end, metadata));
                }

                break;

            case "verse":
                Verse(nodes, metadata, TrimBlank(content), opening.Start, end, closing?.Start ?? end);
                break;

            default:
                Compound(nodes, metadata, context, content, opening.Start, end, closing?.Start ?? end);
                break;
        }
    }

    /// <summary>What a delimited block is, after the style that can change it.</summary>
    private static string Masquerade(DelimiterKind kind, string? style)
    {
        string name = kind.ToString().ToLowerInvariant();
        if (style is null || style == name)
        {
            return name;
        }

        bool allowed = kind switch
        {
            DelimiterKind.Open => style is "comment" or "example" or "literal" or "listing" or "pass" or "quote" or "sidebar" or "source"
                or "verse" or "abstract" or "partintro",
            DelimiterKind.Listing => style is "literal" or "source",
            DelimiterKind.Literal => style is "listing" or "source",
            DelimiterKind.Quote => style == "verse",
            DelimiterKind.Pass => style is "stem" or "latexmath" or "asciimath",
            _ => false,
        };
        if (allowed)
        {
            return style;
        }

        // An open block with a style of its own keeps it, so that it is quoted like the other styled blocks.
        return kind is DelimiterKind.Open or DelimiterKind.Example && IsAdmonitionStyle(style) ? "admonition" : name;
    }

    private static bool IsAdmonitionStyle(string style) => style is "NOTE" or "TIP" or "IMPORTANT" or "WARNING" or "CAUTION";

    private static AlertKind AlertOf(string name) => Enum.Parse<AlertKind>(name, ignoreCase: true);

    private void Compound(List<Node> nodes, BlockMetadata metadata, string context, List<Line> content, int start, int end, int closing)
    {
        ContainerShape shape = context switch
        {
            "admonition" => ContainerShape.Alert,
            "open" => ContainerShape.None,
            _ => ContainerShape.Quote,
        };
        var container = Placed(
            new ContainerNode
            {
                Attributes = _attributes,
                Shape = shape,
                Alert = shape == ContainerShape.Alert ? AlertOf(metadata.Style!) : default,
            },
            start,
            end,
            metadata);
        nodes.Add(container);
        Nested(content, container.Children);
        if (context == "quote")
        {
            Attribution(container.Children, container.Attributes, metadata, closing, end);
        }
    }

    /// <summary>Reads the lines inside a block or a quote, one level deeper.</summary>
    private void Nested(List<Line> content, List<Node> children)
    {
        _depth++;
        Sequence(new LineReader(_text, content), children, new BlockContext());
        _depth--;
    }

    /// <summary>The <c>— author, source</c> of a quote whose attribute line names them.</summary>
    private static void Attribution(List<Node> nodes, DocumentAttributes attributes, BlockMetadata metadata, int start, int end)
    {
        string credit = string.Join(", ", new[] { metadata.Second ?? metadata.Get("attribution"), metadata.Third ?? metadata.Get("citetitle") }
            .Where(part => !string.IsNullOrEmpty(part)));
        if (credit.Length == 0)
        {
            return;
        }

        nodes.Add(new TextNode { Attributes = attributes, Lines = [], Prefix = "\u2014 " + credit, Start = start, End = end });
    }

    private void Verse(List<Node> nodes, BlockMetadata metadata, List<Line> content, int start, int end, int closing)
    {
        var container = Placed(new ContainerNode { Attributes = _attributes, Shape = ContainerShape.Quote }, start, end, metadata);
        nodes.Add(container);
        if (content.Count > 0)
        {
            container.Children.Add(new TextNode
            {
                Attributes = _attributes,
                Lines = content,
                HardBreaks = true,
                KeepIndent = true,
                Start = content[0].Start,
                End = content[^1].End,
            });
        }

        Attribution(container.Children, container.Attributes, metadata, closing, end);
    }

    private void Table(List<Node> nodes, BlockMetadata metadata, Line opening, List<Line> content, int start, int end)
    {
        bool nested = _cellDepth > 0 && _text[opening.Start] == '!';
        TableData table = TableParser.Parse(_text, content, _text[opening.Start], metadata, nested);
        nodes.Add(Placed(new TableNode { Attributes = _attributes, Table = table }, start, end, metadata));
        CellBlocks(table);
    }

    /// <summary>
    /// The pieces of a cell with an empty line where the source has empty lines between two of them: blocks are ended by them.
    /// </summary>
    private List<Line> WithEmptyLines(List<Line> pieces)
    {
        var lines = new List<Line>(pieces.Count);
        foreach (Line piece in pieces)
        {
            if (lines.Count > 0)
            {
                ReadOnlySpan<char> gap = _text.AsSpan(lines[^1].End, piece.Start - lines[^1].End);
                int first = gap.IndexOfAny('\r', '\n');
                int next = first < 0 ? -1 : first + (gap[first..].StartsWith("\r\n") ? 2 : 1);
                if (next >= 0 && next + Chars.Blanks(gap, next) is var blank && blank < gap.Length && gap[blank] is '\r' or '\n')
                {
                    int at = lines[^1].End + blank;
                    lines.Add(new Line(at, at, at));
                }
            }

            lines.Add(piece);
        }

        return lines;
    }

    /// <summary>
    /// Reads the content of each AsciiDoc cell (style <c>a</c>) as blocks. Such a cell is a document of its own: its attribute
    /// entries hold in it alone. The copies of a repeated cell share its blocks.
    /// </summary>
    private void CellBlocks(TableData table)
    {
        if (_depth >= MaxDepth)
        {
            return;
        }

        List<Node>? repeated = null;
        foreach (TableRowData row in table.Rows)
        {
            for (int index = 0; index < row.Cells.Count; index++)
            {
                TableCellData cell = row.Cells[index];
                if (table.StyleOf(cell, row.IsHeader) != 'a')
                {
                    continue;
                }

                if (!cell.IsCopy || repeated is null)
                {
                    (DocumentAttributes attributes, bool bibliography, int level) = (_attributes, _bibliography, _bibliographyLevel);
                    repeated = [];
                    _cellDepth++;
                    Nested(WithEmptyLines(cell.Pieces), repeated);
                    _cellDepth--;
                    (_attributes, _bibliography, _bibliographyLevel) = (attributes, bibliography, level);
                }

                row.Cells[index] = cell with { Blocks = repeated };
            }
        }
    }

    private CodeNode Code(List<Line> content, string? language, BlockMetadata metadata, int start, int end) =>
        Placed(
            new CodeNode { Attributes = _attributes, Lines = TrimBlank(content), Language = language, Subs = metadata.Get("subs") },
            start,
            end,
            metadata);

    private static List<Line> TrimBlank(List<Line> lines)
    {
        int from = 0;
        while (from < lines.Count && lines[from].IsEmpty)
        {
            from++;
        }

        int to = lines.Count;
        while (to > from && lines[to - 1].IsEmpty)
        {
            to--;
        }

        return from == 0 && to == lines.Count ? lines : lines.GetRange(from, to - from);
    }

    private string? SourceLanguage(string context, BlockMetadata metadata)
    {
        string? language = context == "source"
            ? metadata.Second ?? metadata.Get("language") ?? _attributes.Get("source-language")
            : metadata.Get("language") ?? (metadata.Style is null ? metadata.Second ?? _attributes.Get("source-language") : null);
        return string.IsNullOrEmpty(language) ? null : language;
    }

    /// <summary>The language after the three backticks of a fence, before any comma.</summary>
    private string? FenceLanguage(Line opening)
    {
        string language = _text.Substring(opening.Start + 3, opening.Length - 3);
        int comma = language.IndexOf(',');
        language = (comma < 0 ? language : language[..comma]).Trim();
        return language.Length > 0 ? language : _attributes.Get("source-language");
    }

    /// <summary>A paragraph whose style makes it code or a verse; its lines are taken as they are.</summary>
    private void VerbatimParagraph(LineReader reader, List<Node> nodes, BlockMetadata metadata, string style)
    {
        var lines = new List<Line> { reader.Read() };
        while (reader.HasMore && !reader.Peek().IsEmpty && reader.Content(reader.Peek()) is not "+")
        {
            lines.Add(reader.Read());
        }

        int start = metadata.AttributeStart >= 0 ? metadata.AttributeStart : lines[0].Start;
        int end = lines[^1].End;
        if (style == "verse")
        {
            Verse(nodes, metadata, lines, lines[0].Start, end, end);
            return;
        }

        string? language = style == "literal" ? null : SourceLanguage(style, metadata);
        nodes.Add(Code(lines, language, metadata, start, end));
    }

    private static bool IsParagraphStyle(string style) => style is "comment" or "example" or "literal" or "listing" or "normal" or "open"
        or "pass" or "quote" or "sidebar" or "source" or "verse" or "abstract" or "partintro" || IsAdmonitionStyle(style);

    /// <summary>A paragraph whose style puts it in a container or shows it raw; false for a style that changes nothing.</summary>
    private bool TryStyledParagraph(LineReader reader, List<Node> nodes, BlockMetadata metadata, BlockContext context, int skipped)
    {
        string style = metadata.Style!;
        if (!IsParagraphStyle(style) || style is "normal" or "open")
        {
            return false;
        }

        List<Line> lines = ParagraphLines(reader, context, skipped);
        int start = lines[0].Start;
        int end = lines[^1].End;
        if (style is "comment" or "pass")
        {
            nodes.Add(Placed(new RawNode { Attributes = _attributes, Lines = lines }, start, end, metadata));
            return true;
        }

        var container = Placed(
            new ContainerNode
            {
                Attributes = _attributes,
                Shape = IsAdmonitionStyle(style) ? ContainerShape.Alert : ContainerShape.Quote,
                Alert = IsAdmonitionStyle(style) ? AlertOf(style) : default,
            },
            start,
            end,
            metadata);
        nodes.Add(container);
        container.Children.Add(Text(lines, metadata));
        if (style == "quote")
        {
            Attribution(container.Children, container.Attributes, metadata, end, end);
        }

        return true;
    }

    /// <summary>An indented paragraph: literal text, or ordinary text where it continues a list item.</summary>
    private void IndentedParagraph(LineReader reader, List<Node> nodes, BlockMetadata metadata, BlockContext context, int skipped)
    {
        List<Line> lines = ParagraphLines(reader, context, skipped);
        if (context.TextOnly || (skipped == 0 && context.List == ListKind.Description))
        {
            nodes.Add(Text(lines, metadata));
            return;
        }

        int indent = int.MaxValue;
        foreach (Line line in lines)
        {
            if (!line.IsEmpty)
            {
                indent = Math.Min(indent, Chars.Blanks(reader.Content(line)));
            }
        }

        nodes.Add(Placed(
            new CodeNode { Attributes = _attributes, Lines = lines.ConvertAll(line => line.Skip(indent)), Subs = metadata.Get("subs") },
            metadata.AttributeStart >= 0 ? metadata.AttributeStart : lines[0].Start,
            lines[^1].End,
            metadata));
    }

    /// <summary>
    /// The lines of a paragraph: up to an empty line, a list continuation, a line that starts a block, an include, or, right
    /// after an item's text, a list item. Comments and conditionals inside stay; those at the end are left for the next block.
    /// </summary>
    private List<Line> ParagraphLines(LineReader reader, BlockContext context, int skipped)
    {
        bool atList = skipped == 0 && context.List is not null;
        var lines = new List<Line> { reader.Read() };
        while (reader.HasMore)
        {
            ReadOnlySpan<char> content = reader.Content(reader.Peek());
            if (content.IsEmpty
                || content is "+"
                || (content[0] == '[' && LineRules.IsBlockAttributes(content))
                || (_depth < MaxDepth && LineRules.Delimiter(content) is not null)
                || (atList && _depth < MaxDepth && LineRules.ListItem(content) is not null)
                || LineRules.TryInclude(content, out _))
            {
                break;
            }

            lines.Add(reader.Read());
        }

        while (lines.Count > 1 && LineRules.IsAside(reader.Content(lines[^1])))
        {
            lines.RemoveAt(lines.Count - 1);
            reader.Position--;
        }

        return lines;
    }

    /// <summary>A node of ordinary text.</summary>
    private TextNode Text(List<Line> lines, BlockMetadata metadata)
    {
        ReadOnlySpan<char> first = _text.AsSpan(lines[0].Start, lines[0].Length);
        return Placed(
            new TextNode
            {
                Attributes = _attributes,
                Lines = lines,
                HardBreaks = metadata.HasOption("hardbreaks") || _attributes.Has("hardbreaks-option"),
                Bibliography = _bibliography,
                Subs = metadata.Get("subs"),
            },
            lines[0].Start + Chars.Blanks(first),
            lines[^1].End,
            metadata);
    }

    /// <summary>A paragraph, or what its first line turns it into: an admonition or a quote.</summary>
    private void Paragraph(LineReader reader, List<Node> nodes, BlockMetadata metadata, BlockContext context, int skipped)
    {
        List<Line> lines = ParagraphLines(reader, context, skipped);
        if (context.TextOnly)
        {
            nodes.Add(Text(lines, metadata));
            return;
        }

        ReadOnlySpan<char> first = reader.Content(lines[0]);
        int label = LineRules.Admonition(first, out string name);
        if (label > 0)
        {
            var alert = Placed(
                new ContainerNode { Attributes = _attributes, Shape = ContainerShape.Alert, Alert = AlertOf(name) },
                lines[0].Start + label,
                lines[^1].End,
                metadata);
            lines[0] = lines[0].Skip(label);
            alert.Children.Add(Text(lines, metadata));
            nodes.Add(alert);
        }
        else if (first.StartsWith("> ") && _depth < MaxDepth)
        {
            MarkdownQuote(nodes, metadata, lines);
        }
        else if (first[0] == '"' && lines.Count > 1 && reader.Content(lines[^1]).StartsWith("-- ") && reader.Content(lines[^2]).EndsWith("\""))
        {
            QuotedParagraph(nodes, metadata, lines);
        }
        else
        {
            nodes.Add(Text(lines, metadata));
        }
    }

    /// <summary>Lines that start with <c>&gt; </c>, as in Markdown; a last <c>-- author</c> line attributes the quote.</summary>
    private void MarkdownQuote(List<Node> nodes, BlockMetadata metadata, List<Line> lines)
    {
        var inner = lines.ConvertAll(line =>
        {
            ReadOnlySpan<char> content = _text.AsSpan(line.Start, line.Length);
            return content.StartsWith("> ") ? line.Skip(2) : content is ">" ? line.Skip(1) : line;
        });
        var quote = Placed(new ContainerNode { Attributes = _attributes, Shape = ContainerShape.Quote }, lines[0].Start, lines[^1].End, metadata);
        nodes.Add(quote);
        // The credit takes the attributes before the quoted lines, which can change them.
        TextNode? credit = null;
        if (inner.Count > 1 && _text.AsSpan(inner[^1].Start, inner[^1].Length).StartsWith("-- "))
        {
            credit = Credit(inner[^1]);
            inner.RemoveAt(inner.Count - 1);
        }

        Nested(inner, quote.Children);
        if (credit is not null)
        {
            quote.Children.Add(credit);
        }
    }

    /// <summary><c>"text"</c> over several lines, then <c>-- author</c>.</summary>
    private void QuotedParagraph(List<Node> nodes, BlockMetadata metadata, List<Line> lines)
    {
        var quote = Placed(new ContainerNode { Attributes = _attributes, Shape = ContainerShape.Quote }, lines[0].Start, lines[^1].End, metadata);
        nodes.Add(quote);
        Line credit = lines[^1];
        List<Line> body = lines.GetRange(0, lines.Count - 1);
        body[0] = body[0].Skip(1);
        body[^1] = body[^1] with { End = body[^1].End - 1 };
        TextNode text = Text(body, metadata);
        quote.Children.Add(text);
        quote.Children.Add(Credit(credit));
    }

    private TextNode Credit(Line line) =>
        new() { Attributes = _attributes, Lines = [line.Skip(3)], Prefix = "\u2014 ", Start = line.Start + 3, End = line.End };
}
