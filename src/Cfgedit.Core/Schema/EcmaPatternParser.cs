using System.Text;

namespace Cfgedit.Core.Schema;

/// <summary>
/// A pattern that is not a valid ECMA-262 regular expression with the <c>u</c> flag, which is the only flag JSON Schema uses. The message says
/// what is wrong and where, as an offset in UTF-16 units into the pattern text.
/// </summary>
internal sealed class EcmaRegexException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="offset">The UTF-16 offset into the pattern where the problem is.</param>
    public EcmaRegexException(string reason, int offset) : base($"{reason} at offset {offset}")
    {
        Offset = offset;
    }

    /// <summary>The UTF-16 offset into the pattern where the problem is.</summary>
    public int Offset { get; }
}

/// <summary>
/// A valid ECMA-262 pattern that cfgedit cannot translate to .NET: a Script or binary Unicode property, a group name with non-ASCII
/// letters, a quantifier bound above what .NET counts, or nesting deeper than the translator follows. The keyword is skipped and a
/// schema warning says why.
/// </summary>
internal sealed class EcmaUntranslatableException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="reason">What cannot be translated.</param>
    public EcmaUntranslatableException(string reason) : base(reason)
    {
    }
}

/// <summary>The parsed form of a pattern: its tree and the number of capturing groups.</summary>
internal sealed record EcmaPattern(EcmaNode Root, int GroupCount);

/// <summary>A node of a parsed ECMA-262 pattern.</summary>
internal abstract record EcmaNode;

/// <summary>A single code point, a class, a class escape, <c>.</c>: the members of a set.</summary>
internal sealed record CharSetNode(CodePointSet Set) : EcmaNode;

/// <summary>Items in order, one after another.</summary>
internal sealed record SequenceNode(IReadOnlyList<EcmaNode> Items) : EcmaNode;

/// <summary>Alternatives separated by <c>|</c>.</summary>
internal sealed record AlternationNode(IReadOnlyList<EcmaNode> Branches) : EcmaNode;

/// <summary>A group: capturing when <see cref="Index"/> is positive (its number, counted from 1 by the position of its open parenthesis), else <c>(?:…)</c>.</summary>
internal sealed record GroupNode(int Index, EcmaNode Body) : EcmaNode;

/// <summary>A quantified term. <see cref="Max"/> is null when unbounded.</summary>
internal sealed record RepeatNode(EcmaNode Body, int Min, int? Max, bool Greedy) : EcmaNode;

/// <summary>The kinds of zero-width assertion.</summary>
internal enum AssertionKind
{
    /// <summary><c>^</c>: the start of the input (no multiline flag in JSON Schema).</summary>
    LineStart,

    /// <summary><c>$</c>: the end of the input (no multiline flag in JSON Schema).</summary>
    LineEnd,

    /// <summary><c>\b</c>, with ECMA-262's word characters.</summary>
    WordBoundary,

    /// <summary><c>\B</c>.</summary>
    NotWordBoundary,

    /// <summary><c>(?=…)</c>.</summary>
    Ahead,

    /// <summary><c>(?!…)</c>.</summary>
    NotAhead,

    /// <summary><c>(?&lt;=…)</c>.</summary>
    Behind,

    /// <summary><c>(?&lt;!…)</c>.</summary>
    NotBehind,
}

/// <summary>A zero-width assertion. <see cref="Body"/> is set for the lookaround kinds.</summary>
internal sealed record AssertionNode(AssertionKind Kind, EcmaNode? Body) : EcmaNode;

/// <summary>
/// A back-reference, by name or by number. The index is set once the whole pattern is parsed, because a reference may name a group that
/// comes later.
/// </summary>
internal sealed record BackreferenceNode : EcmaNode
{
    /// <summary>Creates the reference.</summary>
    public BackreferenceNode(string? name, int number, int offset)
    {
        Name = name;
        Number = number;
        Offset = offset;
    }

    /// <summary>The group name, for <c>\k&lt;name&gt;</c>; null for a numbered reference.</summary>
    public string? Name { get; }

    /// <summary>The group number, for <c>\N</c>.</summary>
    public int Number { get; }

    /// <summary>The offset of the reference in the pattern, for errors found after parsing.</summary>
    public int Offset { get; }

    /// <summary>The number of the group referred to. Set after parsing.</summary>
    public int Index { get; set; }
}

/// <summary>
/// Parses an ECMA-262 pattern with the <c>u</c> flag (the grammar of "Patterns" in ECMA-262, without Annex B). Anything that the <c>u</c>
/// grammar rejects is an <see cref="EcmaRegexException"/>; anything valid that the translator cannot express is an
/// <see cref="EcmaUntranslatableException"/>. Groups are numbered by their open parenthesis, as ECMA-262 does.
/// </summary>
internal sealed class EcmaPatternParser
{
    // Nesting deeper than this is not translated, so the recursive parser and .NET both stay well inside their stacks.
    private const int MaxNesting = 500;

    // A quantifier bound above this is not translated: .NET counts with int.
    private const long MaxQuantifier = int.MaxValue - 1;

    private readonly string _pattern;
    private readonly int[] _codePoints;
    private readonly int[] _offsets;
    private readonly Dictionary<string, int> _names = new(StringComparer.Ordinal);
    private readonly List<BackreferenceNode> _backreferences = [];
    private int _position;
    private int _groups;
    private int _nesting;

    private EcmaPatternParser(string pattern)
    {
        _pattern = pattern;
        var codePoints = new List<int>(pattern.Length);
        var offsets = new List<int>(pattern.Length + 1);
        for (int index = 0; index < pattern.Length;)
        {
            offsets.Add(index);
            if (char.IsHighSurrogate(pattern[index]) && index + 1 < pattern.Length && char.IsLowSurrogate(pattern[index + 1]))
            {
                codePoints.Add(char.ConvertToUtf32(pattern[index], pattern[index + 1]));
                index += 2;
            }
            else
            {
                codePoints.Add(pattern[index]);
                index++;
            }
        }

        offsets.Add(pattern.Length);
        _codePoints = codePoints.ToArray();
        _offsets = offsets.ToArray();
    }

    /// <summary>Parses the pattern.</summary>
    /// <exception cref="EcmaRegexException">The pattern is not a valid ECMA-262 regular expression with the <c>u</c> flag.</exception>
    /// <exception cref="EcmaUntranslatableException">The pattern is valid but cannot be translated to .NET.</exception>
    public static EcmaPattern Parse(string pattern)
    {
        var parser = new EcmaPatternParser(pattern);
        EcmaNode root = parser.ParseDisjunction();
        if (!parser.AtEnd)
        {
            throw parser.Syntax("unmatched ')'");
        }

        parser.ResolveBackreferences();
        return new EcmaPattern(root, parser._groups);
    }

    private bool AtEnd => _position >= _codePoints.Length;

    private int Current => AtEnd ? -1 : _codePoints[_position];

    private int Ahead(int distance) => _position + distance < _codePoints.Length ? _codePoints[_position + distance] : -1;

    private EcmaRegexException Syntax(string reason) => new(reason, _offsets[Math.Min(_position, _codePoints.Length)]);

    private EcmaRegexException SyntaxAt(string reason, int offset) => new(reason, offset);

    private static EcmaUntranslatableException Unsupported(string reason) => new(reason);

    private static bool IsDigit(int c) => c is >= '0' and <= '9';

    private static bool IsAsciiLetter(int c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    private static bool IsHex(int c) => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static int HexValue(int c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    // Disjunction :: Alternative ( '|' Alternative )*
    private EcmaNode ParseDisjunction()
    {
        var branches = new List<EcmaNode> { ParseAlternative() };
        while (Current == '|')
        {
            _position++;
            branches.Add(ParseAlternative());
        }

        return branches.Count == 1 ? branches[0] : new AlternationNode(branches);
    }

    // Alternative :: Term*, up to '|', ')' or the end.
    private EcmaNode ParseAlternative()
    {
        var items = new List<EcmaNode>();
        while (!AtEnd && Current != '|' && Current != ')')
        {
            items.Add(ParseTerm());
        }

        return items.Count == 1 ? items[0] : new SequenceNode(items);
    }

    // Term :: Assertion | Atom Quantifier?. An assertion cannot be quantified in the u grammar, not even a lookahead.
    private EcmaNode ParseTerm()
    {
        int c = Current;
        switch (c)
        {
            case '^':
                _position++;
                return NotQuantifiable(new AssertionNode(AssertionKind.LineStart, null));
            case '$':
                _position++;
                return NotQuantifiable(new AssertionNode(AssertionKind.LineEnd, null));
            case '\\' when Ahead(1) is 'b' or 'B':
            {
                AssertionKind kind = Ahead(1) == 'b' ? AssertionKind.WordBoundary : AssertionKind.NotWordBoundary;
                _position += 2;
                return NotQuantifiable(new AssertionNode(kind, null));
            }
            case '(' when Ahead(1) == '?':
                return ParseGroupWithPrefix();
            case '(':
            {
                _position++;
                int index = ++_groups;
                EcmaNode body = ParseGroupBody();
                return Quantified(new GroupNode(index, body));
            }
            case '.':
                _position++;
                return Quantified(new CharSetNode(AnyCharacterButLineTerminators));
            case '[':
                _position++;
                return Quantified(new CharSetNode(ParseClass()));
            case '\\':
                _position++;
                return Quantified(ParseAtomEscape());
            case '*' or '+' or '?':
                throw Syntax("nothing to repeat");
            case '{':
                throw Syntax("lone quantifier brackets");
            case '}' or ']':
                throw Syntax("lone bracket");
            default:
                _position++;
                return Quantified(new CharSetNode(CodePointSet.Single(c)));
        }
    }

    // The groups that start with "(?": lookarounds, non-capturing and named groups.
    private EcmaNode ParseGroupWithPrefix()
    {
        int kind = Ahead(2);
        if (kind is '=' or '!')
        {
            _position += 3;
            EcmaNode body = ParseGroupBody();
            return NotQuantifiable(new AssertionNode(kind == '=' ? AssertionKind.Ahead : AssertionKind.NotAhead, body));
        }

        if (kind == '<' && Ahead(3) is '=' or '!')
        {
            bool negative = Ahead(3) == '!';
            _position += 4;
            EcmaNode body = ParseGroupBody();
            return NotQuantifiable(new AssertionNode(negative ? AssertionKind.NotBehind : AssertionKind.Behind, body));
        }

        if (kind == '<')
        {
            int nameOffset = _offsets[_position];
            _position += 3;
            string name = ParseGroupName();
            if (_names.ContainsKey(name))
            {
                throw SyntaxAt($"duplicate group name '{name}'", nameOffset);
            }

            int index = ++_groups;
            _names.Add(name, index);
            EcmaNode body = ParseGroupBody();
            return Quantified(new GroupNode(index, body));
        }

        if (kind == ':')
        {
            _position += 3;
            EcmaNode body = ParseGroupBody();
            return Quantified(new GroupNode(-1, body));
        }

        throw Syntax("invalid group");
    }

    // The body of a group, after its open parenthesis, through its close parenthesis.
    private EcmaNode ParseGroupBody()
    {
        if (++_nesting > MaxNesting)
        {
            throw Unsupported($"the pattern is nested more than {MaxNesting} groups deep");
        }

        EcmaNode body = ParseDisjunction();
        if (Current != ')')
        {
            throw Syntax("unterminated group");
        }

        _position++;
        _nesting--;
        return body;
    }

    // A group name up to its '>'. ECMA-262 allows any identifier; names with non-ASCII letters or escapes are not translated.
    private string ParseGroupName()
    {
        var name = new StringBuilder();
        while (!AtEnd && Current != '>')
        {
            int c = Current;
            if (c == '\\')
            {
                throw Unsupported("an escape in a group name is not translated");
            }

            if (c > 0x7F)
            {
                throw Unsupported("a group name with non-ASCII letters is not translated");
            }

            bool valid = IsAsciiLetter(c) || c == '_' || c == '$' || (name.Length > 0 && IsDigit(c));
            if (!valid)
            {
                throw Syntax("invalid group name");
            }

            name.Append((char)c);
            _position++;
        }

        if (AtEnd || name.Length == 0)
        {
            throw Syntax("invalid group name");
        }

        _position++;
        return name.ToString();
    }

    // Quantifier :: ( '*' | '+' | '?' | '{' n ( ',' m? )? '}' ) '?'?
    private EcmaNode Quantified(EcmaNode body)
    {
        if (!TryReadQuantifier(out int min, out int? max, out bool greedy))
        {
            return body;
        }

        return new RepeatNode(body, min, max, greedy);
    }

    private EcmaNode NotQuantifiable(EcmaNode assertion)
    {
        if (Current is '*' or '+' or '?' or '{')
        {
            throw Syntax("an assertion cannot be quantified");
        }

        return assertion;
    }

    private bool TryReadQuantifier(out int min, out int? max, out bool greedy)
    {
        min = 0;
        max = null;
        greedy = true;
        switch (Current)
        {
            case '*':
                _position++;
                break;
            case '+':
                _position++;
                min = 1;
                break;
            case '?':
                _position++;
                max = 1;
                break;
            case '{':
            {
                _position++;
                long low = ReadNumber();
                long? high = low;
                if (Current == ',')
                {
                    _position++;
                    high = IsDigit(Current) ? ReadNumber() : null;
                }

                if (Current != '}')
                {
                    throw Syntax("incomplete quantifier");
                }

                _position++;
                if (high is { } upper && upper < low)
                {
                    throw Syntax("numbers out of order in quantifier");
                }

                if (low > MaxQuantifier || high > MaxQuantifier)
                {
                    throw Unsupported($"a quantifier bound above {MaxQuantifier} is not translated");
                }

                min = (int)low;
                max = (int?)high;
                break;
            }
            default:
                return false;
        }

        if (Current == '?')
        {
            _position++;
            greedy = false;
        }

        return true;
    }

    // Reads the digits at the position, clamped so the value cannot overflow. The caller decides whether it is in range.
    private long ReadNumber()
    {
        if (!IsDigit(Current))
        {
            throw Syntax("incomplete quantifier");
        }

        long value = 0;
        while (IsDigit(Current))
        {
            value = Math.Min(value * 10 + (Current - '0'), 1L << 40);
            _position++;
        }

        return value;
    }

    // The escape after '\' outside a class: a class escape, a back-reference, or a character escape.
    private EcmaNode ParseAtomEscape()
    {
        if (AtEnd)
        {
            throw Syntax("\\ at end of pattern");
        }

        int c = Current;
        switch (c)
        {
            case 'k':
            {
                int offset = _offsets[_position - 1];
                _position++;
                if (Current != '<')
                {
                    throw Syntax("invalid named reference");
                }

                _position++;
                string name = ParseGroupName();
                var reference = new BackreferenceNode(name, 0, offset);
                _backreferences.Add(reference);
                return reference;
            }
            case >= '1' and <= '9':
            {
                int offset = _offsets[_position - 1];
                long number = ReadNumber();
                var reference = new BackreferenceNode(null, (int)Math.Min(number, int.MaxValue), offset);
                _backreferences.Add(reference);
                return reference;
            }
        }

        if (IsClassEscape(c))
        {
            return new CharSetNode(ClassEscapeSet(c));
        }

        return new CharSetNode(CodePointSet.Single(ParseCharacterEscape(inClass: false)));
    }

    // \d \D \s \S \w \W \p{…} \P{…}: the class escapes, outside and inside classes alike.
    private static bool IsClassEscape(int c) => c is 'd' or 'D' or 's' or 'S' or 'w' or 'W' or 'p' or 'P';

    // Reads the class escape whose letter is at the position's predecessor, returning its set. \p and \P read their {…} here.
    private CodePointSet ClassEscapeSet(int letter)
    {
        _position++;
        switch (letter)
        {
            case 'd':
                return Digits;
            case 'D':
                return Digits.Complement();
            case 's':
                return WhiteSpace;
            case 'S':
                return WhiteSpace.Complement();
            case 'w':
                return WordCharacters;
            case 'W':
                return WordCharacters.Complement();
            default:
                return ParsePropertyEscape(negated: letter == 'P');
        }
    }

    // The {name} after \p or \P, with the position after the letter.
    private CodePointSet ParsePropertyEscape(bool negated)
    {
        int start = _position;
        if (Current != '{')
        {
            throw Syntax("\\p and \\P must be followed by {name}");
        }

        _position++;
        var body = new StringBuilder();
        while (!AtEnd && Current != '}')
        {
            if (Current > 0x7F)
            {
                throw Syntax("unknown property name");
            }

            body.Append((char)Current);
            _position++;
        }

        if (AtEnd)
        {
            throw SyntaxAt("unterminated property name", _offsets[start]);
        }

        _position++;
        EcmaProperties.Resolution? resolution = EcmaProperties.Resolve(body.ToString());
        if (resolution is null)
        {
            throw SyntaxAt($"unknown property name '{body}'", _offsets[start]);
        }

        if (resolution.Value.Set is null)
        {
            throw Unsupported($"\\p{{{body}}} cannot be translated: {resolution.Value.Unsupported}");
        }

        CodePointSet set = resolution.Value.Set;
        return negated ? set.Complement() : set;
    }

    // A character escape after its backslash (the position is at its letter). Inside a class '-' is also an escape.
    private int ParseCharacterEscape(bool inClass)
    {
        int c = Current;
        switch (c)
        {
            case 'f':
                _position++;
                return 0x0C;
            case 'n':
                _position++;
                return 0x0A;
            case 'r':
                _position++;
                return 0x0D;
            case 't':
                _position++;
                return 0x09;
            case 'v':
                _position++;
                return 0x0B;
            case 'c' when IsAsciiLetter(Ahead(1)):
            {
                int letter = Ahead(1);
                _position += 2;
                return letter & 0x1F;
            }
            case 'c':
                throw Syntax("\\c must be followed by an ASCII letter");
            case '0':
                if (IsDigit(Ahead(1)))
                {
                    throw Syntax("\\0 cannot be followed by a digit");
                }

                _position++;
                return 0;
            case 'x':
                if (!IsHex(Ahead(1)) || !IsHex(Ahead(2)))
                {
                    throw Syntax("\\x must be followed by two hex digits");
                }

                _position += 3;
                return HexValue(Ahead(-2)) * 16 + HexValue(Ahead(-1));
            case 'u':
                _position++;
                return ParseUnicodeEscape();
            case '-' when inClass:
                _position++;
                return '-';
        }

        if (c is '^' or '$' or '\\' or '.' or '*' or '+' or '?' or '(' or ')' or '[' or ']' or '{' or '}' or '|' or '/')
        {
            _position++;
            return c;
        }

        throw Syntax("invalid escape");
    }

    // The part after \u: four hex digits (a surrogate pair written as two escapes is one code point) or {hex digits}.
    private int ParseUnicodeEscape()
    {
        if (Current == '{')
        {
            _position++;
            long value = 0;
            int digits = 0;
            while (IsHex(Current))
            {
                value = value * 16 + HexValue(Current);
                if (value > CodePointSet.MaxCodePoint)
                {
                    throw Syntax("code point above 10FFFF");
                }

                digits++;
                _position++;
            }

            if (digits == 0 || Current != '}')
            {
                throw Syntax("invalid \\u{…} escape");
            }

            _position++;
            return (int)value;
        }

        int high = ReadFourHex();
        if (high is >= 0xD800 and <= 0xDBFF && Current == '\\' && Ahead(1) == 'u' && IsFourHexAt(2))
        {
            int saved = _position;
            _position += 2;
            int low = ReadFourHex();
            if (low is >= 0xDC00 and <= 0xDFFF)
            {
                return 0x10000 + ((high - 0xD800) << 10) + (low - 0xDC00);
            }

            _position = saved;
        }

        return high;
    }

    private bool IsFourHexAt(int distance) =>
        IsHex(Ahead(distance)) && IsHex(Ahead(distance + 1)) && IsHex(Ahead(distance + 2)) && IsHex(Ahead(distance + 3));

    private int ReadFourHex()
    {
        if (!IsFourHexAt(0))
        {
            throw Syntax("invalid \\u escape");
        }

        int value = 0;
        for (int index = 0; index < 4; index++)
        {
            value = value * 16 + HexValue(Current);
            _position++;
        }

        return value;
    }

    // A class after its '[': ClassRanges with an optional leading '^', through its ']'.
    private CodePointSet ParseClass()
    {
        bool negated = false;
        if (Current == '^')
        {
            negated = true;
            _position++;
        }

        var ranges = new List<(int Lo, int Hi)>();
        while (true)
        {
            if (AtEnd)
            {
                throw Syntax("unterminated character class");
            }

            if (Current == ']')
            {
                _position++;
                break;
            }

            (int code, CodePointSet? set) first = ParseClassAtom();
            if (Current == '-' && Ahead(1) is not (-1 or ']'))
            {
                _position++;
                (int code, CodePointSet? set) second = ParseClassAtom();
                if (first.set is not null || second.set is not null)
                {
                    throw Syntax("a class escape cannot be an end of a range");
                }

                if (first.code > second.code)
                {
                    throw Syntax("range out of order in character class");
                }

                ranges.Add((first.code, second.code));
            }
            else if (first.set is not null)
            {
                ranges.AddRange(first.set.Ranges);
            }
            else
            {
                ranges.Add((first.code, first.code));
            }
        }

        CodePointSet set2 = CodePointSet.FromRanges(ranges);
        return negated ? set2.Complement() : set2;
    }

    // One ClassAtom: a code point, or a class escape's set (then the code is unused).
    private (int Code, CodePointSet? Set) ParseClassAtom()
    {
        if (Current != '\\')
        {
            int literal = Current;
            _position++;
            return (literal, null);
        }

        _position++;
        if (AtEnd)
        {
            throw Syntax("\\ at end of pattern");
        }

        int c = Current;
        if (c == 'b')
        {
            _position++;
            return (0x08, null);
        }

        if (IsClassEscape(c))
        {
            return (0, ClassEscapeSet(c));
        }

        return (ParseCharacterEscape(inClass: true), null);
    }

    private void ResolveBackreferences()
    {
        foreach (BackreferenceNode reference in _backreferences)
        {
            if (reference.Name is not null)
            {
                if (!_names.TryGetValue(reference.Name, out int index))
                {
                    throw SyntaxAt($"no group is named '{reference.Name}'", reference.Offset);
                }

                reference.Index = index;
                continue;
            }

            if (reference.Number > _groups)
            {
                throw SyntaxAt("backreference to a group that does not exist", reference.Offset);
            }

            reference.Index = reference.Number;
        }
    }

    // The sets of the class escapes. \s is ECMA-262's WhiteSpace and LineTerminator: the tab, vertical tab, form feed, space, no-break
    // space, zero-width no-break space, every Space_Separator (Zs), and the line terminators.
    private static readonly CodePointSet Digits = CodePointSet.Range('0', '9');

    private static readonly CodePointSet WordCharacters = CodePointSet.FromRanges([('0', '9'), ('A', 'Z'), ('_', '_'), ('a', 'z')]);

    private static readonly CodePointSet WhiteSpace = EcmaProperties.Resolve("Zs")!.Value.Set!
        .Union(CodePointSet.FromRanges([(0x09, 0x0D), (0xFEFF, 0xFEFF), (0x2028, 0x2029)]));

    // The '.' of ECMA-262: every code point except the line terminators.
    private static readonly CodePointSet AnyCharacterButLineTerminators =
        CodePointSet.FromRanges([(0x0A, 0x0A), (0x0D, 0x0D), (0x2028, 0x2029)]).Complement();
}
