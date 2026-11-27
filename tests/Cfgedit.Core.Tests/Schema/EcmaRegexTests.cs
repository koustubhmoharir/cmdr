using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The ECMA-262 pattern translator, checked against what ECMA-262 says each pattern matches. Every expectation below comes from the
/// specification's rules (code points, ASCII classes, the ECMA line terminators and white space), not from running the translator.
/// The white space and line terminators that are not printable are built from their code points in a test, so no source line carries them.
/// </summary>
public sealed class EcmaRegexTests
{
    private static string Cp(int codePoint) => char.ConvertFromUtf32(codePoint);

    [Theory]
    // Anchors: no multiline flag, so ^ and $ are the ends of the input only. A trailing newline is not matched by $.
    [InlineData("^abc$", "abc", true)]
    [InlineData("^abc$", "abc\n", false)]
    [InlineData("^x", "\nx", false)]
    [InlineData("x$", "x\ny", false)]
    [InlineData("abc$", "xabc", true)]
    // Dot: every code point except the four line terminators. A surrogate pair is one code point.
    [InlineData("^.$", "a", true)]
    [InlineData("^.$", "\n", false)]
    [InlineData("^.$", "\r", false)]
    [InlineData("^.$", "\u0085", true)]
    [InlineData("^.$", "\U0001F600", true)]
    [InlineData("^..$", "\U0001F600", false)]
    [InlineData("^..$", "ab", true)]
    // Escapes: \t is a tab, \cC and \cc are U+0003, \0 is NUL, \x and \u escapes, \u{…} for code points above the BMP.
    [InlineData("^\\t$", "\t", true)]
    [InlineData("^\\t$", "t", false)]
    [InlineData("^\\cC$", "\u0003", true)]
    [InlineData("^\\cc$", "\u0003", true)]
    [InlineData("^\\0$", "\0", true)]
    [InlineData("^\\x41$", "A", true)]
    [InlineData("^\\u0041$", "A", true)]
    [InlineData("^\\u{41}$", "A", true)]
    [InlineData("^\\u{1F600}$", "\U0001F600", true)]
    [InlineData("^\\uD83D\\uDE00$", "\U0001F600", true)]
    [InlineData("^\\uD83D$", "\U0001F600", false)]
    [InlineData("^\\/$", "/", true)]
    [InlineData("^\\$\\.$", "$.", true)]
    // Astral literals and classes: the atom is a code point, and a quantifier repeats the pair.
    [InlineData("^\U0001F432*$", "", true)]
    [InlineData("^\U0001F432*$", "\U0001F432\U0001F432", true)]
    [InlineData("^\U0001F432*$", "\U0001F409", false)]
    [InlineData("^\U0001F432{2}$", "\U0001F432\U0001F432", true)]
    [InlineData("^[\U0001F600]$", "\U0001F600", true)]
    [InlineData("^[\\u{1F600}-\\u{1F64F}]$", "\U0001F642", true)]
    [InlineData("^[\\u{1F600}-\\u{1F64F}]$", "\U0001F5FF", false)]
    [InlineData("^[^a]$", "\U0001F600", true)]
    [InlineData("^[^a]{2}$", "\U0001F600", false)]
    [InlineData("^[^a]{2}$", "bc", true)]
    // Lone surrogates are code points of their own. They do not match part of a pair.
    [InlineData("^[\\uDC00]$", "\U0001F600", false)]
    // Digits and word characters are ASCII.
    [InlineData("^\\d$", "7", true)]
    [InlineData("^\\d$", "๗", false)]
    [InlineData("^\\d$", "߀", false)]
    [InlineData("^\\D$", "߀", true)]
    [InlineData("^\\w$", "_", true)]
    [InlineData("^\\w$", "é", false)]
    [InlineData("^\\W$", "é", true)]
    [InlineData("^[\\w-]$", "-", true)]
    [InlineData("^[\\W]$", "a", false)]
    // White space: ECMA-262's WhiteSpace and LineTerminator. U+0085 is not white space in ECMA-262.
    [InlineData("^\\s$", " ", true)]
    [InlineData("^\\s$", "\t", true)]
    [InlineData("^\\s$", "\u000B", true)]
    [InlineData("^\\s$", "\u000C", true)]
    [InlineData("^\\s$", " ", true)]
    [InlineData("^\\s$", "\u0085", false)]
    [InlineData("^\\s$", "–", false)]
    [InlineData("^\\S$", "\u0085", true)]
    [InlineData("^[\\s]$", "　", true)]
    // Word boundaries use ECMA-262's word characters: é is not a word character, so no boundary falls next to it.
    [InlineData("\\bfoo\\b", "a foo.", true)]
    [InlineData("\\bfoo\\b", "afoo", false)]
    [InlineData("^\\bé", "é", false)]
    [InlineData("a\\B", "ab", true)]
    [InlineData("a\\B", "a-", false)]
    // General_Category properties: long and short names, gc= and General_Category= forms, the lone aliases digit and punct.
    [InlineData("^\\p{Letter}cole$", "école", true)]
    [InlineData("^\\p{L}$", "中", true)]
    [InlineData("^\\p{Lu}$", "é", false)]
    [InlineData("^\\p{Lu}$", "É", true)]
    [InlineData("^\\p{gc=Lu}$", "É", true)]
    [InlineData("^\\p{General_Category=Lu}$", "a", false)]
    [InlineData("^\\p{Nd}$", "٣", true)]
    [InlineData("^\\p{digit}+$", "৪২", true)]
    [InlineData("^\\p{punct}$", "!", true)]
    [InlineData("^\\p{Lu}$", "\U0001F600", false)]
    [InlineData("^\\p{Cs}$", "\U0001F600", false)]
    [InlineData("^\\P{L}$", "1", true)]
    [InlineData("^\\P{Lu}$", "A", false)]
    [InlineData("^\\p{Any}$", "\U0001F600", true)]
    [InlineData("^\\p{ASCII}$", "é", false)]
    [InlineData("^\\p{Assigned}$", "a", true)]
    [InlineData("^\\p{Assigned}$", "͸", false)]
    // Classes: ranges, a leading or trailing dash, an empty class matches nothing, a negated empty class matches everything.
    [InlineData("^[a-c]+$", "abcba", true)]
    [InlineData("^[a-]$", "-", true)]
    [InlineData("^[-a]$", "-", true)]
    [InlineData("^[]$", "a", false)]
    [InlineData("^[^]$", "\n", true)]
    [InlineData("^[\\b]$", "\u0008", true)]
    [InlineData("^[\\-]$", "-", true)]
    // Grouping, alternation, quantifiers and assertions.
    [InlineData("^(?:a|b)+c$", "ababc", true)]
    [InlineData("^a{2,3}$", "aa", true)]
    [InlineData("^a{2,3}$", "a", false)]
    [InlineData("^a{2,}$", "aaaa", true)]
    [InlineData("^a+?$", "aa", true)]
    [InlineData("(a+?)b", "aab", true)]
    [InlineData("^(?=a)a$", "a", true)]
    [InlineData("^(?!a)", "a", false)]
    [InlineData("(?<=a)b", "ab", true)]
    [InlineData("(?<!a)b", "ab", false)]
    // Named groups and back-references. A reference to a group that has not matched matches the empty string.
    [InlineData("^(?<x>a)\\k<x>$", "aa", true)]
    [InlineData("^(?<x>a)\\k<x>$", "ab", false)]
    [InlineData("^(a)\\1$", "aa", true)]
    [InlineData("^(a)?\\1b$", "b", true)]
    [InlineData("^\\1(a)$", "a", true)]
    public void A_pattern_matches_what_ecma_262_says(string pattern, string input, bool expected)
    {
        Assert.Equal(expected, EcmaRegex.Create(pattern).IsMatch(input));
    }

    [Fact]
    public void A_lone_surrogate_is_a_code_point_of_its_own_and_is_not_part_of_a_pair()
    {
        // Built from char values: an InlineData argument cannot carry a lone surrogate.
        string lonelyHigh = ((char)0xD83D).ToString();
        string lonelyLow = ((char)0xDE00).ToString();

        Assert.True(EcmaRegex.Create("^\\uD83D$").IsMatch(lonelyHigh));
        Assert.True(EcmaRegex.Create("^[\\uDC00-\\uDFFF]$").IsMatch(lonelyLow));
        Assert.True(EcmaRegex.Create("^\\p{Cs}$").IsMatch(lonelyHigh));
        Assert.False(EcmaRegex.Create("^\\uD83D$").IsMatch(Cp(0x1F600)));
        Assert.False(EcmaRegex.Create("^[\\uDC00-\\uDFFF]$").IsMatch(Cp(0x1F600)));
    }

    [Fact]
    public void The_line_terminators_and_the_space_characters_are_classified_by_code_point()
    {
        // The dot excludes U+2028 and U+2029, the ECMA-262 line terminators. The space classes follow WhiteSpace and LineTerminator.
        Assert.False(EcmaRegex.Create("^.$").IsMatch(Cp(0x2028)));
        Assert.False(EcmaRegex.Create("^.$").IsMatch(Cp(0x2029)));
        Assert.True(EcmaRegex.Create("^\\s$").IsMatch(Cp(0x2028)));
        Assert.True(EcmaRegex.Create("^\\s$").IsMatch(Cp(0x2029)));
        Assert.True(EcmaRegex.Create("^\\s$").IsMatch(Cp(0xFEFF)));
        Assert.True(EcmaRegex.Create("^\\s$").IsMatch(Cp(0x2003)));
        Assert.False(EcmaRegex.Create("^\\s$").IsMatch(Cp(0x180E)));
        Assert.True(EcmaRegex.Create("^\\S$").IsMatch(Cp(0x180E)));
    }

    [Theory]
    // A class escape is not the end of a range, and a range is in order.
    [InlineData("[z-a]")]
    [InlineData("[\\d-z]")]
    [InlineData("[a-\\d]")]
    [InlineData("[")]
    [InlineData("[a")]
    [InlineData("(")]
    [InlineData(")")]
    [InlineData("a)")]
    [InlineData("*a")]
    [InlineData("a**")]
    [InlineData("a{")]
    [InlineData("a{2")]
    [InlineData("a{,2}")]
    [InlineData("a{2,1}")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("]")]
    [InlineData("\\")]
    [InlineData("\\a")]
    [InlineData("\\Z")]
    [InlineData("\\A")]
    [InlineData("\\G")]
    [InlineData("\\-")]
    [InlineData("\\c1")]
    [InlineData("\\c")]
    [InlineData("\\01")]
    [InlineData("\\8")]
    [InlineData("\\x4")]
    [InlineData("\\u12")]
    [InlineData("\\u{110000}")]
    [InlineData("\\k<x>")]
    [InlineData("(?<x>a)\\k<y>")]
    [InlineData("(?<x>a)(?<x>b)")]
    [InlineData("\\p{Foo}")]
    [InlineData("\\p")]
    [InlineData("\\p{Lu")]
    [InlineData("(?i)a")]
    [InlineData("(?#comment)a")]
    [InlineData("(?>a)")]
    [InlineData("(?(1)a|b)")]
    [InlineData("(?=a)*")]
    [InlineData("^*")]
    [InlineData("\\b+")]
    [InlineData("[\\B]")]
    public void A_pattern_that_ecma_262_rejects_is_a_syntax_error(string pattern)
    {
        Assert.Throws<EcmaRegexException>(() => EcmaRegex.Create(pattern));
        Assert.False(EcmaRegex.IsValidSyntax(pattern));
    }

    [Theory]
    [InlineData("\\p{Script=Greek}")]
    [InlineData("\\p{sc=Grek}")]
    [InlineData("\\p{Script_Extensions=Greek}")]
    [InlineData("\\p{scx=Grek}")]
    [InlineData("\\p{Alphabetic}")]
    [InlineData("\\p{Emoji}")]
    [InlineData("\\p{White_Space}")]
    [InlineData("(?<é>a)")]
    [InlineData("a{3000000000}")]
    public void A_valid_pattern_that_cannot_be_translated_is_untranslatable_and_still_valid_syntax(string pattern)
    {
        Assert.Throws<EcmaUntranslatableException>(() => EcmaRegex.Create(pattern));
        Assert.True(EcmaRegex.IsValidSyntax(pattern));
    }

    [Fact]
    public void A_syntax_error_reports_the_offset_of_the_problem()
    {
        EcmaRegexException unmatched = Assert.Throws<EcmaRegexException>(() => EcmaRegex.Create("a)"));
        Assert.Equal(1, unmatched.Offset);

        EcmaRegexException open = Assert.Throws<EcmaRegexException>(() => EcmaRegex.Create("("));
        Assert.Equal(1, open.Offset);
        Assert.Contains("unterminated group", open.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_offset_counts_utf16_units_so_an_astral_character_before_the_error_is_two_units()
    {
        // The pattern is one code point (two UTF-16 units) and then a lone ")".
        EcmaRegexException error = Assert.Throws<EcmaRegexException>(() => EcmaRegex.Create("\U0001F600)"));

        Assert.Equal(2, error.Offset);
    }

    [Fact]
    public void A_pattern_is_compiled_once_and_the_same_object_comes_back()
    {
        EcmaRegex first = EcmaRegex.Create("^cache-me$");
        EcmaRegex second = EcmaRegex.Create("^cache-me$");

        Assert.Same(first, second);
    }

    [Fact]
    public void A_dollar_sign_translates_to_the_end_of_the_input_so_a_trailing_newline_is_not_matched()
    {
        // A mutation check target: $ must become \z, so no .NET end-of-line match survives translation.
        EcmaRegex regex = EcmaRegex.Create("abc$");

        Assert.Contains("\\z", regex.Translation, StringComparison.Ordinal);
        Assert.False(regex.IsMatch("abc\n"));
    }

    [Fact]
    public void A_backtracking_pattern_runs_out_of_time_and_counts_as_no_match()
    {
        EcmaRegex regex = EcmaRegex.Create("^(a+)+$");

        Assert.False(regex.IsMatch(new string('a', 40) + "!"));
    }
}
