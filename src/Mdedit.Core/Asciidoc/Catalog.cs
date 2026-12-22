using System.Globalization;
using System.Text;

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
    private readonly Dictionary<string, int> _counters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _nextSuffix = new(StringComparer.Ordinal);
    private int _budget;
    private int _textDepth;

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
        foreach ((string id, string? reftext) in titles)
        {
            if ((reftext ?? catalog.Text(id)) is { Length: > 0 } text)
            {
                catalog._byText.TryAdd(text, id);
            }
        }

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

        if (target.Text is null && target.Title is { } title && !target.Resolving && _textDepth < MaxTextDepth)
        {
            target.Resolving = true;
            _textDepth++;
            var options = new InlineOptions { Attributes = title.Attributes };
            target.Text = new InlineParser(_source, this).PlainText(title.Lines, options);
            _textDepth--;
            target.Resolving = false;
        }

        return target.Text is { Length: > 0 } text && TryExpand(text.Length) ? text : null;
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

    /// <summary>The next value of a counter.</summary>
    public string Count(string name)
    {
        int colon = name.IndexOf(':');
        name = colon < 0 ? name : name[..colon];
        int value = _counters.GetValueOrDefault(name) + 1;
        _counters[name] = value;
        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Forgets the counters: collecting the ids reads some text before the lowering does.</summary>
    public void ResetCounters() => _counters.Clear();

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
                    if (text is { HeadingLevel: > 1, Id: null } && text.Attributes.Has("sectids"))
                    {
                        text.Id = SectionId(text);
                        Register(text.Id, text.Reftext, text, text, titles);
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
        var options = new InlineOptions { Attributes = heading.Attributes };
        string title = new InlineParser(_source, this).PlainText(heading.Lines, options).ToLowerInvariant();

        // What Asciidoctor would have turned into a character reference leaves no trace in an id.
        title = title.Replace("...", string.Empty, StringComparison.Ordinal)
            .Replace(" -- ", string.Empty, StringComparison.Ordinal)
            .Replace("(c)", string.Empty, StringComparison.Ordinal)
            .Replace("(r)", string.Empty, StringComparison.Ordinal)
            .Replace("(tm)", string.Empty, StringComparison.Ordinal);

        string prefix = heading.Attributes.Get("idprefix") ?? "_";
        string? configured = heading.Attributes.Get("idseparator");
        char? separator = configured is null ? '_' : configured.Length > 0 ? configured[0] : null;
        var id = new StringBuilder(prefix);
        bool separated = false;
        for (int index = 0; index < title.Length; index++)
        {
            char c = title[index];
            if (c is ' ' or '.' or '-')
            {
                if (separator is { } mark)
                {
                    if (!separated)
                    {
                        id.Append(mark);
                        separated = true;
                    }
                }
                else if (c != ' ')
                {
                    id.Append(c);
                }
            }
            else if (Chars.IsWord(c))
            {
                id.Append(c);
                separated = false;
            }
        }

        if (separator is { } last)
        {
            if (id.Length > prefix.Length && id[^1] == last)
            {
                id.Length--;
            }

            if (prefix.Length == 0 && id.Length > 0 && id[0] == last)
            {
                id.Remove(0, 1);
            }
        }

        return Unused(id.ToString(), separator?.ToString() ?? string.Empty);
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
