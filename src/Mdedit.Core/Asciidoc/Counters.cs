using System.Globalization;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// The counters of a document, as Asciidoctor keeps them: a counter is also the attribute of its name, so <c>{name}</c> gives
/// its value and an attribute entry gives it a new one. A counter that is read twice at one place, once for the id or the
/// reference text of its title and once where the title is shown, counts once.
/// </summary>
internal sealed class Counters
{
    private readonly Dictionary<string, (string Value, int Entries)> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> _atPlace = [];

    /// <summary>The value of the counter <paramref name="name"/> where <paramref name="attributes"/> hold, or null when no count holds there.</summary>
    public string? Value(string name, DocumentAttributes attributes) =>
        _values.TryGetValue(name, out (string Value, int Entries) counter) && counter.Entries == attributes.Entries(name)
            ? counter.Value
            : null;

    /// <summary>The next value of a counter.</summary>
    /// <param name="arguments">The name, and after a colon the value to start with.</param>
    /// <param name="attributes">The attributes at the counter's place.</param>
    /// <param name="place">The offset of the counter, or null for one that counts each time it is read.</param>
    /// <param name="preview">Whether the value is only looked at: nothing is counted.</param>
    public string Count(string arguments, DocumentAttributes attributes, int? place, bool preview)
    {
        if (place is { } counted && _atPlace.TryGetValue(counted, out string? known))
        {
            return known;
        }

        string[] parts = arguments.Split(':', 3);
        string name = parts[0];
        string? current = Value(name, attributes) ?? attributes.Get(name);
        string next = !string.IsNullOrEmpty(current) ? Next(current)
            : parts.Length > 1 ? parts[1]
            : "1";
        if (!preview)
        {
            _values[name] = (next, attributes.Entries(name));
            if (place is { } at)
            {
                _atPlace[at] = next;
            }
        }

        return next;
    }

    /// <summary>Forgets the counts, not the values already counted at a place.</summary>
    public void Restart() => _values.Clear();

    /// <summary>A number plus one; else the successor of the text, as <c>a</c> to <c>b</c> and <c>z</c> to <c>aa</c>.</summary>
    private static string Next(string value)
    {
        if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            && number < long.MaxValue
            && number.ToString(CultureInfo.InvariantCulture) == value)
        {
            return (number + 1).ToString(CultureInfo.InvariantCulture);
        }

        char[] text = value.ToCharArray();
        int leftmost = -1;
        for (int index = text.Length - 1; index >= 0; index--)
        {
            char c = text[index];
            if (!char.IsAsciiLetterOrDigit(c))
            {
                continue;
            }

            leftmost = index;
            if (c is not ('9' or 'z' or 'Z'))
            {
                text[index]++;
                return new string(text);
            }

            text[index] = c switch { '9' => '0', 'z' => 'a', _ => 'A' };
        }

        if (leftmost < 0)
        {
            text[^1]++;
            return new string(text);
        }

        // Every digit and letter carried: one more stands before the first.
        char added = text[leftmost] switch { '0' => '1', var letter => letter };
        return new string(text).Insert(leftmost, added.ToString());
    }
}
