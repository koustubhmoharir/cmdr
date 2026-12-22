using System.Globalization;
using System.Net;

namespace Mdedit.Core.Asciidoc;

/// <summary>
/// Attribute references, character references and the backslashes of escaped replacements. A reference is replaced by the
/// characters it stands for, which all take the offset of its first character.
/// </summary>
internal sealed partial class InlineParser
{
    private void References()
    {
        string match = _text.Match;
        if (!match.Contains('{'))
        {
            return;
        }

        int[] closers = NextIndex(match, static (text, index) => text[index] is '}' or '\n');
        for (int open = match.IndexOf('{'); open >= 0; open = match.IndexOf('{', open + 1))
        {
            // {name}, {counter:name} or {set:name}, a backslash before either brace keeping it as written.
            int close = closers[open + 1];
            if (close < 0 || match[close] != '}' || close == open + 1)
            {
                continue;
            }

            bool escapedClose = match[close - 1] == '\\';
            ReadOnlySpan<char> name = match.AsSpan(open + 1, close - open - 1 - (escapedClose ? 1 : 0));
            bool counter = name.StartsWith("counter:") || name.StartsWith("counter2:");
            if (!counter && !name.StartsWith("set:") && !IsName(name))
            {
                continue;
            }

            bool escapedOpen = open > 0 && match[open - 1] == '\\';
            if (escapedOpen || escapedClose)
            {
                if (escapedOpen)
                {
                    _text.Hide(open - 1, open, Atom.Delimiter);
                }

                if (escapedClose)
                {
                    _text.Hide(close - 1, close, Atom.Delimiter);
                }
            }
            else if (counter)
            {
                string arguments = name[(name.IndexOf(':') + 1)..].ToString();
                int? place = _options.Repeated ? null : _text[open].Offset;
                string number = _catalog.Count(arguments, _options.Attributes, place);
                Expand(open, close + 1, name.StartsWith("counter2:") ? string.Empty : number, markup: false);
            }
            else if (!name.StartsWith("set:"))
            {
                string key = name.ToString();
                if (_catalog.Counter(key.ToLowerInvariant(), _options.Attributes) is { } counted)
                {
                    Expand(open, close + 1, counted, markup: false);
                }
                else if (_options.Attributes.Reference(key) is { } value)
                {
                    Expand(open, close + 1, value, markup: _options.Attributes.Has(key.ToLowerInvariant()) || IsMarkupIntrinsic(key));
                }
            }

            open = close;
        }

        _text.Apply();
    }

    private static bool IsName(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty || !Chars.IsWord(name[0]))
        {
            return false;
        }

        foreach (char c in name)
        {
            if (!(Chars.IsWord(c) || c == '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The intrinsic attributes whose value is the plain character, which later rules read.</summary>
    private static bool IsMarkupIntrinsic(string name) =>
        name.ToLowerInvariant() is "startsb" or "endsb" or "vbar" or "caret" or "asterisk" or "tilde" or "backslash" or "backtick";

    /// <summary>
    /// Replaces the reference at <c>[from, to)</c> with its value. A document can only expand so much: past that, references
    /// stay as written.
    /// </summary>
    private void Expand(int from, int to, string value, bool markup)
    {
        if (!_catalog.TryExpand(value.Length))
        {
            return;
        }

        Atom origin = _text[from];
        var atoms = new Atom[value.Length];
        for (int index = 0; index < atoms.Length; index++)
        {
            atoms[index] = origin with { Char = value[index], Match = markup ? value[index] : Atom.Protected, End = _text[to - 1].End };
        }

        _text.Replace(from, to, atoms);
    }

    /// <summary>
    /// Decodes character references and takes the backslash of an escaped replacement: <c>\(C)</c>, <c>\--</c>, <c>\...</c>,
    /// <c>\-&gt;</c>, <c>a\'s</c> and <c>\&amp;copy;</c>.
    /// </summary>
    private void Replacements()
    {
        string match = _text.Match;
        if (match.AsSpan().IndexOfAny('\\', '&') < 0)
        {
            return;
        }

        for (int index = 0; index < match.Length; index++)
        {
            if (match[index] == '&')
            {
                int length = ReferenceLength(match.AsSpan(index));
                if (length == 0)
                {
                    continue;
                }

                if (index > 0 && match[index - 1] == '\\')
                {
                    _text.Hide(index - 1, index, Atom.Delimiter);
                }
                else
                {
                    Decode(index, index + length);
                }

                index += length - 1;
            }
            else if (match[index] == '\\' && EscapesReplacement(match, index))
            {
                _text.Hide(index, index + 1, Atom.Delimiter);
            }
        }

        _text.Apply();
    }

    private static bool EscapesReplacement(string match, int slash)
    {
        ReadOnlySpan<char> rest = match.AsSpan(slash + 1);
        if (rest.StartsWith("(C)") || rest.StartsWith("(R)") || rest.StartsWith("(TM)") || rest.StartsWith("...") || rest.StartsWith("`'")
            || rest.StartsWith("->") || rest.StartsWith("=>") || rest.StartsWith("<-") || rest.StartsWith("<="))
        {
            return true;
        }

        bool afterWord = slash > 0 && Chars.IsWord(match[slash - 1]);
        if (rest.StartsWith("--"))
        {
            return rest.Length == 2 || rest[2] is ' ' or '\n' || (afterWord && Chars.IsWord(rest[2]));
        }

        return rest.Length > 1 && rest[0] == '\'' && slash > 0 && char.IsLetterOrDigit(match[slash - 1]) && char.IsLetter(rest[1]);
    }

    /// <summary>The length of the character reference at the start of <paramref name="text"/>, or 0.</summary>
    private static int ReferenceLength(ReadOnlySpan<char> text)
    {
        int index = 1;
        if (index < text.Length && text[index] == '#')
        {
            index++;
            bool hex = index < text.Length && text[index] == 'x';
            index += hex ? 1 : 0;
            int digits = index;
            while (index < text.Length && index - digits <= 6 && (hex ? char.IsAsciiHexDigit(text[index]) : char.IsAsciiDigit(text[index])))
            {
                index++;
            }

            int count = index - digits;
            if (count < 2 || count > (hex ? 5 : 6))
            {
                return 0;
            }
        }
        else
        {
            while (index < text.Length && index <= 32 && char.IsAsciiLetter(text[index]))
            {
                index++;
            }

            if (index < 3)
            {
                return 0;
            }

            for (int digit = 0; digit < 2 && index < text.Length && char.IsAsciiDigit(text[index]); digit++)
            {
                index++;
            }
        }

        return index < text.Length && text[index] == ';' ? index + 1 : 0;
    }

    private void Decode(int from, int to)
    {
        if (_options.ForId)
        {
            _text.Hide(from, to);
            return;
        }

        string reference = _text.Shown(from, to);
        string decoded = WebUtility.HtmlDecode(reference);
        if (decoded == reference || decoded.Length == 0 || decoded.Length > 2)
        {
            return;
        }

        Atom origin = _text[from];
        var atoms = new Atom[decoded.Length];
        for (int index = 0; index < atoms.Length; index++)
        {
            atoms[index] = origin with { Char = decoded[index], Match = Atom.Protected, End = _text[to - 1].End };
        }

        _text.Replace(from, to, atoms);
    }
}
