using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Passthroughs, which are taken out before the other substitutions: <c>+++x+++</c>, <c>++x++</c>, <c>$$x$$</c>,
/// <c>pass:[x]</c>, <c>+x+</c> and <c>stem:[x]</c>. Their content is protected from every later rule.
/// </summary>
internal sealed partial class InlineParser
{
    private void Passthroughs()
    {
        string match = _text.Match;
        if (match.Contains("++", StringComparison.Ordinal) || match.Contains("$$", StringComparison.Ordinal))
        {
            FencedPassthroughs();
        }

        if (_text.Match.Contains("pass:", StringComparison.Ordinal))
        {
            PassMacros();
        }

        if (_text.Match.Contains('+'))
        {
            ConstrainedPassthroughs();
        }

        if (_text.Match.Contains("stem:", StringComparison.Ordinal) || _text.Match.Contains("math:", StringComparison.Ordinal))
        {
            Stems();
        }
    }

    /// <summary>Hides a passthrough's marks and protects its content.</summary>
    private void Pass(int from, int content, int contentEnd, int to)
    {
        _text.Hide(from, content, Atom.Delimiter);
        _text.Protect(content, contentEnd);
        _text.Hide(contentEnd, to, Atom.Delimiter);
        Span(InlineSpanKind.Other, from, content, contentEnd, to);
    }

    /// <summary><c>+++x+++</c>, <c>++x++</c> and <c>$$x$$</c>, with their attribute lists and escapes.</summary>
    private void FencedPassthroughs()
    {
        string match = _text.Match;
        int[] triples = NextIndex(match, static (text, index) => text.AsSpan(index).StartsWith("+++"));
        int[] doubles = NextIndex(match, static (text, index) => text.AsSpan(index).StartsWith("++"));
        int[] dollars = NextIndex(match, static (text, index) => text.AsSpan(index).StartsWith("$$"));
        int[] brackets = NextIndex(match, static (text, index) => text[index] == ']');
        int position = 0;
        while (position < match.Length)
        {
            // [attributes] and up to two backslashes may come before the mark.
            int start = position;
            int mark = start;
            if (match[mark] == '[' && brackets[mark + 1] > mark + 1)
            {
                mark = brackets[mark + 1] + 1;
            }

            int slashes = 0;
            while (slashes < 2 && mark < match.Length && match[mark] == '\\')
            {
                mark++;
                slashes++;
            }

            int length = 0;
            int close = -1;
            if (mark + 1 < match.Length && match[mark] == '+' && match[mark + 1] == '+')
            {
                close = mark + 2 < match.Length && match[mark + 2] == '+' ? triples[mark + 3] : -1;
                length = close >= 0 ? 3 : 2;
                close = close >= 0 ? close : doubles[mark + 2];
            }
            else if (mark + 1 < match.Length && match[mark] == '$' && match[mark + 1] == '$')
            {
                length = 2;
                close = dollars[mark + 2];
            }

            if (close < 0)
            {
                position++;
                continue;
            }

            if (slashes > 0)
            {
                _text.Hide(mark - 1, mark);
            }
            else
            {
                Pass(start, mark + length, close, close + length);
            }

            position = close + length;
        }

        _text.Apply();
    }

    /// <summary><c>pass:[x]</c> and <c>pass:q[x]</c>: the content as written.</summary>
    private void PassMacros()
    {
        string match = _text.Match;
        int[] brackets = NextCloseBracket(match);
        for (int start = match.IndexOf("pass:", StringComparison.Ordinal); start >= 0; start = match.IndexOf("pass:", start + 5, StringComparison.Ordinal))
        {
            int open = start + 5;
            while (open < match.Length && (char.IsAsciiLetterLower(match[open]) || match[open] is ',' or '-'))
            {
                open++;
            }

            int close = open < match.Length && match[open] == '[' ? brackets[open + 1] : -1;
            if (close < 0 || _text[start].IsHidden || Escaped(match, start))
            {
                continue;
            }

            UnescapeBrackets(open + 1, close);
            Pass(start, open + 1, close, close + 1);
            start = close - 4;
        }

        _text.Apply();
    }

    /// <summary><c>+x+</c> at the edges of words, with its attribute list and escape.</summary>
    private void ConstrainedPassthroughs()
    {
        string match = _text.Match;
        int[] closers = NextIndex(match, static (text, index) =>
            text[index] == '+' && index > 0 && !Chars.IsSpace(text[index - 1]) && (index + 1 >= text.Length || !Chars.IsWord(text[index + 1])));
        int[] brackets = NextIndex(match, static (text, index) => text[index] == ']');
        int position = 0;
        while (position < match.Length)
        {
            char c = match[position];
            bool lineStart = position == 0 || match[position - 1] == '\n';
            int construct = -1;
            if (lineStart && c is '[' or '+' or '\\')
            {
                construct = position;
            }
            // Passthroughs are taken out before the special characters are escaped, so '<', '>' and '&' can precede one, unlike
            // quoted text.
            else if (!(Chars.IsWord(c) || c is ';' or ':' or '\\'))
            {
                construct = position + 1;
            }
            else if (c is '\\' || (position + 2 < match.Length && match[position + 1] == '\\' && match[position + 2] == '+'))
            {
                construct = c == '\\' ? position : position + 1;
            }

            if (construct < 0 || construct >= match.Length)
            {
                position++;
                continue;
            }

            int mark = construct;
            if (match[mark] == '[' && brackets[mark + 1] > mark + 1)
            {
                mark = brackets[mark + 1] + 1;
            }

            bool escaped = mark < match.Length && match[mark] == '\\';
            mark += escaped ? 1 : 0;
            if (mark + 2 >= match.Length || match[mark] != '+' || Chars.IsSpace(match[mark + 1]) || closers[mark + 2] is not (>= 0 and var close))
            {
                position++;
                continue;
            }

            if (escaped)
            {
                _text.Hide(mark - 1, mark);
            }
            else
            {
                Pass(construct, mark + 1, close, close + 1);
            }

            position = close + 1;
        }

        _text.Apply();
    }

    /// <summary><c>stem:[x]</c>, <c>latexmath:[x]</c> and <c>asciimath:[x]</c> are shown as written.</summary>
    private void Stems()
    {
        string match = _text.Match;
        int[] brackets = NextCloseBracket(match);
        foreach (string name in (ReadOnlySpan<string>)["stem:", "latexmath:", "asciimath:"])
        {
            for (int start = match.IndexOf(name, StringComparison.Ordinal); start >= 0; start = match.IndexOf(name, start + name.Length, StringComparison.Ordinal))
            {
                int open = start + name.Length;
                while (open < match.Length && (char.IsAsciiLetterLower(match[open]) || match[open] is ',' or '-'))
                {
                    open++;
                }

                int close = open < match.Length && match[open] == '[' ? brackets[open + 1] : -1;
                if (close > open + 1 && !Escaped(match, start))
                {
                    _text.Protect(start, close + 1);
                    start = close + 1 - name.Length;
                }
            }
        }

        _text.Apply();
    }
}
