using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>Links: bare addresses, <c>url[text]</c>, <c>link:</c>, <c>mailto:</c> and email addresses.</summary>
internal sealed partial class InlineParser
{
    private static readonly string[] Schemes = ["https", "http", "file", "ftp", "irc"];

    /// <summary>Records a link over the source <c>[start, end)</c> whose cells the caller marks, and returns its id.</summary>
    public int AddWrittenLink(string url, int start, int end)
    {
        int id = _links.Count;
        _links.Add(new LinkInfo(id, url, start, end, false));
        return id;
    }

    /// <summary>Records a link over the construct <c>[from, to)</c> and returns its id.</summary>
    private int AddLink(string url, int from, int to, bool autolink)
    {
        int id = _links.Count;
        _links.Add(new LinkInfo(id, url, Math.Max(0, _text[from].Offset), Math.Max(0, _text[to - 1].End), autolink));
        return id;
    }

    /// <summary>Puts <c>[from, to)</c> in a link.</summary>
    private void Mark(int from, int to, int link)
    {
        for (int index = from; index < to; index++)
        {
            _text[index].Link = link;
            _text[index].Flags |= InlineStyle.Link;
        }
    }

    /// <summary>
    /// The text to show of a link's brackets <c>[from, to)</c>: all of it, or its first positional value when it is an attribute
    /// list. A <c>^</c> at the end, which asks for a new window, is not shown. Empty when there is none.
    /// </summary>
    /// <param name="from">The start of the brackets' content.</param>
    /// <param name="to">Its end.</param>
    /// <param name="separator">The character that makes the content an attribute list.</param>
    private (int From, int To) LinkText(int from, int to, char separator = '=')
    {
        UnescapeBrackets(from, to);
        if (_text.Match.AsSpan(from, to - from).Contains(separator))
        {
            AttributeList attributes = AttributeList.Parse(Characters(from, to));
            if (attributes.Positional(0) is { } first)
            {
                if (first.Value.Length < to - from)
                {
                    (from, to) = (from + first.Start, from + first.Start + first.Length);
                }
            }
            else
            {
                return (from, from);
            }
        }

        if (to > from && _text[to - 1].Match == '^')
        {
            _text.Hide(to - 1, to);
            to--;
        }

        return (from, to);
    }

    /// <summary>A link with a text of its own: hides the rest of the construct <c>[start, end)</c>.</summary>
    private void TextLink(string url, int start, int textFrom, int textTo, int end)
    {
        Span(InlineSpanKind.Link, start, textFrom, textTo, end);
        Mark(textFrom, textTo, AddLink(url, start, end, autolink: false));
        _text.Hide(start, textFrom);
        _text.Hide(textTo, end);
    }

    /// <summary>Bare URLs, <c>&lt;url&gt;</c> and <c>url[text]</c>, also after <c>link:</c>.</summary>
    private void Addresses()
    {
        string match = _text.Match;
        if (!match.Contains("://", StringComparison.Ordinal))
        {
            return;
        }

        int[] targetStops = NextIndex(match, static (text, index) => Chars.IsSpace(text[index]) || text[index] is '[' or ']');
        int[] bareStops = NextIndex(match, static (text, index) => Chars.IsSpace(text[index]) || text[index] is '[' or ']' or '<' or Atom.Markup);
        int[] spaces = NextIndex(match, static (text, index) => Chars.IsSpace(text[index]));
        int[] angles = NextIndex(match, static (text, index) => text[index] is '>');
        int[] brackets = NextCloseBracket(match);
        var trimmed = new Dictionary<int, int>();
        int position = 0;
        foreach (int colon in Occurrences(match, "://"))
        {
            int start = SchemeStart(match, colon);
            if (start < position)
            {
                continue;
            }

            bool escaped = start > 0 && match[start - 1] == '\\';
            int before = start - (escaped ? 2 : 1);
            bool macro = match.AsSpan(0, start).EndsWith("link:");
            char prefix = before < 0 ? '\n' : match[before];
            if (!macro && !(Chars.IsSpace(prefix) || prefix is '<' or '>' or '&' or '(' or ')' or '[' or ']' or ';' or '"' or '\'' or Atom.Markup))
            {
                continue;
            }

            int after = colon + 3;
            int stop = targetStops[after];
            int close = stop > after && match[stop] == '[' ? brackets[stop + 1] : -1;
            if (close >= 0)
            {
                position = close + 1;
                if (escaped)
                {
                    _text.Hide(start - 1, start);
                    continue;
                }

                if (macro)
                {
                    _text.Hide(start - 5, start);
                }

                (int from, int to) = LinkText(stop + 1, close);
                string url = _text.Target(start, stop);
                if (from < to)
                {
                    TextLink(url, start, from, to, close + 1);
                }
                else
                {
                    Mark(start, stop, AddLink(url, start, close + 1, autolink: false));
                    _text.Hide(stop, close + 1);
                }

                continue;
            }

            int end;
            int angle = prefix == '<' && after < match.Length ? angles[after + 1] : -1;
            if (angle >= 0 && (spaces[after] < 0 || angle < spaces[after]) && !escaped)
            {
                end = angle;
                _text.Hide(before, start);
                _text.Hide(angle, angle + 1);
                position = angle + 1;
            }
            else
            {
                end = BareEnd(match, after, bareStops, trimmed);
                if (end <= after || macro || prefix is '"' or '\'')
                {
                    continue;
                }

                if (escaped)
                {
                    _text.Hide(start - 1, start);
                    position = end;
                    continue;
                }

                if (match[end - 1] is ';' or ':')
                {
                    end--;
                    if (end > after && match[end - 1] == ')')
                    {
                        end--;
                    }
                }

                if (end <= after)
                {
                    continue;
                }

                position = end;
            }

            Mark(start, end, AddLink(_text.Target(start, end), start, end, autolink: true));
        }

        _text.Apply();
    }

    /// <summary>Where the scheme that ends at <paramref name="colon"/> starts, or -1 when there is no known one.</summary>
    private static int SchemeStart(string match, int colon)
    {
        foreach (string scheme in Schemes)
        {
            if (match.AsSpan(0, colon).EndsWith(scheme))
            {
                return colon - scheme.Length;
            }
        }

        return -1;
    }

    /// <summary>The end of a bare address: punctuation at the end of the run of address characters is not part of it.</summary>
    private static int BareEnd(string match, int after, int[] stops, Dictionary<int, int> trimmed)
    {
        int run = stops[after] < 0 ? match.Length : stops[after];
        if (!trimmed.TryGetValue(run, out int end))
        {
            end = run;
            while (end > 0 && match[end - 1] is ',' or '.' or '?' or '!' or ')' or Atom.Delimiter)
            {
                end--;
            }

            trimmed[run] = end;
        }

        return end;
    }

    /// <summary><c>link:target[text]</c> and <c>mailto:address[text,subject,body]</c>.</summary>
    private void LinkMacros()
    {
        string match = _text.Match;
        if (!match.Contains("link:", StringComparison.Ordinal) && !match.Contains("mailto:", StringComparison.Ordinal))
        {
            return;
        }

        int[] stops = NextIndex(match, static (text, index) => Chars.IsSpace(text[index]) || text[index] == '[');
        int[] brackets = NextCloseBracket(match);
        foreach (string name in (ReadOnlySpan<string>)["link:", "mailto:"])
        {
            bool mail = name[0] == 'm';
            int position = 0;
            foreach (int start in Occurrences(match, name))
            {
                int target = start + name.Length;
                if (start < position || _text[start].IsHidden || _text[start].Link >= 0
                    || (target < match.Length && (match[target] == ':' || Chars.IsSpace(match[target]))))
                {
                    continue;
                }

                int open = stops[target];
                int close = open >= 0 && match[open] == '[' ? brackets[open + 1] : -1;
                if (close < 0 || Escaped(match, start))
                {
                    continue;
                }

                position = close + 1;
                (int from, int to) = LinkText(open + 1, close, mail ? ',' : '=');
                string url = (mail ? "mailto:" : string.Empty) + _text.Target(target, open);
                if (from < to)
                {
                    TextLink(url, start, from, to, close + 1);
                }
                else
                {
                    Mark(target, open, AddLink(url, start, close + 1, autolink: false));
                    _text.Hide(start, target);
                    _text.Hide(open, close + 1);
                }
            }
        }

        _text.Apply();
    }

    private void Emails()
    {
        string match = _text.Match;
        int position = 0;
        foreach (int at in Occurrences(match, "@"))
        {
            int start = at;
            while (start > position && (Chars.IsWord(match[start - 1]) || match[start - 1] is '-' or '.' or '%' or '+' or '&'))
            {
                start--;
            }

            while (start < at && !Chars.IsWord(match[start]))
            {
                start++;
            }

            int end = start < at ? EmailEnd(match, at + 1) : -1;
            if (end < 0 || _text[start].Link >= 0)
            {
                continue;
            }

            position = end;
            char prefix = start > 0 ? match[start - 1] : '\n';
            if (prefix == '\\')
            {
                _text.Hide(start - 1, start);
            }
            else if (prefix is not (':' or '/' or Atom.Markup))
            {
                Mark(start, end, AddLink("mailto:" + _text.Target(start, end), start, end, autolink: true));
            }
        }

        _text.Apply();
    }

    /// <summary>The end of the domain of an email address that starts at <paramref name="from"/>, or -1.</summary>
    private static int EmailEnd(string match, int from)
    {
        if (from >= match.Length || !char.IsLetterOrDigit(match[from]))
        {
            return -1;
        }

        int run = from;
        while (run < match.Length && (char.IsLetterOrDigit(match[run]) || match[run] is '_' or '-' or '.'))
        {
            run++;
        }

        // The last dot followed by two to five letters and the end of a word.
        for (int dot = run - 2; dot > from; dot--)
        {
            if (match[dot] != '.')
            {
                continue;
            }

            int end = dot + 1;
            while (end < run && char.IsAsciiLetter(match[end]))
            {
                end++;
            }

            if (end - dot - 1 is >= 2 and <= 5 && (end >= match.Length || !Chars.IsWord(match[end])))
            {
                return end;
            }
        }

        return -1;
    }
}
