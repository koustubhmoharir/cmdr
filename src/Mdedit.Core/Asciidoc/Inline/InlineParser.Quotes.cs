using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>Quoted text: Asciidoctor's substitutions of <c>QUOTE_SUBS</c>, applied in its order.</summary>
internal sealed partial class InlineParser
{
    private static readonly QuoteRule[] QuoteRules =
    [
        new("**", "**", false, InlineStyle.Strong, InlineSpanKind.Strong),
        new("*", "*", true, InlineStyle.Strong, InlineSpanKind.Strong),
        new("\"`", "`\"", true, InlineStyle.None, InlineSpanKind.Other),
        new("'`", "`'", true, InlineStyle.None, InlineSpanKind.Other, NotBefore: "`"),
        new("``", "``", false, InlineStyle.Code, InlineSpanKind.Code),
        new("`", "`", true, InlineStyle.Code, InlineSpanKind.Code, NotBefore: "\"'`", NotAfter: "\"'`"),
        new("__", "__", false, InlineStyle.Emphasis, InlineSpanKind.Emphasis),
        new("_", "_", true, InlineStyle.Emphasis, InlineSpanKind.Emphasis),
        new("##", "##", false, InlineStyle.None, InlineSpanKind.Highlight),
        new("#", "#", true, InlineStyle.None, InlineSpanKind.Highlight, NotBefore: "&"),
    ];

    /// <summary>One quoted text rule.</summary>
    /// <param name="Open">The opening mark.</param>
    /// <param name="Close">The closing mark.</param>
    /// <param name="Constrained">Whether the marks must be at the edges of words.</param>
    /// <param name="Flags">The style of the content.</param>
    /// <param name="Kind">The kind of the container a copy adds again.</param>
    /// <param name="NotBefore">More characters that cannot precede a constrained opening mark.</param>
    /// <param name="NotAfter">More characters that cannot follow a constrained closing mark.</param>
    private sealed record QuoteRule(
        string Open,
        string Close,
        bool Constrained,
        InlineStyle Flags,
        InlineSpanKind Kind,
        string NotBefore = "",
        string NotAfter = "");

    /// <summary>A match of a quoted text rule: where its attribute list, its opening mark and its closing mark are.</summary>
    private readonly record struct Quoted(int Start, int Open, int Close);

    private void QuotedText()
    {
        if (_text.Match.AsSpan().IndexOfAny("*_`#^~") < 0)
        {
            return;
        }

        foreach (QuoteRule rule in QuoteRules)
        {
            if (_text.Match.Contains(rule.Open, StringComparison.Ordinal))
            {
                Apply(rule);
            }
        }

        UnescapeScripts('^');
        UnescapeScripts('~');
    }

    private void Apply(QuoteRule rule)
    {
        string match = _text.Match;
        int[] closers = NextIndex(match, (text, index) => ClosesAt(rule, text, index));
        int[] brackets = NextIndex(match, static (text, index) => text[index] == ']');
        int position = 0;
        while (position < match.Length)
        {
            Quoted found;
            if (rule.Constrained)
            {
                // Either the construct is at the start of a line, or a character that may precede it comes first.
                if ((position == 0 || match[position - 1] == '\n') && TryQuoted(rule, match, position, closers, brackets, out found))
                {
                    Quote(rule, found, escape: -1);
                }
                else if (MayPrecede(rule, match[position]) && TryQuoted(rule, match, position + 1, closers, brackets, out found))
                {
                    Quote(rule, found, match[position] == '\\' ? position : -1);
                }
                else
                {
                    position++;
                    continue;
                }
            }
            else if (match[position] == '\\' && TryQuoted(rule, match, position + 1, closers, brackets, out found))
            {
                // An escaped unconstrained mark stays as written; later rules still read it.
                _text.Hide(position, position + 1);
            }
            else if (TryQuoted(rule, match, position, closers, brackets, out found))
            {
                Quote(rule, found, escape: -1);
            }
            else
            {
                position++;
                continue;
            }

            position = found.Close + rule.Close.Length;
        }

        _text.Apply();
    }

    private static bool MayPrecede(QuoteRule rule, char c) =>
        !(Chars.IsWord(c) || c is ';' or ':' or '}' or '<' or '>' or '&' || rule.NotBefore.Contains(c));

    /// <summary>Whether a closing mark of the rule can be at <paramref name="index"/>.</summary>
    private static bool ClosesAt(QuoteRule rule, string text, int index)
    {
        if (!text.AsSpan(index).StartsWith(rule.Close))
        {
            return false;
        }

        if (!rule.Constrained)
        {
            return true;
        }

        int after = index + rule.Close.Length;
        return index > 0 && !Chars.IsSpace(text[index - 1])
            && (after >= text.Length || !(Chars.IsWord(text[after]) || rule.NotAfter.Contains(text[after])));
    }

    /// <summary>A construct at <paramref name="start"/>: an optional attribute list, the opening mark, content and the closing mark.</summary>
    private static bool TryQuoted(QuoteRule rule, string text, int start, int[] closers, int[] brackets, out Quoted found)
    {
        found = default;
        if (start >= text.Length)
        {
            return false;
        }

        int open = start;
        if (text[start] == '[')
        {
            int close = brackets[start + 1];
            if (close <= start + 1)
            {
                return false;
            }

            open = close + 1;
        }

        if (!text.AsSpan(open).StartsWith(rule.Open))
        {
            return false;
        }

        int content = open + rule.Open.Length;
        if (content >= text.Length || (rule.Constrained && Chars.IsSpace(text[content])))
        {
            return false;
        }

        int closer = closers[content + 1];
        found = new Quoted(start, open, closer);
        return closer >= 0;
    }

    /// <summary>Hides the marks of a match and styles its content.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="found">The match.</param>
    /// <param name="escape">The position of a backslash before a constrained match, or -1.</param>
    private void Quote(QuoteRule rule, Quoted found, int escape)
    {
        int content = found.Open + rule.Open.Length;
        int end = found.Close + rule.Close.Length;
        if (escape >= 0)
        {
            _text.Hide(escape, escape + 1);
            if (found.Start == found.Open)
            {
                return;
            }

            // An escaped attribute list is text; the marks after it still format.
        }

        bool quotes = rule.Open.Length == 2 && rule.Open[0] is '"' or '\'';
        int from = escape >= 0 ? found.Open : found.Start;
        _text.Hide(from, found.Open);
        _text.Style(content, found.Close, rule.Flags);
        if (quotes)
        {
            // The quote characters stay; the backticks are the marks.
            _text.Hide(found.Open + 1, content);
            _text.Hide(found.Close, found.Close + 1);
        }
        else
        {
            _text.Hide(found.Open, content);
            _text.Hide(found.Close, end);
        }

        Span(rule.Kind, from, content, found.Close, end);
    }

    /// <summary>Superscripts and subscripts are shown with their marks; only the backslash of an escaped one goes.</summary>
    private void UnescapeScripts(char mark)
    {
        string match = _text.Match;
        if (!match.Contains(mark))
        {
            return;
        }

        int[] stops = NextIndex(match, (text, index) => text[index] == mark || Chars.IsSpace(text[index]));
        for (int index = 0; index + 2 < match.Length; index++)
        {
            if (match[index] != '\\' || match[index + 1] != mark)
            {
                continue;
            }

            int stop = stops[Math.Min(index + 3, match.Length)];
            if (stop >= 0 && match[stop] == mark && !Chars.IsSpace(match[index + 2]))
            {
                _text.Hide(index, index + 1);
            }
        }

        _text.Apply();
    }
}
