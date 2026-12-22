using System.Globalization;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// What a document knows as a whole: its ids and the texts that refer to them, its footnotes and counters, and how much its
/// attribute references and generated texts may still add. A cross reference can name what comes after it, so the ids are
/// collected from the whole tree before any block is lowered.
/// </summary>
internal sealed class Catalog
{
    /// <summary>The characters that expansion can add to a document beyond its own length.</summary>
    private const int ExpansionAllowance = 1 << 20;

    /// <summary>The most reference texts that are worked out inside each other.</summary>
    private const int MaxTextDepth = 8;

    /// <summary>The longest reference text of an inline anchor.</summary>
    private const int MaxReftextLength = 500;

    private readonly string _source;
    private readonly Dictionary<string, Target> _targets = new(StringComparer.Ordinal);
    private readonly List<(string Id, Node Node)> _anchors = [];
    private readonly Dictionary<string, string> _byText = new(StringComparer.Ordinal);
    private readonly Counters _counters = new();
    private readonly Dictionary<string, int> _nextSuffix = new(StringComparer.Ordinal);
    private int _budget;
    private int _textDepth;

    // Whether reference texts are only looked at, so that their counters do not count.
    private bool _preview;

    private Catalog(string source)
    {
        _source = source;
        _budget = source.Length + ExpansionAllowance;
    }

    /// <summary>The text of each footnote that has an id.</summary>
    public Dictionary<string, string> Footnotes { get; } = new(StringComparer.Ordinal);

    /// <summary>The ids in the order they were found, each with the node it is in.</summary>
    public IReadOnlyList<(string Id, Node Node)> Anchors => _anchors;

    /// <summary>One thing an id names.</summary>
    private sealed class Target
    {
        /// <summary>The text of a reference to it, worked out when first asked for.</summary>
        public string? Text { get; set; }

        /// <summary>The text as looked at while the ids are collected.</summary>
        public string? Preview { get; set; }

        /// <summary>The node whose lines are the text, or null.</summary>
        public TextNode? Title { get; init; }

        public bool Resolving { get; set; }
    }

    /// <summary>Collects the ids of a document and makes those of its sections.</summary>
    public static Catalog Build(string source, List<Node> nodes)
    {
        var catalog = new Catalog(source);
        var titles = new List<(string Id, string? Reftext)>();
        catalog.Walk(nodes, titles);

        // Reference texts may name other references, so they are worked out after every id is known.
        // The body is converted with its attributes as the header left them, so its counters start again.
        catalog._counters.Restart();
        catalog._preview = true;
        foreach ((string id, string? reftext) in titles)
        {
            if ((reftext ?? catalog.Text(id)) is { Length: > 0 } text)
            {
                catalog._byText.TryAdd(text, id);
            }
        }

        catalog._preview = false;
        return catalog;
    }

    public bool Contains(string id) => _targets.ContainsKey(id);

    /// <summary>The id of what has <paramref name="text"/> as its reference text, or null.</summary>
    public string? ByText(string text) => _byText.GetValueOrDefault(text);

    /// <summary>The text that a reference to <paramref name="id"/> shows, or null when it has none.</summary>
    public string? Text(string id)
    {
        if (!_targets.TryGetValue(id, out Target? target))
        {
            return null;
        }

        string? known = target.Text ?? (_preview ? target.Preview : null);
        if (known is null && target.Title is { } title && !target.Resolving && _textDepth < MaxTextDepth)
        {
            target.Resolving = true;
            _textDepth++;
            var options = new InlineOptions { Attributes = title.Attributes };
            known = new InlineParser(_source, this).PlainText(title.Lines, options);
            _textDepth--;
            target.Resolving = false;
            if (_preview)
            {
                target.Preview = known;
            }
            else
            {
                target.Text = known;
            }
        }

        return known is { Length: > 0 } text && TryExpand(text.Length) ? text : null;
    }

    /// <summary>Takes <paramref name="length"/> characters from what may still be added.</summary>
    public bool TryExpand(int length)
    {
        if (length > _budget)
        {
            return false;
        }

        _budget -= length;
        return true;
    }

    /// <summary>The next value of a counter, see <see cref="Counters.Count"/>.</summary>
    public string Count(string arguments, DocumentAttributes attributes, int? place) => _counters.Count(arguments, attributes, place, _preview);

    /// <summary>The value of a counter, see <see cref="Counters.Value"/>.</summary>
    public string? Counter(string name, DocumentAttributes attributes) => _counters.Value(name, attributes);

    private bool HasCounter(TextNode title) =>
        title.Lines.Any(line => _source.AsSpan(line.Start, line.Length).Contains("{counter", StringComparison.Ordinal));

    private void Walk(List<Node> nodes, List<(string Id, string? Reftext)> titles)
    {
        foreach (Node node in nodes)
        {
            TextNode? title = node switch
            {
                TextNode { HeadingLevel: > 0 } heading => heading,
                TextNode text => text.Title,
                CodeNode code => code.Title,
                TableNode table => table.Title,
                ContainerNode container => container.Title,
                _ => null,
            };
            if (node.Id is { Length: > 0 } id)
            {
                Register(id, node.Reftext, title, node, titles);
            }

            switch (node)
            {
                case TextNode text:
                    InlineAnchors(text.Lines, text, titles);
                    // Asciidoctor reads the title of a section while it parses when it needs its id, or when the title has a
                    // reference in it: the counters of such a title count before those of the body.
                    if (text is { HeadingLevel: > 1, Id: null } && text.Attributes.Has("sectids"))
                    {
                        text.Id = SectionId(text);
                        Register(text.Id, text.Reftext, text, text, titles);
                    }
                    else if (text.HeadingLevel > 1 && HasCounter(text))
                    {
                        new InlineParser(_source, this).PlainText(text.Lines, new InlineOptions { Attributes = text.Attributes });
                    }

                    break;

                case TableNode table:
                    foreach (TableCellData cell in table.Table.Rows.SelectMany(row => row.Cells))
                    {
                        InlineAnchors(cell.Pieces, table, titles);
                    }

                    break;

                case ContainerNode container:
                    Walk(container.Children, titles);
                    break;
            }
        }
    }

    private void Register(string id, string? reftext, TextNode? title, Node node, List<(string Id, string? Reftext)> titles)
    {
        if (!_targets.TryAdd(id, new Target { Text = reftext, Title = title }))
        {
            return;
        }

        _anchors.Add((id, node));
        if (reftext is not null || title is not null)
        {
            titles.Add((id, reftext));
        }
    }

    /// <summary><c>[[id,reftext]]</c>, <c>[[[id]]]</c>, <c>anchor:id[]</c> and <c>[#id]#x#</c> in the lines of a node.</summary>
    private void InlineAnchors(List<Line> lines, Node node, List<(string Id, string? Reftext)> titles)
    {
        foreach (Line line in lines)
        {
            ReadOnlySpan<char> text = _source.AsSpan(line.Start, line.Length);
            if (text.IndexOfAny('[', ':') < 0)
            {
                continue;
            }

            for (int index = 0; index < text.Length; index++)
            {
                if (index > 0 && text[index - 1] == '\\')
                {
                    continue;
                }

                ReadOnlySpan<char> rest = text[index..];
                if (rest.StartsWith("[[["))
                {
                    index += Anchor(rest, 3, "]]]", node, bibliography: true, titles);
                }
                else if (rest.StartsWith("[["))
                {
                    index += Anchor(rest, 2, "]]", node, bibliography: false, titles);
                }
                else if (rest.StartsWith("anchor:"))
                {
                    index += Anchor(rest, 7, "[", node, bibliography: false, titles);
                }
                else if (rest.StartsWith("[#"))
                {
                    index += Shorthand(rest, node, titles);
                }
            }
        }
    }

    /// <summary>One anchor whose id starts at <paramref name="start"/>; returns how far it was read.</summary>
    private int Anchor(ReadOnlySpan<char> text, int start, string close, Node node, bool bibliography, List<(string Id, string? Reftext)> titles)
    {
        int length = Chars.IdLength(text, start);
        if (length == 0)
        {
            return start - 1;
        }

        string id = text.Slice(start, length).ToString();
        ReadOnlySpan<char> rest = text[(start + length)..];
        string? reftext = null;
        if (rest.StartsWith(","))
        {
            // A reference text is short; a bounded search keeps a line of unclosed anchors linear.
            int end = rest[..Math.Min(rest.Length, MaxReftextLength)].IndexOf(close);
            if (end < 0)
            {
                return start + length - 1;
            }

            reftext = node.Attributes.Substitute(rest[1..end].TrimStart().ToString());
        }
        else if (!rest.StartsWith(close) && !(rest.StartsWith(" ") && rest[1..].StartsWith(close)))
        {
            return start + length - 1;
        }

        if (bibliography)
        {
            reftext = $"[{(string.IsNullOrEmpty(reftext) ? id : reftext)}]";
        }

        Register(id, reftext, null, node, titles);
        return start + length - 1;
    }

    /// <summary><c>[#id]</c> or <c>[#id.role]</c> before quoted text.</summary>
    private int Shorthand(ReadOnlySpan<char> text, Node node, List<(string Id, string? Reftext)> titles)
    {
        int length = Chars.IdLength(text, 2);
        int close = 2 + length;
        while (close < text.Length && (Chars.IsWord(text[close]) || text[close] is '.' or '-' or '%'))
        {
            close++;
        }

        if (length == 0 || close + 1 >= text.Length || text[close] != ']' || text[close + 1] is not ('#' or '*' or '_' or '`'))
        {
            return 1;
        }

        int dot = text.Slice(2, length).IndexOf('.');
        Register(text.Slice(2, dot < 0 ? length : dot).ToString(), null, null, node, titles);
        return close;
    }

    /// <summary>The id of a section, as Asciidoctor makes it from the title.</summary>
    private string SectionId(TextNode heading)
    {
        var options = new InlineOptions { Attributes = heading.Attributes, ForId = true };
        string title = new InlineParser(_source, this).PlainText(heading.Lines, options);
        return Unused(SectionIds.Of(title, heading.Attributes), SectionIds.Separator(heading.Attributes));
    }

    private string Unused(string id, string separator)
    {
        if (!_targets.ContainsKey(id))
        {
            return id;
        }

        // Where the search for this id stopped last time, so that many equal titles stay linear.
        int number = _nextSuffix.GetValueOrDefault(id, 2);
        while (_targets.ContainsKey(id + separator + number.ToString(CultureInfo.InvariantCulture)))
        {
            number++;
        }

        _nextSuffix[id] = number + 1;
        return id + separator + number.ToString(CultureInfo.InvariantCulture);
    }
}
