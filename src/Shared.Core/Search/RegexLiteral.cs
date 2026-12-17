using System.Text;

namespace Shared.Core;

/// <summary>
/// Finds a literal that every non-empty match of a .NET regex must contain, so a search can skip the lines that lack it.
/// The answer is conservative: a null is always safe, and a literal that is not really required would drop matching lines.
/// </summary>
/// <remarks>
/// <para>
/// The pattern is read at top level only. A group, a character class, <c>.</c>, an anchor and an escape that is not a
/// literal character all end the current run, and their contents are never used. Alternation (<c>|</c>), inline options
/// (<c>(?i)</c> and the like), comments (<c>(?#</c>) and anything not understood give up with null. A character followed by
/// a quantifier that allows zero repetitions is not part of any run. Because the rest of the pattern is a concatenation of
/// top-level atoms, every match contains each run contiguously.
/// </para>
/// </remarks>
internal static class RegexLiteral
{
    /// <summary>The letters that make <c>(?</c> an inline option group. <c>#</c> starts a comment, which is also refused.</summary>
    private const string OptionStarts = "imnsx-#";

    /// <summary>The letter escapes that match a position or a class and take no argument.</summary>
    private const string ZeroWidthOrClassEscapes = "dDwWsSbBAzZGtnrefva";

    /// <summary>
    /// What the atom before the current position was. A literal character can only be made optional when it is the one
    /// just before a quantifier, so the scan needs to know that.
    /// </summary>
    private enum Previous
    {
        /// <summary>Nothing precedes the position.</summary>
        Start,

        /// <summary>A literal character that is the last unit of the current run.</summary>
        Literal,

        /// <summary>Anything else: a group, a class, an escape, an anchor, or a quantified atom.</summary>
        Other,
    }

    /// <summary>
    /// The longest literal that every non-empty match of <paramref name="pattern"/> contains, or null when none can be
    /// proven. When two runs are equally long, the first one is returned.
    /// </summary>
    /// <param name="pattern">A regex in .NET syntax, as <see cref="SearchPattern"/> compiles it, without the whole-word wrapping.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is <c>null</c>.</exception>
    public static string? Required(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        if (!IsUnderstood(pattern))
        {
            return null;
        }

        return ScanTopLevel(pattern);
    }

    /// <summary>
    /// Checks the whole pattern before any run is read: there is no alternation or inline option or comment anywhere
    /// outside a class, every class and group is closed, and no escape is cut short. A pattern that fails here gives up.
    /// </summary>
    private static bool IsUnderstood(string pattern)
    {
        int depth = 0;
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\\')
            {
                if (i + 1 >= pattern.Length)
                {
                    return false;
                }

                i += 2;
                continue;
            }

            if (c == '[')
            {
                int end = ClassEnd(pattern, i);
                if (end < 0)
                {
                    return false;
                }

                i = end + 1;
                continue;
            }

            if (c == '|')
            {
                return false;
            }

            if (c == '(')
            {
                if (i + 2 < pattern.Length && pattern[i + 1] == '?' && OptionStarts.Contains(pattern[i + 2]))
                {
                    return false;
                }

                depth++;
            }
            else if (c == ')')
            {
                depth--;
                if (depth < 0)
                {
                    return false;
                }
            }

            i++;
        }

        return depth == 0;
    }

    /// <summary>
    /// Reads the top-level atoms of a pattern that <see cref="IsUnderstood"/> has accepted, and returns the longest run of
    /// literal characters, or null when there is none.
    /// </summary>
    private static string? ScanTopLevel(string pattern)
    {
        var current = new StringBuilder();
        string best = string.Empty;
        Previous previous = Previous.Start;

        // Ends the current run and keeps it when it is the longest so far. The first of equal runs wins.
        void CloseRun()
        {
            if (current.Length > best.Length)
            {
                best = current.ToString();
            }

            current.Clear();
        }

        // Applies a quantifier to the atom before it. A literal made optional leaves the run, and any other quantified literal
        // ends the run after itself, because the repetition breaks the contiguity that follows.
        void ApplyQuantifier(bool allowsZero)
        {
            if (previous == Previous.Literal && allowsZero)
            {
                current.Length--;
            }

            CloseRun();
            previous = Previous.Other;
        }

        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            switch (c)
            {
                case '\\':
                {
                    int next = ReadEscape(pattern, i, out bool isLiteral, out char literal);
                    if (next < 0)
                    {
                        return null;
                    }

                    if (isLiteral)
                    {
                        current.Append(literal);
                        previous = Previous.Literal;
                    }
                    else
                    {
                        CloseRun();
                        previous = Previous.Other;
                    }

                    i = next;
                    break;
                }

                case '(':
                {
                    int end = GroupEnd(pattern, i);
                    if (end < 0)
                    {
                        return null;
                    }

                    CloseRun();
                    previous = Previous.Other;
                    i = end + 1;
                    break;
                }

                case '[':
                {
                    int end = ClassEnd(pattern, i);
                    if (end < 0)
                    {
                        return null;
                    }

                    CloseRun();
                    previous = Previous.Other;
                    i = end + 1;
                    break;
                }

                case '.':
                case '^':
                case '$':
                    CloseRun();
                    previous = Previous.Other;
                    i++;
                    break;

                case '*':
                case '?':
                    ApplyQuantifier(allowsZero: true);
                    i++;
                    break;

                case '+':
                    ApplyQuantifier(allowsZero: false);
                    i++;
                    break;

                case '{':
                {
                    int end = QuantifierEnd(pattern, i, out int minimum);
                    if (end < 0)
                    {
                        // Not a quantifier, so the brace is a literal. It is refused as a run member all the same, and
                        // the character before it is treated as optional, which only ever shortens a run.
                        ApplyQuantifier(allowsZero: true);
                        i++;
                        break;
                    }

                    ApplyQuantifier(allowsZero: minimum == 0);
                    i = end;
                    break;
                }

                default:
                    current.Append(c);
                    previous = Previous.Literal;
                    i++;
                    break;
            }
        }

        CloseRun();
        return best.Length == 0 ? null : best;
    }

    /// <summary>
    /// Reads the escape at <paramref name="start"/>, a backslash. Sets <paramref name="isLiteral"/> when it stands for one
    /// ASCII character that is not a letter or digit, and returns the index after the escape. Returns -1 when the escape
    /// is not one that this reader understands. Escapes that are not literal characters are read only to find their end.
    /// </summary>
    private static int ReadEscape(string pattern, int start, out bool isLiteral, out char literal)
    {
        isLiteral = false;
        literal = '\0';
        if (start + 1 >= pattern.Length)
        {
            return -1;
        }

        char e = pattern[start + 1];
        if (e < 128 && !char.IsLetterOrDigit(e) && e != '_')
        {
            // The engine refuses \_ (an unrecognized escape), so it is not read as a literal here either.
            isLiteral = true;
            literal = e;
            return start + 2;
        }

        if (e >= '0' && e <= '9')
        {
            // A back reference or an octal escape: all its digits belong to it.
            int j = start + 1;
            while (j < pattern.Length && pattern[j] >= '0' && pattern[j] <= '9')
            {
                j++;
            }

            return j;
        }

        switch (e)
        {
            case 'p':
            case 'P':
                return pattern.Length > start + 2 && pattern[start + 2] == '{' ? SkipTo(pattern, start + 3, '}') : -1;

            case 'k':
                if (pattern.Length > start + 2 && pattern[start + 2] == '<')
                {
                    return SkipTo(pattern, start + 3, '>');
                }

                return pattern.Length > start + 2 && pattern[start + 2] == '\'' ? SkipTo(pattern, start + 3, '\'') : -1;

            case 'x':
                return pattern.Length > start + 3 && IsHex(pattern[start + 2]) && IsHex(pattern[start + 3]) ? start + 4 : -1;

            case 'u':
                if (pattern.Length <= start + 5)
                {
                    return -1;
                }

                for (int k = start + 2; k < start + 6; k++)
                {
                    if (!IsHex(pattern[k]))
                    {
                        return -1;
                    }
                }

                return start + 6;

            case 'c':
                return pattern.Length > start + 2 && char.IsAsciiLetter(pattern[start + 2]) ? start + 3 : -1;

            default:
                return e < 128 && ZeroWidthOrClassEscapes.Contains(e) ? start + 2 : -1;
        }
    }

    /// <summary>Returns the index just after <paramref name="close"/>, searching from <paramref name="from"/>, or -1 when it is missing.</summary>
    private static int SkipTo(string pattern, int from, char close)
    {
        int index = pattern.IndexOf(close, from);
        return index < 0 ? -1 : index + 1;
    }

    /// <summary>
    /// Returns the index of the <c>]</c> that closes the class opened at <paramref name="start"/>, or -1 when the class cannot be
    /// read. A class whose first member is <c>]</c>, or that holds a <c>[</c> (subtraction or a literal bracket), is refused.
    /// </summary>
    private static int ClassEnd(string pattern, int start)
    {
        int j = start + 1;
        if (j < pattern.Length && pattern[j] == '^')
        {
            j++;
        }

        if (j < pattern.Length && pattern[j] == ']')
        {
            return -1;
        }

        while (j < pattern.Length)
        {
            char c = pattern[j];
            if (c == '\\')
            {
                j += 2;
                continue;
            }

            if (c == '[')
            {
                return -1;
            }

            if (c == ']')
            {
                return j;
            }

            j++;
        }

        return -1;
    }

    /// <summary>
    /// Returns the index of the <c>)</c> that closes the group opened at <paramref name="start"/>, or -1 when it is not closed.
    /// Escapes and classes inside the group are skipped, so their parentheses do not count.
    /// </summary>
    private static int GroupEnd(string pattern, int start)
    {
        int depth = 0;
        int j = start;
        while (j < pattern.Length)
        {
            char c = pattern[j];
            if (c == '\\')
            {
                j += 2;
                continue;
            }

            if (c == '[')
            {
                int end = ClassEnd(pattern, j);
                if (end < 0)
                {
                    return -1;
                }

                j = end + 1;
                continue;
            }

            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return j;
                }
            }

            j++;
        }

        return -1;
    }

    /// <summary>
    /// Reads a counted quantifier at <paramref name="start"/>, a brace: <c>{n}</c>, <c>{n,}</c> or <c>{n,m}</c>. Returns the index
    /// after the closing brace and sets <paramref name="minimum"/>, or returns -1 when the brace does not form one. Counts with
    /// more than nine digits are refused, so the value fits an int.
    /// </summary>
    private static int QuantifierEnd(string pattern, int start, out int minimum)
    {
        minimum = 0;
        int j = start + 1;
        int digits = ReadDigits(pattern, ref j, out int first);
        if (digits == 0)
        {
            return -1;
        }

        minimum = first;
        if (j < pattern.Length && pattern[j] == '}')
        {
            return j + 1;
        }

        if (j >= pattern.Length || pattern[j] != ',')
        {
            return -1;
        }

        j++;
        ReadDigits(pattern, ref j, out _);
        return j < pattern.Length && pattern[j] == '}' ? j + 1 : -1;
    }

    /// <summary>Reads the decimal digits at <paramref name="index"/>, moving it past them. Returns the count, or 0 when they exceed nine.</summary>
    private static int ReadDigits(string pattern, ref int index, out int value)
    {
        value = 0;
        int begin = index;
        while (index < pattern.Length && pattern[index] >= '0' && pattern[index] <= '9')
        {
            value = (value * 10) + (pattern[index] - '0');
            index++;
        }

        int count = index - begin;
        if (count > 9)
        {
            value = 0;
            return 0;
        }

        return count;
    }

    /// <summary>True for an ASCII hexadecimal digit.</summary>
    private static bool IsHex(char c)
    {
        return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    }
}
