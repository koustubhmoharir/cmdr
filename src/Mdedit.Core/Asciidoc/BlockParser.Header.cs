using System.Text.RegularExpressions;

namespace Mdedit.Core.Asciidoc;

/// <summary>The document header: the title, the author and revision lines and the attribute entries around them.</summary>
internal sealed partial class BlockParser
{
    private static readonly Regex AuthorLine = new(
        @"^([\w][\w\-'.]*)(?: +([\w][\w\-'.]*))?(?: +([\w][\w\-'.]*))?(?: +<([^>]+)>)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// Reads the header. A document that does not start with a level-0 title has none, and what was read for it (comments,
    /// attribute entries) is already in the tree.
    /// </summary>
    private void Header(LineReader reader, List<Node> nodes)
    {
        SkipBlank(reader, nodes);
        var metadata = new BlockMetadata();
        while (reader.HasMore && TryMetadata(reader, nodes, metadata, textOnly: false))
        {
            SkipBlank(reader, nodes);
        }

        int before = reader.Position;
        if (!reader.HasMore
            || metadata.Title is not null
            || metadata.Style is "discrete" or "float"
            || !TrySectionTitle(reader, out SectionTitle title)
            || title.Level + LevelOffset(_attributes) != 0)
        {
            // Not a title: the metadata belongs to the first block, which is read again with it.
            reader.Position = before;
            if (reader.HasMore && (metadata.Style is not null || metadata.Id is not null || metadata.AttributeStart >= 0 || metadata.Title is not null))
            {
                FirstBlock(reader, nodes, metadata);
            }

            return;
        }

        CloseRaw(nodes);
        TextNode heading = Heading(title, metadata, discrete: false);
        nodes.Add(heading);
        Define("doctitle", _text.Substring(heading.Lines[0].Start, heading.Lines[0].Length));
        AuthorAndRevision(reader, nodes);

        // The header's attributes hold in the whole header, also above the lines that define them.
        foreach (Node node in nodes)
        {
            node.Attributes = _attributes;
        }
    }

    /// <summary>The first block of a document without a title, after the metadata lines that the header look has taken.</summary>
    private void FirstBlock(LineReader reader, List<Node> nodes, BlockMetadata metadata)
    {
        var context = new BlockContext(Sections: true);
        CloseRaw(nodes);
        if (metadata.Style is not ("discrete" or "float") && TrySectionTitle(reader, out SectionTitle title))
        {
            nodes.Add(Heading(title, metadata, discrete: false));
            return;
        }

        int count = nodes.Count;
        Block(reader, nodes, metadata, context, skipped: 1);
        if (metadata.Title is not null && nodes.Count > count)
        {
            Titled(nodes[count], metadata.Title);
        }
    }

    private void AuthorAndRevision(LineReader reader, List<Node> nodes)
    {
        HeaderEntries(reader, nodes);
        if (!reader.HasMore || reader.Peek().IsEmpty)
        {
            return;
        }

        Line author = reader.Read();
        CloseRaw(nodes);
        var lines = new List<Line> { author };
        DefineAuthor(_text.Substring(author.Start, author.Length));
        int entries = nodes.Count;
        HeaderEntries(reader, nodes);
        Line? revision = null;
        if (reader.HasMore && !reader.Peek().IsEmpty && DefineRevision(reader.Content(reader.Peek()).ToString()))
        {
            revision = reader.Read();
        }

        // The author line and a revision line right after it are one paragraph.
        if (revision is { } next && nodes.Count == entries)
        {
            lines.Add(next);
            revision = null;
        }

        nodes.Insert(entries, HeaderText(lines));
        if (revision is { } later)
        {
            CloseRaw(nodes);
            nodes.Add(HeaderText([later]));
        }

        HeaderEntries(reader, nodes);
    }

    private TextNode HeaderText(List<Line> lines) =>
        new() { Attributes = _attributes, Lines = lines, HardBreaks = true, Start = lines[0].Start, End = lines[^1].End };

    /// <summary>The comments and attribute entries at the reader.</summary>
    private void HeaderEntries(LineReader reader, List<Node> nodes)
    {
        while (reader.HasMore && !reader.Peek().IsEmpty)
        {
            ReadOnlySpan<char> content = reader.Content(reader.Peek());
            if (content[0] == '/' && TryComment(reader, nodes))
            {
                continue;
            }

            if (LineRules.IsConditional(content))
            {
                AddRaw(nodes, reader.Read());
                continue;
            }

            if (content[0] != ':' || !TryAttributeEntry(reader, nodes))
            {
                return;
            }
        }
    }

    private void DefineAuthor(string line)
    {
        string first = line.Split(';')[0].Trim();
        Match match = AuthorLine.Match(first);
        string[] names = match.Success
            ? [.. Enumerable.Range(1, 3).Select(group => match.Groups[group].Value.Replace('_', ' ')).Where(name => name.Length > 0)]
            : [first];
        if (names.Length == 0 || names[0].Length == 0)
        {
            return;
        }

        Define("author", string.Join(' ', names));
        Define("firstname", names[0]);
        if (names.Length > 1)
        {
            Define("lastname", names[^1]);
        }

        if (match.Success && match.Groups[4].Success)
        {
            Define("email", match.Groups[4].Value);
        }
    }

    /// <summary>Reads a revision line, <c>v1.0, date: remark</c>; false when the line is not one.</summary>
    private bool DefineRevision(string line)
    {
        // An attribute entry or a line with no digit and no comma is not a revision line.
        if (line.StartsWith(':') || line.StartsWith('/'))
        {
            return false;
        }

        int colon = line.IndexOf(':');
        string head = colon < 0 ? line : line[..colon];
        int comma = head.IndexOf(',');
        string number = comma < 0 ? string.Empty : head[..comma].Trim();
        string date = head[(comma + 1)..].Trim();
        if (comma < 0 && date.StartsWith('v'))
        {
            number = date;
            date = string.Empty;
        }

        int digit = number.AsSpan().IndexOfAnyInRange('0', '9');
        if (digit >= 0)
        {
            Define("revnumber", number[digit..]);
        }

        if (date.Length > 0)
        {
            Define("revdate", date);
        }

        if (colon >= 0)
        {
            Define("revremark", line[(colon + 1)..].Trim());
        }

        return true;
    }
}
