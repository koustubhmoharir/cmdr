using Mdedit.Core.Asciidoc;

namespace Scratchpad.Core;

/// <summary>One entry of an attribute line, with its places in the line.</summary>
/// <param name="Name">The name of a named entry, or null for a positional one.</param>
/// <param name="Value">The value, without quotes.</param>
/// <param name="Start">Where the entry starts: after the bracket or the comma before it.</param>
/// <param name="ValueStart">Where the value starts; inside the quotes of a quoted one.</param>
/// <param name="ValueEnd">Where the value ends; inside the quotes of a quoted one.</param>
/// <param name="Quoted">Whether the value is in quotes.</param>
/// <param name="End">Where the entry ends: at the comma after it or the closing bracket.</param>
internal sealed record AttributeEntry(string? Name, string Value, int Start, int ValueStart, int ValueEnd, bool Quoted, int End)
{
    /// <summary>Where the value with its quotes ends.</summary>
    public int WrittenEnd => ValueEnd + (Quoted ? 1 : 0);
}

/// <summary>A block attribute line, <c>[…]</c>, read as Asciidoctor reads an attribute list.</summary>
internal static class AttributeLine
{
    /// <summary>The entries of a line that starts with <c>[</c> and ends with <c>]</c>.</summary>
    public static List<AttributeEntry> Parse(string line)
    {
        var entries = new List<AttributeEntry>();
        int limit = line.Length - 1;
        int index = 1;

        // A quote character with no closing quote after some place has none after a later place either.
        bool noDouble = false;
        bool noSingle = false;
        while (true)
        {
            int start = index;
            index = SkipBlanks(line, index, limit);
            string? name = null;
            int nameEnd = NameEnd(line, index, limit);
            if (nameEnd > index)
            {
                int equals = SkipBlanks(line, nameEnd, limit);
                if (equals < limit && line[equals] == '=')
                {
                    name = line[index..nameEnd];
                    index = SkipBlanks(line, equals + 1, limit);
                }
            }

            (string value, int valueStart, int valueEnd, bool quoted) =
                Value(line, ref index, limit, ref noDouble, ref noSingle);

            // What is after a quoted value and before the comma belongs to the entry.
            int comma = line.IndexOf(',', index, limit - index);
            int end = comma < 0 ? limit : comma;
            entries.Add(new AttributeEntry(name, value, start, valueStart, valueEnd, quoted, end));
            if (comma < 0)
            {
                return entries;
            }

            index = comma + 1;
        }
    }

    /// <summary>Whether text follows a quoted value before its comma, which makes the line unclear.</summary>
    public static bool HasTextAfterQuote(string line, AttributeEntry entry) =>
        entry.Quoted && line.AsSpan(entry.WrittenEnd, entry.End - entry.WrittenEnd).ContainsAnyExcept(' ', '\t');

    private static (string Value, int Start, int End, bool Quoted) Value(
        string line, ref int index, int limit, ref bool noDouble, ref bool noSingle)
    {
        if (index < limit && line[index] is '"' or '\'')
        {
            char quote = line[index];
            if (!(quote == '"' ? noDouble : noSingle))
            {
                for (int end = index + 1; end < limit; end++)
                {
                    if (line[end] == quote && (end == index + 1 || line[end - 1] != '\\'))
                    {
                        string value = line[(index + 1)..end].Replace("\\" + quote, quote.ToString(), StringComparison.Ordinal);
                        var result = (value, index + 1, end, true);
                        index = end + 1;
                        return result;
                    }
                }

                (noDouble, noSingle) = quote == '"' ? (true, noSingle) : (noDouble, true);
            }
        }

        int start = index;
        int comma = line.IndexOf(',', index, limit - index);
        index = comma < 0 ? limit : comma;
        int stop = index;
        while (stop > start && Chars.IsBlank(line[stop - 1]))
        {
            stop--;
        }

        return (line[start..stop], start, stop, false);
    }

    private static int SkipBlanks(string line, int index, int limit)
    {
        while (index < limit && Chars.IsBlank(line[index]))
        {
            index++;
        }

        return index;
    }

    private static int NameEnd(string line, int index, int limit)
    {
        if (index >= limit || !Chars.IsWord(line[index]))
        {
            return index;
        }

        do
        {
            index++;
        }
        while (index < limit && (Chars.IsWord(line[index]) || line[index] == '-'));

        return index;
    }

    /// <summary>The options that a list of entries sets: <c>%name</c> in the first entry, <c>options=</c> and <c>opts=</c>.</summary>
    public static HashSet<string> Options(List<AttributeEntry> entries)
    {
        var options = new HashSet<string>(StringComparer.Ordinal);
        if (IsShorthand(entries[0]))
        {
            string value = entries[0].Value;
            int percent = value.IndexOf('%');
            while (percent >= 0)
            {
                int end = value.AsSpan(percent + 1).IndexOfAny('.', '#', '%');
                end = end < 0 ? value.Length : percent + 1 + end;
                options.Add(value[(percent + 1)..end]);
                percent = end < value.Length ? value.IndexOf('%', end) : -1;
            }
        }

        foreach (AttributeEntry entry in entries)
        {
            if (entry.Name is "options" or "opts")
            {
                options.UnionWith(entry.Value.Split(',').Select(option => option.Trim()));
            }
        }

        return options;
    }

    /// <summary>Whether a first entry is read as <c>style#id.role%option</c>.</summary>
    public static bool IsShorthand(AttributeEntry first) => first is { Name: null, Quoted: false } && !first.Value.Contains(' ');
}
