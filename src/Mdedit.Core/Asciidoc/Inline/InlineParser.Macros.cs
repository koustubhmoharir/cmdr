using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// The macros other than links: keys, buttons and menus, images and icons, index terms, anchors and footnotes. They run in
/// Asciidoctor's order, the links and cross references among them.
/// </summary>
internal sealed partial class InlineParser
{
    private void Macros()
    {
        string match = _text.Match;
        if (match.AsSpan().IndexOfAny("[(:@<") < 0)
        {
            return;
        }

        if (_options.Attributes.Has("experimental"))
        {
            Keys();
            Menus();
        }

        Images();
        IndexTerms();
        Addresses();
        LinkMacros();
        Emails();
        BibliographyAnchor();
        Anchors();
        CrossReferences();
        Footnotes();
    }

    /// <summary>The places where <paramref name="name"/> starts in the text as the pass sees it.</summary>
    private static IEnumerable<int> Occurrences(string match, string name)
    {
        for (int start = match.IndexOf(name, StringComparison.Ordinal); start >= 0; start = match.IndexOf(name, start + 1, StringComparison.Ordinal))
        {
            yield return start;
        }
    }

    /// <summary><c>kbd:[Ctrl+C]</c> and <c>btn:[OK]</c>: their text.</summary>
    private void Keys()
    {
        string match = _text.Match;
        int[] brackets = NextCloseBracket(match);
        foreach (string name in (ReadOnlySpan<string>)["kbd:[", "btn:["])
        {
            int position = 0;
            foreach (int start in Occurrences(match, name))
            {
                int content = start + name.Length;
                int close = brackets[content];
                if (start < position || close <= content || Escaped(match, start))
                {
                    continue;
                }

                UnescapeBrackets(content, close);
                _text.Hide(start, content);
                _text.Hide(close, close + 1);
                if (name[0] == 'k')
                {
                    _text.Style(content, close, InlineStyle.Code);
                }

                Span(InlineSpanKind.Other, start, content, close, close + 1);
                position = close + 1;
            }
        }

        _text.Apply();
    }

    /// <summary><c>menu:File[Save]</c>: the menu, an arrow and the items as written.</summary>
    private void Menus()
    {
        string match = _text.Match;
        int[] brackets = NextCloseBracket(match);
        int[] opens = NextIndex(match, static (text, index) => text[index] is '[' or '\n');
        int position = 0;
        foreach (int start in Occurrences(match, "menu:"))
        {
            int name = start + 5;
            int open = name < match.Length ? opens[name] : -1;
            if (start < position || open <= name || match[open] != '[' || !(Chars.IsWord(match[name]) || match[name] == '&')
                || Chars.IsSpace(match[open - 1]))
            {
                continue;
            }

            int close = brackets[open + 1];
            if (close < 0 || Escaped(match, start))
            {
                continue;
            }

            int items = open + 1 + Chars.Blanks(match, open + 1);
            _text.Hide(start, name);
            _text.Hide(open, items);
            _text.Hide(close, close + 1);
            if (items < close)
            {
                Atom[] arrow = Generated(" \u203A ", start);
                for (int index = 0; index < arrow.Length; index++)
                {
                    arrow[index].Offset = Atom.Generated;
                }

                _text.Insert(items, arrow);
            }

            position = close + 1;
        }

        _text.Apply();
    }

    /// <summary><c>image:target[alt]</c>, the block form <c>image::</c>, and <c>icon:name[]</c>.</summary>
    private void Images()
    {
        string match = _text.Match;
        bool images = match.Contains("image:", StringComparison.Ordinal);
        if (!images && !match.Contains("icon:", StringComparison.Ordinal))
        {
            return;
        }

        int[] brackets = NextCloseBracket(match);
        int[] opens = NextIndex(match, static (text, index) => text[index] is '[' or '\n');
        int position = 0;
        if (_options.BlockImage)
        {
            Image(match, 0, 7, brackets, opens);
            _text.Apply();
            return;
        }

        foreach (string name in (ReadOnlySpan<string>)["image:", "icon:"])
        {
            position = 0;
            foreach (int start in Occurrences(match, name))
            {
                if (start >= position)
                {
                    position = Image(match, start, name.Length, brackets, opens);
                }
            }
        }

        _text.Apply();
    }

    /// <summary>One image or icon at <paramref name="start"/>; returns where the next one can start.</summary>
    private int Image(string match, int start, int name, int[] brackets, int[] opens)
    {
        int target = start + name;
        if (target >= match.Length || match[target] is ':' or '[' || Chars.IsSpace(match[target]))
        {
            return start;
        }

        int open = opens[target];
        if (open < 0 || match[open] != '[' || Chars.IsSpace(match[open - 1]))
        {
            return start;
        }

        int close = brackets[open + 1];
        if (close < 0 || Escaped(match, start))
        {
            return start;
        }

        bool icon = match[start + 1] == 'c';
        if (_options.ForId && !icon)
        {
            // An image is a tag, so its text is no part of an id; an icon is its name in brackets.
            _text.Hide(start, close + 1);
            return close + 1;
        }

        UnescapeBrackets(open + 1, close);
        AttributeList attributes = AttributeList.Parse(Characters(open + 1, close));
        AttributeValue? alt = !icon && attributes.Positional(0) is { } positional ? positional
            : attributes.Named.TryGetValue("alt", out AttributeValue named) && named.Value.Length > 0 ? named
            : null;
        string shown = alt?.Value ?? BaseName(_text.Shown(target, open));
        if (icon)
        {
            Atom[] text = Generated($"[{shown}]", start);
            for (int index = 0; index < text.Length; index++)
            {
                text[index].Flags |= InlineStyle.Image;
            }

            _text.Insert(start, text);
            _text.Hide(start, close + 1);
            return close + 1;
        }

        Atom[] marker = Generated("[image] ", start);
        for (int index = 0; index < marker.Length; index++)
        {
            marker[index].Offset = Atom.Generated;
            marker[index].Role = StyleRole.ImageMarker;
        }

        _text.Insert(start, marker);
        if (alt is { } value)
        {
            int from = open + 1 + value.Start;
            int to = from + value.Length;
            _text.Hide(start, from);
            _text.Style(from, to, InlineStyle.Image);
            _text.Hide(to, close + 1);
            Span(InlineSpanKind.Image, start, from, to, close + 1);
        }
        else
        {
            Atom[] text = Generated(shown, start);
            for (int index = 0; index < text.Length; index++)
            {
                text[index].Flags |= InlineStyle.Image;
            }

            _text.Insert(start, text);
            _text.Hide(start, close + 1);
        }

        return close + 1;
    }

    /// <summary>The characters of <c>[from, to)</c>, one for each atom, so that an index in them is an index of atoms.</summary>
    private string Characters(int from, int to)
    {
        var text = new char[to - from];
        for (int index = 0; index < text.Length; index++)
        {
            text[index] = _text[from + index].Char;
        }

        return new string(text);
    }

    /// <summary>The name of an image's file without its extension, <c>_</c> and <c>-</c> as spaces.</summary>
    private static string BaseName(string target)
    {
        string name = target[(target.LastIndexOfAny(['/', '\\']) + 1)..];
        int dot = name.LastIndexOf('.');
        return (dot > 0 ? name[..dot] : name).Replace('_', ' ').Replace('-', ' ');
    }

    /// <summary><c>((term))</c> shows its term; <c>(((a,b)))</c> and <c>indexterm:[…]</c> show nothing.</summary>
    private void IndexTerms()
    {
        string match = _text.Match;
        if (match.Contains("((", StringComparison.Ordinal))
        {
            int[] ends = NextIndex(match, static (text, index) =>
                text.AsSpan(index).StartsWith("))") && (index + 2 >= text.Length || text[index + 2] != ')'));
            int position = 0;
            foreach (int start in Occurrences(match, "(("))
            {
                int end = start + 3 <= match.Length ? ends[start + 3] : -1;
                if (start < position || end < 0 || Escaped(match, start))
                {
                    continue;
                }

                if (match[start + 2] == '(' && match[end - 1] == ')')
                {
                    _text.Hide(start, end + 2);
                }
                else
                {
                    _text.Hide(start, start + 2);
                    _text.Hide(end, end + 2);
                }

                position = end + 2;
            }
        }

        if (match.Contains("indexterm", StringComparison.Ordinal))
        {
            int[] brackets = NextCloseBracket(match);
            foreach (string name in (ReadOnlySpan<string>)["indexterm:[", "indexterm2:["])
            {
                foreach (int start in Occurrences(match, name))
                {
                    int close = brackets[start + name.Length];
                    if (close < 0 || _text[start].IsHidden || Escaped(match, start))
                    {
                        continue;
                    }

                    bool visible = name[9] == '2';
                    _text.Hide(start, visible ? start + name.Length : close + 1);
                    _text.Hide(close, close + 1);
                }
            }
        }

        _text.Apply();
    }

    /// <summary><c>[[[id]]]</c> at the start of a bibliography item shows its label in brackets.</summary>
    private void BibliographyAnchor()
    {
        string match = _text.Match;
        if (!_options.Bibliography || !match.StartsWith("[[[", StringComparison.Ordinal))
        {
            return;
        }

        int id = Chars.IdLength(match, 3);
        int close = match.IndexOf("]]]", StringComparison.Ordinal);
        if (id == 0 || close < 3 + id || (close > 3 + id && match[3 + id] != ','))
        {
            return;
        }

        _text.Hide(0, 2);
        if (close > 3 + id)
        {
            int label = 4 + id + Chars.Blanks(match, 4 + id);
            _text.Hide(3, label);
        }

        _text.Hide(close + 1, close + 3);
        _text.Apply();
    }

    /// <summary><c>[[id]]</c>, <c>[[id,reftext]]</c> and <c>anchor:id[reftext]</c> are not shown.</summary>
    private void Anchors()
    {
        string match = _text.Match;
        if (match.Contains("[[", StringComparison.Ordinal))
        {
            int[] ends = NextIndex(match, static (text, index) => text.AsSpan(index).StartsWith("]]"));
            int position = 0;
            foreach (int start in Occurrences(match, "[["))
            {
                int id = start < position ? 0 : Chars.IdLength(match, start + 2);
                if (id == 0)
                {
                    continue;
                }

                int after = start + 2 + id;
                int end = after < match.Length ? ends[after] : -1;
                bool closed = end >= 0 && (end == after || (end == after + 1 && match[after] == ' ') || (match[after] == ',' && end > after + 1));
                if (!closed || Escaped(match, start))
                {
                    continue;
                }

                _text.Hide(start, end + 2);
                position = end + 2;
            }
        }

        if (match.Contains("anchor:", StringComparison.Ordinal))
        {
            int[] brackets = NextCloseBracket(match);
            foreach (int start in Occurrences(match, "anchor:"))
            {
                int id = Chars.IdLength(match, start + 7);
                int open = start + 7 + id;
                int close = id > 0 && open < match.Length && match[open] == '[' ? brackets[open + 1] : -1;
                if (close >= 0 && !_text[start].IsHidden && !Escaped(match, start))
                {
                    _text.Hide(start, close + 1);
                }
            }
        }

        _text.Apply();
    }

    /// <summary><c>footnote:[text]</c> stands where it is, its text in square brackets.</summary>
    private void Footnotes()
    {
        string match = _text.Match;
        if (!match.Contains("footnote", StringComparison.Ordinal))
        {
            return;
        }

        int[] brackets = NextCloseBracket(match);
        int position = 0;
        foreach (int start in Occurrences(match, "footnote"))
        {
            int index = start + 8;
            bool reference = match.AsSpan(index).StartsWith("ref:[");
            if (reference)
            {
                index += 4;
            }
            else if (index < match.Length && match[index] == ':')
            {
                index++;
                while (index < match.Length && (Chars.IsWord(match[index]) || match[index] == '-'))
                {
                    index++;
                }
            }

            // footnote:[…], footnote:id[…] or footnoteref:[…]: the colon is part of each.
            bool macro = reference || (start + 8 < match.Length && match[start + 8] == ':');
            if (!macro || start < position || index >= match.Length || match[index] != '[')
            {
                continue;
            }

            int open = index;
            int close = brackets[open + 1];
            if (close < 0 || Escaped(match, start))
            {
                continue;
            }

            position = close + 1;
            Footnote(match, start, open, close, reference);
        }

        _text.Apply();
    }

    private void Footnote(string match, int start, int open, int close, bool reference)
    {
        string id;
        int content = open + 1;
        if (reference)
        {
            int comma = match.IndexOf(',', content, close - content);
            id = _text.Shown(content, comma < 0 ? close : comma);
            content = comma < 0 ? close : comma + 1;
        }
        else
        {
            id = match[(start + 9)..open];
        }

        if (content == close && id.Length == 0)
        {
            return;
        }

        UnescapeBrackets(content, close);
        _text.Hide(start, open);
        _text.Hide(open + 1, content);
        if (content == close)
        {
            // A reference to a footnote defined before: its text again, as far as the document may still grow, else its id.
            // The added text stands at the opening bracket, so that the offsets of the line stay in order.
            string text = _catalog.Footnotes.TryGetValue(id, out string? defined) && _catalog.TryExpand(defined.Length) ? defined : id;
            _text.Insert(close, Generated(text, open));
            Span(InlineSpanKind.Other, start, open, open + 1, close + 1);
        }
        else
        {
            if (id.Length > 0)
            {
                _catalog.Footnotes.TryAdd(id, _text.Shown(content, close).Trim());
            }

            // The brackets are shown, but they belong to the macro: a copy of part of the text adds them.
            Span(InlineSpanKind.Other, start, content, close, close + 1);
        }
    }
}
