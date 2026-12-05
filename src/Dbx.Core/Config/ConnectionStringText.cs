using System.Data.Common;
using System.Text;

namespace Dbx.Core.Config;

/// <summary>A range of characters in a text: where it starts and how long it is.</summary>
/// <param name="Start">The index of the first character.</param>
/// <param name="Length">The number of characters.</param>
public readonly record struct TextSpan(int Start, int Length)
{
    /// <summary>The index just after the last character.</summary>
    public int End => Start + Length;
}

/// <summary>
/// One keyword and value of a connection string, with where they are in the text.
/// </summary>
/// <param name="Keyword">The keyword as written, without the spaces around it. A literal '=' is written as '=='.</param>
/// <param name="Key">The key the builder uses: the keyword with '==' read as '=', trimmed and lower-cased (invariant).</param>
/// <param name="Value">The value as <see cref="DbConnectionStringBuilder"/> reads it: quotes removed, a doubled quote read as one, and
/// the spaces around an unquoted value removed.</param>
/// <param name="KeywordSpan">The span of the keyword in the text, without the spaces around it.</param>
/// <param name="ValueSpan">The span of the raw value in the text, quotes included, without the spaces around an unquoted value. An empty
/// unquoted value has an empty span just after the '='.</param>
/// <param name="PairEnd">The index of the ';' that ends the pair, or the length of the text when the pair is the last one.</param>
public sealed record ConnectionStringEntry(string Keyword, string Key, string Value, TextSpan KeywordSpan, TextSpan ValueSpan, int PairEnd);

/// <summary>
/// The pairs of an ADO.NET connection string with the text they were read from, so that the text can be edited without changing
/// what is not edited. The grammar is that of <see cref="DbConnectionStringBuilder"/> (the generic, non-ODBC rules): pairs are
/// separated by ';', a '=' in a keyword is written '==', a value may be quoted with ' or " (a doubled quote inside is one quote),
/// an empty pair is allowed, and the spaces around a keyword and an unquoted value are not part of them.
/// </summary>
/// <remarks>
/// <see cref="TryParse"/> returns a result only when the builder reads the same keys and values, so a string this class reads is one
/// the builder reads the same way. Anything else, including a control character, is not tokenized, and callers fall back to the builder.
/// </remarks>
public sealed class ConnectionStringText
{
    private readonly IReadOnlyList<ConnectionStringEntry> _entries;

    private ConnectionStringText(string text, IReadOnlyList<ConnectionStringEntry> entries)
    {
        Text = text;
        _entries = entries;
    }

    /// <summary>The connection string as it was given.</summary>
    public string Text { get; }

    /// <summary>The pairs in the order they are in the text. A key that occurs more than once has one entry per occurrence.</summary>
    public IReadOnlyList<ConnectionStringEntry> Entries => _entries;

    /// <summary>
    /// Reads the text. Returns null when it is not a connection string the builder reads the same way: a grammar error, a control
    /// character, or any key or value that differs from the builder's (a duplicated key counts its last occurrence).
    /// </summary>
    /// <param name="text">The connection string.</param>
    public static ConnectionStringText? TryParse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (char c in text)
        {
            if (char.IsControl(c) && !char.IsWhiteSpace(c))
            {
                return null;
            }
        }

        List<ConnectionStringEntry>? entries = Scan(text);
        if (entries is null || !AgreesWithBuilder(text, entries))
        {
            return null;
        }

        return new ConnectionStringText(text, entries);
    }

    /// <summary>The last occurrence of a key, the one the builder keeps. Null when the key does not occur.</summary>
    /// <param name="key">The key, as <see cref="ConnectionStringEntry.Key"/> gives it.</param>
    public ConnectionStringEntry? Last(string key)
    {
        ConnectionStringEntry? found = null;
        foreach (ConnectionStringEntry entry in _entries)
        {
            if (string.Equals(entry.Key, key, StringComparison.Ordinal))
            {
                found = entry;
            }
        }

        return found;
    }

    /// <summary>
    /// The normalized key of a keyword as the user wrote it: trimmed and lower-cased (invariant). A literal '=' is not unescaped here.
    /// </summary>
    internal static string NormalizeKey(string keyword) => keyword.Trim().ToLowerInvariant();

    /// <summary>
    /// Replaces spans of a text with new text. The spans must not overlap. Replacement is done from the end, so the spans keep their
    /// indexes in the original text.
    /// </summary>
    internal static string ReplaceSpans(string text, IEnumerable<(TextSpan Span, string Text)> edits)
    {
        var result = new StringBuilder(text);
        foreach ((TextSpan span, string replacement) in edits.OrderByDescending(edit => edit.Span.Start))
        {
            result.Remove(span.Start, span.Length).Insert(span.Start, replacement);
        }

        return result.ToString();
    }

    /// <summary>Splits the text into pairs. Null when the grammar is violated; the builder's rules are checked by the caller.</summary>
    private static List<ConnectionStringEntry>? Scan(string text)
    {
        var entries = new List<ConnectionStringEntry>();
        int pos = 0;
        int length = text.Length;
        while (true)
        {
            while (pos < length && char.IsWhiteSpace(text[pos]))
            {
                pos++;
            }

            if (pos >= length)
            {
                return entries;
            }

            if (text[pos] == ';')
            {
                pos++;
                continue;
            }

            int keywordStart = pos;
            var key = new StringBuilder();
            while (true)
            {
                if (pos >= length)
                {
                    return null;
                }

                char c = text[pos];
                if (c != '=')
                {
                    key.Append(c);
                    pos++;
                    continue;
                }

                if (pos + 1 < length && text[pos + 1] == '=')
                {
                    key.Append('=');
                    pos += 2;
                    continue;
                }

                break;
            }

            int keywordEnd = pos;
            pos++;
            int keywordStartTrimmed = keywordStart;
            while (keywordStartTrimmed < keywordEnd && char.IsWhiteSpace(text[keywordStartTrimmed]))
            {
                keywordStartTrimmed++;
            }

            int keywordEndTrimmed = keywordEnd;
            while (keywordEndTrimmed > keywordStartTrimmed && char.IsWhiteSpace(text[keywordEndTrimmed - 1]))
            {
                keywordEndTrimmed--;
            }

            int valueEq = pos;
            while (pos < length && char.IsWhiteSpace(text[pos]))
            {
                pos++;
            }

            string value;
            TextSpan valueSpan;
            if (pos < length && (text[pos] == '\'' || text[pos] == '"'))
            {
                char quote = text[pos];
                int valueStart = pos;
                var builtValue = new StringBuilder();
                pos++;
                while (true)
                {
                    if (pos >= length)
                    {
                        return null;
                    }

                    char c = text[pos];
                    if (c == quote)
                    {
                        if (pos + 1 < length && text[pos + 1] == quote)
                        {
                            builtValue.Append(quote);
                            pos += 2;
                            continue;
                        }

                        break;
                    }

                    builtValue.Append(c);
                    pos++;
                }

                pos++;
                value = builtValue.ToString();
                valueSpan = new TextSpan(valueStart, pos - valueStart);
                while (pos < length && char.IsWhiteSpace(text[pos]))
                {
                    pos++;
                }

                if (pos < length && text[pos] != ';')
                {
                    return null;
                }
            }
            else
            {
                int valueStart = pos;
                while (pos < length && text[pos] != ';')
                {
                    pos++;
                }

                int valueEnd = pos;
                while (valueEnd > valueStart && char.IsWhiteSpace(text[valueEnd - 1]))
                {
                    valueEnd--;
                }

                value = text.Substring(valueStart, valueEnd - valueStart);
                valueSpan = valueEnd == valueStart ? new TextSpan(valueEq, 0) : new TextSpan(valueStart, valueEnd - valueStart);
            }

            string keyword = text.Substring(keywordStartTrimmed, keywordEndTrimmed - keywordStartTrimmed);
            entries.Add(new ConnectionStringEntry(
                keyword,
                NormalizeKey(key.ToString()),
                value,
                new TextSpan(keywordStartTrimmed, keywordEndTrimmed - keywordStartTrimmed),
                valueSpan,
                pos));
            if (pos < length)
            {
                pos++;
            }
        }
    }

    /// <summary>
    /// True when the builder accepts the text and reads the same key set and value for every key: the last occurrence of a key
    /// gives its value, and an unquoted empty last occurrence removes the key, as the builder does.
    /// </summary>
    private static bool AgreesWithBuilder(string text, List<ConnectionStringEntry> entries)
    {
        DbConnectionStringBuilder builder;
        try
        {
            builder = new DbConnectionStringBuilder { ConnectionString = text };
        }
        catch (ArgumentException)
        {
            return false;
        }

        var last = new Dictionary<string, ConnectionStringEntry>(StringComparer.Ordinal);
        foreach (ConnectionStringEntry entry in entries)
        {
            last[entry.Key] = entry;
        }

        int expectedCount = 0;
        foreach (ConnectionStringEntry entry in last.Values)
        {
            bool absent = entry.ValueSpan.Length == 0;
            if (!absent)
            {
                expectedCount++;
            }

            if (builder.ContainsKey(entry.Key) == absent)
            {
                return false;
            }

            if (!absent && !string.Equals(Convert.ToString(builder[entry.Key], System.Globalization.CultureInfo.InvariantCulture), entry.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return builder.Count == expectedCount;
    }
}
