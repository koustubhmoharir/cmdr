using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cfgedit.Core.Schema;

/// <summary>
/// An ECMA-262 pattern (with the <c>u</c> flag, which JSON Schema uses) that runs on .NET's <see cref="Regex"/>. The pattern is parsed by
/// <see cref="EcmaPatternParser"/>, which rejects what ECMA-262 rejects, and written out as a .NET pattern that means the same. The .NET
/// pattern is built with <see cref="RegexOptions.CultureInvariant"/> only, never <see cref="RegexOptions.ECMAScript"/>, which does not
/// give the <c>u</c> semantics.
/// <para>What the translation does, and why:</para>
/// <list type="bullet">
/// <item><b>Code points.</b> Every class, escape and <c>.</c> is a set of code points (<see cref="CodePointSet"/>). A surrogate pair is one
/// member, so a class or <c>.</c> consumes a whole pair, and <c>🐲</c> or a literal astral character is one atom that a quantifier
/// repeats as a unit. A set that holds astral code points is written as alternatives of surrogate pairs, guarded by a lookahead for a high
/// surrogate, and a lone surrogate is matched only where it is not part of a pair.</item>
/// <item><b>Dot.</b> <c>.</c> is every code point except <c>\n</c>, <c>\r</c>, U+2028 and U+2029, the ECMA-262 line terminators.</item>
/// <item><b>Anchors.</b> <c>^</c> is <c>\A</c> and <c>$</c> is <c>\z</c>: without the multiline flag both match only at the input's ends, where
/// .NET's <c>$</c> also matches before a final newline. <c>"abc\n"</c> does not match <c>^abc$</c>.</item>
/// <item><b>Word and digit classes.</b> <c>\d</c> is <c>0-9</c>, <c>\w</c> is <c>0-9A-Z_a-z</c> and <c>\s</c> is ECMA-262's WhiteSpace and
/// LineTerminator: .NET's own classes are Unicode-wide. <c>\b</c> and <c>\B</c> use the ECMA word characters, and the negated classes and
/// the classes inside brackets are exact set complements, so no .NET subtraction is needed.</item>
/// <item><b>Properties.</b> <c>\p{…}</c> General_Category names come from .NET's Unicode data (<see cref="EcmaProperties"/>). Script and binary
/// properties are untranslatable (<see cref="EcmaUntranslatableException"/>).</item>
/// <item><b>Escapes.</b> ECMA-262's <c>u</c> grammar is used as written. <c>\a</c>, <c>\Z</c>, <c>\A</c>, <c>\G</c>, <c>\-</c> outside a class,
/// <c>\cX</c> with a non-letter, <c>\0</c> before a digit, octal escapes and a lone <c>{</c>, <c>}</c>, <c>]</c> are syntax errors.
/// <c>\cC</c> is U+0003. <c>\t</c> is a tab, not the two characters.</item>
/// <item><b>Groups.</b> Named groups are written as plain groups and <c>\k&lt;name&gt;</c> as the number of the group, so .NET's numbering
/// (named groups last) does not change which group a reference names. A reference to a group that has not matched yet matches the empty
/// string, as ECMA-262 says; .NET would fail it, so it is written as <c>(?(N)\N|)</c>.</item>
/// <item><b>Inline options.</b> <c>(?i)</c>, <c>(?#…)</c>, <c>(?&gt;…)</c>, conditionals, and the .NET-only escapes are syntax errors.
/// JSON Schema has no inline flags.</item>
/// </list>
/// A match that runs longer than <see cref="MatchTimeoutMilliseconds"/> counts as no match.
/// </summary>
internal sealed class EcmaRegex
{
    /// <summary>The longest one match may run, in milliseconds.</summary>
    public const int MatchTimeoutMilliseconds = 100;

    // Compiled patterns, so one pattern used by many schema places is compiled once. Cleared when it grows past the limit.
    private const int CacheLimit = 512;
    private static readonly ConcurrentDictionary<string, EcmaRegex> Cache = new(StringComparer.Ordinal);

    private readonly Regex _regex;

    /// <summary>The .NET pattern the ECMA-262 pattern was translated to.</summary>
    public string Translation { get; }

    private EcmaRegex(Regex regex, string translation)
    {
        _regex = regex;
        Translation = translation;
    }

    /// <summary>
    /// Compiles the pattern. The result is cached, so a pattern is compiled once.
    /// </summary>
    /// <exception cref="EcmaRegexException">The pattern is not a valid ECMA-262 regular expression with the <c>u</c> flag.</exception>
    /// <exception cref="EcmaUntranslatableException">The pattern is valid ECMA-262 that cannot be translated to .NET.</exception>
    public static EcmaRegex Create(string pattern)
    {
        if (Cache.TryGetValue(pattern, out EcmaRegex? cached))
        {
            return cached;
        }

        EcmaPattern parsed = EcmaPatternParser.Parse(pattern);
        var translation = new StringBuilder(pattern.Length * 2);
        Emit(parsed.Root, translation);
        string text = translation.ToString();

        Regex regex;
        try
        {
            regex = new Regex(text, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(MatchTimeoutMilliseconds));
        }
        catch (ArgumentException ex)
        {
            throw new EcmaUntranslatableException("the translation is not accepted by .NET: " + ex.Message);
        }

        var result = new EcmaRegex(regex, text);
        if (Cache.Count >= CacheLimit)
        {
            Cache.Clear();
        }

        Cache.TryAdd(pattern, result);
        return result;
    }

    /// <summary>
    /// True when the pattern is valid ECMA-262 syntax with the <c>u</c> flag. A valid pattern that cannot be translated counts as valid: the
    /// check is about syntax.
    /// </summary>
    public static bool IsValidSyntax(string pattern)
    {
        try
        {
            EcmaPatternParser.Parse(pattern);
            return true;
        }
        catch (EcmaRegexException)
        {
            return false;
        }
        catch (EcmaUntranslatableException)
        {
            return true;
        }
    }

    /// <summary>True when the pattern matches somewhere in the input. A match that runs out of time is false.</summary>
    public bool IsMatch(string input)
    {
        try
        {
            return _regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    // Writes one node of the parsed pattern as .NET pattern text.
    private static void Emit(EcmaNode node, StringBuilder text)
    {
        switch (node)
        {
            case CharSetNode set:
                EmitSet(set.Set, text);
                break;
            case SequenceNode sequence:
                foreach (EcmaNode item in sequence.Items)
                {
                    Emit(item, text);
                }

                break;
            case AlternationNode alternation:
                text.Append("(?:");
                for (int index = 0; index < alternation.Branches.Count; index++)
                {
                    if (index > 0)
                    {
                        text.Append('|');
                    }

                    Emit(alternation.Branches[index], text);
                }

                text.Append(')');
                break;
            case GroupNode group:
                text.Append(group.Index > 0 ? "(" : "(?:");
                Emit(group.Body, text);
                text.Append(')');
                break;
            case RepeatNode repeat:
                text.Append("(?:");
                Emit(repeat.Body, text);
                text.Append(')');
                AppendQuantifier(repeat, text);
                break;
            case AssertionNode assertion:
                EmitAssertion(assertion, text);
                break;
            case BackreferenceNode reference:
                // A reference to a group that has not captured matches the empty string in ECMA-262, and fails in .NET.
                text.Append("(?(").Append(reference.Index.ToString(CultureInfo.InvariantCulture)).Append(")\\")
                    .Append(reference.Index.ToString(CultureInfo.InvariantCulture)).Append("|)");
                break;
            default:
                throw new InvalidOperationException("unknown pattern node " + node.GetType().Name);
        }
    }

    private static void EmitAssertion(AssertionNode assertion, StringBuilder text)
    {
        switch (assertion.Kind)
        {
            case AssertionKind.LineStart:
                text.Append("\\A");
                break;
            case AssertionKind.LineEnd:
                text.Append("\\z");
                break;
            case AssertionKind.WordBoundary:
                text.Append("(?:(?<=").Append(WordClass).Append(")(?!").Append(WordClass).Append(")|(?<!")
                    .Append(WordClass).Append(")(?=").Append(WordClass).Append("))");
                break;
            case AssertionKind.NotWordBoundary:
                text.Append("(?:(?<=").Append(WordClass).Append(")(?=").Append(WordClass).Append(")|(?<!")
                    .Append(WordClass).Append(")(?!").Append(WordClass).Append("))");
                break;
            case AssertionKind.Ahead:
            case AssertionKind.NotAhead:
            case AssertionKind.Behind:
            case AssertionKind.NotBehind:
                text.Append(assertion.Kind switch
                {
                    AssertionKind.Ahead => "(?=",
                    AssertionKind.NotAhead => "(?!",
                    AssertionKind.Behind => "(?<=",
                    _ => "(?<!",
                });
                Emit(assertion.Body!, text);
                text.Append(')');
                break;
            default:
                throw new InvalidOperationException("unknown assertion " + assertion.Kind);
        }
    }

    private const string WordClass = "[0-9A-Z_a-z]";

    private static void AppendQuantifier(RepeatNode repeat, StringBuilder text)
    {
        if (repeat.Min == 0 && repeat.Max is null)
        {
            text.Append('*');
        }
        else if (repeat.Min == 1 && repeat.Max is null)
        {
            text.Append('+');
        }
        else if (repeat.Min == 0 && repeat.Max == 1)
        {
            text.Append('?');
        }
        else if (repeat.Max is null)
        {
            text.Append('{').Append(repeat.Min.ToString(CultureInfo.InvariantCulture)).Append(",}");
        }
        else if (repeat.Max == repeat.Min)
        {
            text.Append('{').Append(repeat.Min.ToString(CultureInfo.InvariantCulture)).Append('}');
        }
        else
        {
            text.Append('{').Append(repeat.Min.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(repeat.Max.Value.ToString(CultureInfo.InvariantCulture)).Append('}');
        }

        if (!repeat.Greedy)
        {
            text.Append('?');
        }
    }

    // Writes a set of code points. An empty set matches nothing. A set without astral or surrogate code points is one class. Otherwise its
    // parts are alternatives: the BMP class, the surrogate pairs of the astral ranges, and the lone surrogates that are not part of a pair.
    private static void EmitSet(CodePointSet set, StringBuilder text)
    {
        if (set.IsEmpty)
        {
            text.Append("(?!)");
            return;
        }

        CodePointSet bmp = set.Clip(0, 0xD7FF).Union(set.Clip(0xE000, 0xFFFF));
        CodePointSet highs = set.Clip(0xD800, 0xDBFF);
        CodePointSet lows = set.Clip(0xDC00, 0xDFFF);
        CodePointSet astral = set.Clip(0x10000, CodePointSet.MaxCodePoint);

        var alternatives = new List<string>();
        if (!bmp.IsEmpty)
        {
            alternatives.Add(ClassText(bmp));
        }

        if (!astral.IsEmpty)
        {
            var pairs = new List<string>();
            foreach ((int lo, int hi) in astral.Ranges)
            {
                pairs.AddRange(PairAlternatives(lo, hi));
            }

            // The lookahead makes a BMP character fail at once, without trying every pair.
            alternatives.Add("(?=[\\uD800-\\uDBFF])(?:" + string.Join('|', pairs) + ")");
        }

        if (!highs.IsEmpty)
        {
            alternatives.Add("(?:" + ClassText(highs) + "(?![\\uDC00-\\uDFFF]))");
        }

        if (!lows.IsEmpty)
        {
            alternatives.Add("(?:(?<![\\uD800-\\uDBFF])" + ClassText(lows) + ")");
        }

        if (alternatives.Count == 1)
        {
            text.Append(alternatives[0]);
            return;
        }

        text.Append("(?:").Append(string.Join('|', alternatives)).Append(')');
    }

    // A .NET class of the ranges, every bound written as a \u escape. Only BMP code points (and lone surrogates) are written this way.
    private static string ClassText(CodePointSet set)
    {
        var text = new StringBuilder("[");
        foreach ((int lo, int hi) in set.Ranges)
        {
            text.Append(Unit(lo));
            if (hi != lo)
            {
                text.Append('-').Append(Unit(hi));
            }
        }

        return text.Append(']').ToString();
    }

    // The surrogate-pair alternatives that match the astral code points lo to hi. A range that spans several high surrogates is three
    // alternatives: the first high surrogate with its low surrogates from lo, the whole middle, and the last high with its low up to hi.
    private static IEnumerable<string> PairAlternatives(int lo, int hi)
    {
        int first = lo - 0x10000;
        int last = hi - 0x10000;
        int highFirst = 0xD800 + (first >> 10);
        int lowFirst = 0xDC00 + (first & 0x3FF);
        int highLast = 0xD800 + (last >> 10);
        int lowLast = 0xDC00 + (last & 0x3FF);

        if (highFirst == highLast)
        {
            yield return Unit(highFirst) + "[" + Unit(lowFirst) + "-" + Unit(lowLast) + "]";
            yield break;
        }

        yield return Unit(highFirst) + "[" + Unit(lowFirst) + "-\\uDFFF]";
        if (highFirst + 1 <= highLast - 1)
        {
            yield return "[" + Unit(highFirst + 1) + "-" + Unit(highLast - 1) + "][\\uDC00-\\uDFFF]";
        }

        yield return Unit(highLast) + "[\\uDC00-" + Unit(lowLast) + "]";
    }

    private static string Unit(int value) => "\\u" + value.ToString("X4", CultureInfo.InvariantCulture);
}
