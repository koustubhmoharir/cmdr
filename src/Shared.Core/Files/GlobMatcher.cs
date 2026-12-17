namespace Shared.Core;

/// <summary>How one token of a glob segment matches: one given character, any one character, any run of characters, or a bracket class.</summary>
internal enum GlobTokenKind
{
    /// <summary>A character that must be the given one (a plain character, or one written with a backslash).</summary>
    Char,

    /// <summary>A question mark: any one character.</summary>
    AnyChar,

    /// <summary>A star: any run of characters, the empty run included.</summary>
    AnyRun,

    /// <summary>A bracket class such as <c>[a-z]</c>, <c>[!0-9]</c> or <c>[]x]</c>.</summary>
    Class,
}

/// <summary>A bracket class: its ranges of characters, and whether it is negated with <c>!</c> or <c>^</c>.</summary>
internal sealed class GlobClass
{
    /// <summary>Creates a class from its ranges. A single character is a range from itself to itself.</summary>
    /// <param name="negated">Whether the class matches the characters that its ranges do not.</param>
    /// <param name="ranges">The inclusive ranges of characters.</param>
    public GlobClass(bool negated, (char Low, char High)[] ranges)
    {
        Negated = negated;
        Ranges = ranges;
    }

    /// <summary>Whether the class matches the characters that its ranges do not.</summary>
    public bool Negated { get; }

    /// <summary>The inclusive ranges of characters that the class lists.</summary>
    public (char Low, char High)[] Ranges { get; }
}

/// <summary>One token of a glob segment. <see cref="Char"/> is used for <see cref="GlobTokenKind.Char"/> only, and <see cref="Class"/> for <see cref="GlobTokenKind.Class"/> only.</summary>
internal readonly record struct GlobToken(GlobTokenKind Kind, char Char, GlobClass? Class);

/// <summary>
/// One segment of a glob: the tokens that match one name, or <see cref="DoubleStar"/>, which matches zero or more whole names (folders).
/// </summary>
internal readonly record struct GlobSegment(bool DoubleStar, GlobToken[] Tokens);

/// <summary>
/// The glob syntax of gitignore(5) and the matching of a path against it, without regular expressions. A glob is split into segments at its
/// slashes; a segment matches one name with a backtracking matcher over its tokens, and the segments match a path with the same kind of
/// backtracking, where a <c>**</c> segment takes any number of names. The backtracking keeps one point to return to, so the work grows with the
/// product of the lengths, not exponentially, and no recursion grows with the length of the input.
/// </summary>
internal static class GlobMatcher
{
    /// <summary>The token of a star.</summary>
    private static readonly GlobToken AnyRunToken = new(GlobTokenKind.AnyRun, '\0', null);

    /// <summary>The token of a question mark.</summary>
    private static readonly GlobToken AnyCharToken = new(GlobTokenKind.AnyChar, '\0', null);

    /// <summary>
    /// Compiles the body of a glob: the text after any leading <c>!</c>, leading <c>/</c> and trailing <c>/</c> have been removed. A
    /// <c>**</c> segment is a segment of its own only when the glob has more than one segment; alone, <c>**</c> is a star.
    /// A trailing <c>**</c> is compiled as one name followed by zero or more, so that <c>abc/**</c> matches what is inside <c>abc</c>
    /// but not <c>abc</c> itself.
    /// </summary>
    /// <param name="body">The glob text.</param>
    public static GlobSegment[] Compile(string body)
    {
        ArgumentNullException.ThrowIfNull(body);

        List<string> parts = SplitSegments(body);
        bool several = parts.Count > 1;
        var segments = new List<GlobSegment>(parts.Count + 1);
        foreach (string part in parts)
        {
            if (several && part == "**")
            {
                segments.Add(new GlobSegment(true, []));
            }
            else
            {
                segments.Add(new GlobSegment(false, Tokenize(part)));
            }
        }

        if (several && segments[^1].DoubleStar)
        {
            segments.Insert(segments.Count - 1, new GlobSegment(false, [AnyRunToken]));
        }

        return segments.ToArray();
    }

    /// <summary>
    /// The index of the <c>]</c> that closes the bracket class opened at <paramref name="open"/>, or -1 when the class is not closed, in which
    /// case its <c>[</c> is an ordinary character. A <c>]</c> right after the opening (or after <c>!</c> or <c>^</c>) is a member of the class.
    /// </summary>
    /// <param name="text">The text that holds the class.</param>
    /// <param name="open">The index of the <c>[</c>.</param>
    public static int ClassEnd(string text, int open)
    {
        int j = open + 1;
        if (j < text.Length && (text[j] == '!' || text[j] == '^'))
        {
            j++;
        }

        if (j < text.Length && text[j] == ']')
        {
            j++;
        }

        while (j < text.Length)
        {
            if (text[j] == ']')
            {
                return j;
            }

            j += text[j] == '\\' ? 2 : 1;
        }

        return -1;
    }

    /// <summary>
    /// Splits a glob at its slashes that are not escaped and not inside a bracket class. A class can hold a slash, which then never matches a
    /// name, as in git.
    /// </summary>
    /// <param name="body">The glob text.</param>
    public static List<string> SplitSegments(string body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var parts = new List<string>();
        int start = 0;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\\')
            {
                i++; // the escaped character, slash included, is part of the segment
            }
            else if (c == '[')
            {
                int end = ClassEnd(body, i);
                if (end >= 0)
                {
                    i = end;
                }
            }
            else if (c == '/')
            {
                parts.Add(body[start..i]);
                start = i + 1;
            }
        }

        parts.Add(body[start..]);
        return parts;
    }

    /// <summary>
    /// Whether a relative path matches the segments: each segment matches one name, and a <c>**</c> segment matches zero or more names.
    /// The path uses <c>/</c> between its names, and has no leading or trailing <c>/</c>.
    /// </summary>
    /// <param name="segments">The compiled glob.</param>
    /// <param name="path">The relative path.</param>
    /// <param name="ignoreCase">Whether letters are compared without case.</param>
    public static bool MatchPath(GlobSegment[] segments, string path, bool ignoreCase)
    {
        string[] names = path.Split('/');
        int n = names.Length;
        int m = segments.Length;
        int si = 0;
        int ci = 0;
        int starSegment = -1; // the last ** seen, and how many names it has taken so far
        int starName = 0;
        while (ci < n)
        {
            if (si < m && segments[si].DoubleStar)
            {
                starSegment = si;
                starName = ci;
                si++;
            }
            else if (si < m && MatchName(segments[si].Tokens, names[ci], ignoreCase))
            {
                si++;
                ci++;
            }
            else if (starSegment >= 0)
            {
                // The last ** takes one more name, and the segments after it are matched again from there.
                starName++;
                ci = starName;
                si = starSegment + 1;
            }
            else
            {
                return false;
            }
        }

        while (si < m && segments[si].DoubleStar)
        {
            si++;
        }

        return si == m;
    }

    /// <summary>Whether one name (which has no slash) matches the tokens of a segment.</summary>
    /// <param name="tokens">The tokens of the segment.</param>
    /// <param name="name">The name.</param>
    /// <param name="ignoreCase">Whether letters are compared without case.</param>
    public static bool MatchName(GlobToken[] tokens, string name, bool ignoreCase)
    {
        int ti = 0;
        int xi = 0;
        int starToken = -1; // the last star seen, and how many characters it has taken so far
        int starChar = 0;
        while (xi < name.Length)
        {
            if (ti < tokens.Length && tokens[ti].Kind == GlobTokenKind.AnyRun)
            {
                starToken = ti;
                starChar = xi;
                ti++;
            }
            else if (ti < tokens.Length && MatchToken(tokens[ti], name[xi], ignoreCase))
            {
                ti++;
                xi++;
            }
            else if (starToken >= 0)
            {
                starChar++;
                xi = starChar;
                ti = starToken + 1;
            }
            else
            {
                return false;
            }
        }

        while (ti < tokens.Length && tokens[ti].Kind == GlobTokenKind.AnyRun)
        {
            ti++;
        }

        return ti == tokens.Length;
    }

    /// <summary>Turns the text of one segment into its tokens. A backslash makes the next character an ordinary one.</summary>
    private static GlobToken[] Tokenize(string part)
    {
        var tokens = new List<GlobToken>(part.Length);
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            switch (c)
            {
                case '\\':
                    if (i + 1 < part.Length)
                    {
                        tokens.Add(new GlobToken(GlobTokenKind.Char, part[i + 1], null));
                        i++;
                    }
                    else
                    {
                        tokens.Add(new GlobToken(GlobTokenKind.Char, '\\', null)); // a lone backslash at the end is itself
                    }

                    break;

                case '*':
                    // A run of stars is one star, as ** inside a name is.
                    if (tokens.Count == 0 || tokens[^1].Kind != GlobTokenKind.AnyRun)
                    {
                        tokens.Add(AnyRunToken);
                    }

                    break;

                case '?':
                    tokens.Add(AnyCharToken);
                    break;

                case '[':
                    int end = ClassEnd(part, i);
                    if (end >= 0)
                    {
                        tokens.Add(ParseClass(part, i, end));
                        i = end;
                    }
                    else
                    {
                        tokens.Add(new GlobToken(GlobTokenKind.Char, '[', null)); // an unclosed [ is a plain character
                    }

                    break;

                default:
                    tokens.Add(new GlobToken(GlobTokenKind.Char, c, null));
                    break;
            }
        }

        return tokens.ToArray();
    }

    /// <summary>The class that the brackets from <paramref name="open"/> to <paramref name="close"/> hold.</summary>
    private static GlobToken ParseClass(string text, int open, int close)
    {
        int k = open + 1;
        bool negated = false;
        if (k < close && (text[k] == '!' || text[k] == '^'))
        {
            negated = true;
            k++;
        }

        var ranges = new List<(char Low, char High)>();
        while (k < close)
        {
            char low = ReadClassChar(text, ref k, close);
            char high = low;
            if (k + 1 < close && text[k] == '-')
            {
                k++;
                high = ReadClassChar(text, ref k, close);
            }

            ranges.Add((low, high));
        }

        return new GlobToken(GlobTokenKind.Class, '\0', new GlobClass(negated, ranges.ToArray()));
    }

    /// <summary>Reads one character of a class, taking the character after a backslash, and moves past it.</summary>
    private static char ReadClassChar(string text, ref int k, int close)
    {
        if (text[k] == '\\' && k + 1 < close)
        {
            char escaped = text[k + 1];
            k += 2;
            return escaped;
        }

        return text[k++];
    }

    /// <summary>Whether a character matches a token of a name.</summary>
    private static bool MatchToken(GlobToken token, char c, bool ignoreCase)
    {
        switch (token.Kind)
        {
            case GlobTokenKind.Char:
                return ignoreCase ? char.ToUpperInvariant(token.Char) == char.ToUpperInvariant(c) : token.Char == c;

            case GlobTokenKind.AnyChar:
                return true;

            case GlobTokenKind.Class:
                return InClass(token.Class!, c, ignoreCase);

            default:
                return false;
        }
    }

    /// <summary>Whether a character is in a class. Without case, a letter is in the class when its other case is.</summary>
    private static bool InClass(GlobClass cls, char c, bool ignoreCase)
    {
        bool found = Contains(cls, c);
        if (!found && ignoreCase)
        {
            found = Contains(cls, char.ToLowerInvariant(c)) || Contains(cls, char.ToUpperInvariant(c));
        }

        return found != cls.Negated;
    }

    private static bool Contains(GlobClass cls, char c)
    {
        foreach ((char low, char high) in cls.Ranges)
        {
            if (c >= low && c <= high)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>How letters compare in a glob. It follows <see cref="PathComparison"/>: without case on Windows and macOS, with it elsewhere.</summary>
internal static class GlobCase
{
    /// <summary>The case rule of the file system the program runs on.</summary>
    public static bool Default { get; } = PathComparison.Comparer.Equals("a", "A");
}
