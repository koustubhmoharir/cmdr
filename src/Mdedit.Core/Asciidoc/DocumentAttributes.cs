using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// The document attributes that hold at one place of the source. Immutable: an attribute entry gives a new set, and each node of
/// the tree keeps the set of its place.
/// </summary>
internal sealed class DocumentAttributes
{
    /// <summary>The longest value kept; a longer one is cut, so that values that refer to values cannot grow without bound.</summary>
    public const int MaxValueLength = 4096;

    /// <summary>The attributes every document starts with.</summary>
    public static readonly DocumentAttributes Default = new(
        ImmutableDictionary.Create<string, string>(StringComparer.Ordinal)
            .Add("sectids", string.Empty)
            .Add("doctype", "article"));

    /// <summary>The character attributes that are always defined. A character reference in Asciidoctor gives the character here.</summary>
    private static readonly Dictionary<string, string> Intrinsic = new(StringComparer.Ordinal)
    {
        ["startsb"] = "[",
        ["endsb"] = "]",
        ["vbar"] = "|",
        ["caret"] = "^",
        ["asterisk"] = "*",
        ["tilde"] = "~",
        ["plus"] = "+",
        ["backslash"] = "\\",
        ["backtick"] = "`",
        ["blank"] = string.Empty,
        ["empty"] = string.Empty,
        ["sp"] = " ",
        ["two-colons"] = "::",
        ["two-semicolons"] = ";;",
        ["nbsp"] = "\u00A0",
        ["deg"] = "\u00B0",
        ["zwsp"] = "\u200B",
        ["quot"] = "\"",
        ["apos"] = "'",
        ["lsquo"] = "\u2018",
        ["rsquo"] = "\u2019",
        ["ldquo"] = "\u201C",
        ["rdquo"] = "\u201D",
        ["wj"] = "\u2060",
        ["brvbar"] = "\u00A6",
        ["pp"] = "++",
        ["cpp"] = "C++",
        ["amp"] = "&",
        ["lt"] = "<",
        ["gt"] = ">",
    };

    private readonly ImmutableDictionary<string, string> _values;

    // How many entries have set or unset each name: a counter of the name starts again after one.
    private readonly ImmutableDictionary<string, int> _entries;

    private DocumentAttributes(ImmutableDictionary<string, string> values, ImmutableDictionary<string, int>? entries = null)
    {
        _values = values;
        _entries = entries ?? ImmutableDictionary.Create<string, int>(StringComparer.Ordinal);
    }

    /// <summary>How many entries have set or unset the attribute so far.</summary>
    public int Entries(string name) => _entries.GetValueOrDefault(name);

    /// <summary>Whether the attribute is set.</summary>
    public bool Has(string name) => _values.ContainsKey(name);

    /// <summary>The value of a set attribute, or null.</summary>
    public string? Get(string name) => _values.GetValueOrDefault(name);

    /// <summary>The value a reference to <paramref name="name"/> stands for: the document's, else an intrinsic one, else null.</summary>
    public string? Reference(string name)
    {
        string key = name.ToLowerInvariant();
        return _values.GetValueOrDefault(key) ?? Intrinsic.GetValueOrDefault(key);
    }

    /// <summary>The attributes with one set, or unset when <paramref name="value"/> is null.</summary>
    public DocumentAttributes With(string name, string? value)
    {
        ImmutableDictionary<string, int> entries = _entries.SetItem(name, Entries(name) + 1);
        return new DocumentAttributes(value is null ? _values.Remove(name) : _values.SetItem(name, Cut(value)), entries);
    }

    /// <summary>The value, cut after the last whole grapheme cluster within <see cref="MaxValueLength"/>.</summary>
    private static string Cut(string value)
    {
        if (value.Length <= MaxValueLength)
        {
            return value;
        }

        int length = 0;
        while (true)
        {
            int next = StringInfo.GetNextTextElementLength(value.AsSpan(length));
            if (length + next > MaxValueLength)
            {
                return value[..length];
            }

            length += next;
        }
    }

    /// <summary>
    /// <paramref name="text"/> with its attribute references replaced, as attribute entry values, block attribute lines and include
    /// targets are read. A reference to an attribute that is not defined stays as written.
    /// </summary>
    public string Substitute(string text)
    {
        if (!text.Contains('{'))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        int copied = 0;
        for (int index = text.IndexOf('{'); index >= 0; index = text.IndexOf('{', index + 1))
        {
            int end = ReferenceEnd(text, index);
            if (end < 0 || Reference(text[(index + 1)..(end - 1)]) is not { } value)
            {
                continue;
            }

            result.Append(text, copied, index - copied).Append(value);
            copied = end;
            index = end - 1;
            if (result.Length > MaxValueLength)
            {
                break;
            }
        }

        return result.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The index after the <c>}</c> of the reference that starts at <paramref name="open"/>, or -1 when there is no name.</summary>
    public static int ReferenceEnd(ReadOnlySpan<char> text, int open)
    {
        int index = open + 1;
        if (index >= text.Length || !Chars.IsWord(text[index]))
        {
            return -1;
        }

        while (index < text.Length && (Chars.IsWord(text[index]) || text[index] == '-'))
        {
            index++;
        }

        return index < text.Length && text[index] == '}' ? index + 1 : -1;
    }

    /// <summary>
    /// An attribute entry line, <c>:name: value</c>, <c>:!name:</c> or <c>:name!:</c>: the name lower-cased without the characters
    /// a name cannot have, the value as written (null to unset) and where it starts.
    /// </summary>
    public static bool TryEntry(ReadOnlySpan<char> line, out string name, out string? value)
    {
        name = string.Empty;
        value = null;
        if (line.Length < 3 || line[0] != ':')
        {
            return false;
        }

        int close = line[1..].IndexOf(':') + 1;
        int first = line[1] == '!' ? 2 : 1;
        if (close <= first || !Chars.IsWord(line[first]) || (close + 1 < line.Length && !Chars.IsBlank(line[close + 1])))
        {
            return false;
        }

        ReadOnlySpan<char> raw = line[1..close];
        bool unset = raw[0] == '!' || raw[^1] == '!';
        var clean = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (Chars.IsWord(c) || c == '-')
            {
                clean.Append(char.ToLowerInvariant(c));
            }
        }

        name = clean.ToString() switch
        {
            "hardbreaks" => "hardbreaks-option",
            "numbered" => "sectnums",
            var other => other,
        };
        value = unset ? null : line[(close + 1)..].TrimStart().ToString();
        return true;
    }
}
