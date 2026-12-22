namespace Mdedit.Core.Asciidoc;

/// <summary>What the attribute lines, anchors and title before a block say about it.</summary>
internal sealed class BlockMetadata
{
    private readonly Dictionary<string, string> _named = new(StringComparer.Ordinal);
    private readonly HashSet<string> _options = new(StringComparer.Ordinal);

    /// <summary>The style: the first positional value without its id, roles and options.</summary>
    public string? Style { get; private set; }

    /// <summary>The second positional value: a source language or an attribution.</summary>
    public string? Second { get; private set; }

    /// <summary>The third positional value: a citation's source.</summary>
    public string? Third { get; private set; }

    public string? Id { get; set; }

    public string? Reftext { get; set; }

    /// <summary>The block title.</summary>
    public TextNode? Title { get; set; }

    /// <summary>
    /// The start of the first of the attribute lines right before the block, or -1. A title or a raw line in between ends the run,
    /// since those are blocks of their own.
    /// </summary>
    public int AttributeStart { get; set; } = -1;

    public string? Get(string name) => _named.GetValueOrDefault(name);

    public bool HasOption(string name) => _options.Contains(name);

    /// <summary>Applies one attribute list, the content of a <c>[…]</c> line.</summary>
    public void Apply(AttributeList list)
    {
        if (list.Positional(0) is { } first)
        {
            ApplyStyle(first.Value);
        }

        Second = list.Positional(1)?.Value ?? Second;
        Third = list.Positional(2)?.Value ?? Third;
        foreach ((string name, AttributeValue value) in list.Named)
        {
            switch (name)
            {
                case "id":
                    Id = value.Value;
                    break;
                case "reftext":
                    Reftext = value.Value;
                    break;
                case "options" or "opts":
                    foreach (string option in value.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        _options.Add(option);
                    }

                    break;
                default:
                    _named[name] = value.Value;
                    break;
            }
        }
    }

    /// <summary>The first positional value: <c>style#id.role%option</c>.</summary>
    private void ApplyStyle(string value)
    {
        if (value.Contains(' ') || value.IndexOfAny(['#', '.', '%']) < 0)
        {
            Style = value;
            return;
        }

        int start = 0;
        char kind = '\0';
        for (int index = 0; index <= value.Length; index++)
        {
            if (index < value.Length && value[index] is not ('#' or '.' or '%'))
            {
                continue;
            }

            if (index > start)
            {
                string part = value[start..index];
                switch (kind)
                {
                    case '\0':
                        Style = part;
                        break;
                    case '#':
                        Id = part;
                        break;
                    case '%':
                        _options.Add(part);
                        break;
                }
            }

            if (index < value.Length)
            {
                kind = value[index];
                start = index + 1;
            }
        }
    }
}
