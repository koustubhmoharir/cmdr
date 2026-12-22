namespace Mdedit.Core.Asciidoc;

/// <summary>One value of an attribute list, with where it stands in the list's text.</summary>
/// <param name="Value">The value, quotes removed.</param>
/// <param name="Start">The index of the value's first character in the list's text.</param>
/// <param name="Length">The number of characters of the text that the value covers.</param>
internal readonly record struct AttributeValue(string Value, int Start, int Length);

/// <summary>
/// The content of an attribute list, <c>[first,second,name=value]</c>, without its brackets: positional values by their place
/// and named values. A block attribute line and a macro's brackets are both read with this.
/// </summary>
internal sealed class AttributeList
{
    private readonly List<AttributeValue?> _positional = [];
    private readonly Dictionary<string, AttributeValue> _named = new(StringComparer.Ordinal);

    /// <summary>The named values.</summary>
    public IReadOnlyDictionary<string, AttributeValue> Named => _named;

    /// <summary>The positional value at an index from 0, or null when it is absent or empty.</summary>
    public AttributeValue? Positional(int index) =>
        index < _positional.Count && _positional[index] is { Value.Length: > 0 } value ? value : null;

    /// <summary>The named value, or null.</summary>
    public string? Get(string name) => _named.TryGetValue(name, out AttributeValue value) ? value.Value : null;

    /// <summary>Reads an attribute list.</summary>
    public static AttributeList Parse(string text)
    {
        var list = new AttributeList();
        if (text.Length == 0)
        {
            return list;
        }

        int index = 0;
        while (true)
        {
            index += Chars.Blanks(text, index);
            if (index >= text.Length)
            {
                if (text.AsSpan().TrimEnd().EndsWith(","))
                {
                    list._positional.Add(null);
                }

                return list;
            }

            list.ParseOne(text, ref index);

            // The delimiter and the blanks before it.
            index += Chars.Blanks(text, index);
            if (index >= text.Length)
            {
                return list;
            }

            if (text[index] == ',')
            {
                index++;
            }
        }
    }

    private void ParseOne(string text, ref int index)
    {
        if (text[index] is '"' or '\'')
        {
            _positional.Add(Quoted(text, ref index));
            return;
        }

        int start = index;
        int name = NameLength(text, index);
        index += name;
        if (name > 0)
        {
            int after = index + Chars.Blanks(text, index);
            if (after < text.Length && text[after] == '=')
            {
                after += 1 + Chars.Blanks(text, after + 1);
                index = after;
                AttributeValue value = after < text.Length && text[after] is '"' or '\'' ? Quoted(text, ref index) : Bare(text, ref index, after);
                _positional.Add(null);
                _named[text.Substring(start, name)] = value;
                return;
            }
        }

        _positional.Add(Bare(text, ref index, start));
    }

    /// <summary>The value from <paramref name="start"/> to the next comma, without the blanks before the comma.</summary>
    private static AttributeValue Bare(string text, ref int index, int start)
    {
        int comma = text.IndexOf(',', Math.Min(index, text.Length));
        int end = comma < 0 ? text.Length : comma;
        index = end;
        while (end > start && Chars.IsBlank(text[end - 1]))
        {
            end--;
        }

        return new AttributeValue(text[start..end], start, end - start);
    }

    /// <summary>A quoted value; a quote with no partner is an ordinary character of a bare value.</summary>
    private static AttributeValue Quoted(string text, ref int index)
    {
        char quote = text[index];
        for (int end = index + 1; end < text.Length; end++)
        {
            if (text[end] == quote && text[end - 1] != '\\')
            {
                int start = index + 1;
                index = end + 1;
                string value = text[start..end];
                return new AttributeValue(value.Replace("\\" + quote, quote.ToString(), StringComparison.Ordinal), start, end - start);
            }

            if (text[end] == quote && end == index + 1)
            {
                break;
            }
        }

        return Bare(text, ref index, index);
    }

    private static int NameLength(string text, int from)
    {
        if (!Chars.IsWord(text[from]))
        {
            return 0;
        }

        int index = from + 1;
        while (index < text.Length && (Chars.IsWord(text[index]) || text[index] is '-' or '.'))
        {
            index++;
        }

        return index - from;
    }
}
