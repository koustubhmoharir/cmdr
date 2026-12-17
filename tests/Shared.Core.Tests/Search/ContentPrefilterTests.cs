using System.Text;
using Shared.Core;

namespace Shared.Core.Tests.Search;

/// <summary>
/// The candidate finder of a content search. The expected positions are the first place a needle may start, written out by hand.
/// The Kelvin sign and the other non-ASCII equivalences come from the regex engine, which the probe in the design checked.
/// </summary>
public class ContentPrefilterTests
{
    private static ContentPrefilter Create(string text, bool caseSensitive = false, bool wholeWord = false, bool regex = false)
    {
        return ContentPrefilter.Create(new SearchQuery(text, caseSensitive, wholeWord, regex));
    }

    private static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    [Fact]
    public void Case_sensitive_literal_is_found_in_the_bytes()
    {
        ContentPrefilter prefilter = Create("foo", caseSensitive: true);

        Assert.False(prefilter.IsEmpty);
        Assert.Equal(2, prefilter.IndexIn(Utf8("xxfoo")));
        Assert.Equal(-1, prefilter.IndexIn(Utf8("xxFOO")));
    }

    [Fact]
    public void Case_sensitive_literal_is_found_in_the_chars()
    {
        ContentPrefilter prefilter = Create("foo", caseSensitive: true);

        Assert.Equal(2, prefilter.IndexIn("xxfoo".AsSpan()));
        Assert.Equal(-1, prefilter.IndexIn("xxFOO".AsSpan()));
    }

    [Theory]
    [InlineData("xxfoo", 2)]
    [InlineData("xxFoO", 2)]
    [InlineData("bar", -1)]
    [InlineData("fo", -1)]
    public void Case_insensitive_ascii_literal_is_found_in_the_bytes(string text, int expected)
    {
        ContentPrefilter prefilter = Create("FOO");

        Assert.Equal(expected, prefilter.IndexIn(Utf8(text)));
    }

    [Theory]
    [InlineData("xxfoo", 2)]
    [InlineData("xxFoO", 2)]
    [InlineData("bar", -1)]
    public void Case_insensitive_ascii_literal_is_found_in_the_chars(string text, int expected)
    {
        ContentPrefilter prefilter = Create("FOO");

        Assert.Equal(expected, prefilter.IndexIn(text.AsSpan()));
    }

    [Fact]
    public void Case_insensitive_pivot_with_punctuation_and_a_space_is_found()
    {
        ContentPrefilter prefilter = Create("#1 item");

        Assert.Equal(2, prefilter.IndexIn(Utf8("a #1 ITEM")));
        Assert.Equal(-1, prefilter.IndexIn(Utf8("a #1 ITEN")));
    }

    [Fact]
    public void Kelvin_sign_makes_k_an_unsafe_character_so_k_gives_no_prefilter()
    {
        // The engine ignoring case matches U+212A (KELVIN SIGN) to k, so no run of k can be searched as ASCII.
        Assert.True(Create("k").IsEmpty);
        Assert.True(Create("K").IsEmpty);
    }

    [Fact]
    public void Case_insensitive_needle_searches_the_safe_run_after_a_kelvin_sign()
    {
        // "key": k is unsafe, so the run is "ey" and a line with U+212A before "ey" is a candidate at 3.
        ContentPrefilter prefilter = Create("key");

        Assert.False(prefilter.IsEmpty);
        Assert.Equal(3, prefilter.IndexIn(Utf8("\u212Aey")));
        Assert.Equal(1, prefilter.IndexIn("\u212Aey".AsSpan()));
    }

    [Fact]
    public void Kelvin_sign_does_not_match_k_case_sensitively()
    {
        ContentPrefilter prefilter = Create("k", caseSensitive: true);

        Assert.Equal(-1, prefilter.IndexIn(Utf8("\u212A")));
    }

    [Fact]
    public void Long_s_is_not_a_case_match_for_s_in_the_engine_so_s_is_searched_as_ascii()
    {
        // The engine does not match U+017F (LATIN SMALL LETTER LONG S) to s ignoring case, so s is safe.
        ContentPrefilter prefilter = Create("s");

        Assert.False(prefilter.IsEmpty);
        Assert.Equal(2, prefilter.IndexIn(Utf8("\u017FS")));
    }

    [Fact]
    public void Dotted_capital_i_is_not_a_match_for_i_so_i_is_searched_as_ascii()
    {
        // The engine does not match U+0130 (LATIN CAPITAL LETTER I WITH DOT ABOVE) to i ignoring case.
        ContentPrefilter prefilter = Create("i");

        Assert.False(prefilter.IsEmpty);
        Assert.Equal(2, prefilter.IndexIn(Utf8("\u0130i")));
    }

    [Fact]
    public void Needle_with_non_ascii_letters_is_searched_by_its_ascii_run_when_ignoring_case()
    {
        // The é is not ASCII, so only "caf" is searched; the match "CAFÉ" in the text is then verified by the pattern.
        ContentPrefilter prefilter = Create("café");

        Assert.Equal(0, prefilter.IndexIn(Utf8("CAFÉ au lait")));
        Assert.Equal(1, prefilter.IndexIn("xCAFÉ".AsSpan()));
    }

    [Fact]
    public void Case_sensitive_needle_with_non_ascii_letters_is_found_as_utf8()
    {
        ContentPrefilter prefilter = Create("café", caseSensitive: true);

        Assert.Equal(3, prefilter.IndexIn(Utf8("un café")));
        Assert.Equal(-1, prefilter.IndexIn(Utf8("un cafe")));
    }

    [Fact]
    public void Surrogate_pair_needle_is_found_in_the_bytes_and_the_chars()
    {
        ContentPrefilter prefilter = Create("\uD83D\uDE00", caseSensitive: true);

        Assert.Equal(1, prefilter.IndexIn(Utf8("a\U0001F600")));
        Assert.Equal(1, prefilter.IndexIn("a\U0001F600".AsSpan()));
    }

    [Fact]
    public void Regex_prefilter_is_its_required_literal()
    {
        ContentPrefilter prefilter = Create("foo.*bar", regex: true);

        Assert.Equal(1, prefilter.IndexIn(Utf8("xfoo bar")));
        Assert.Equal(-1, prefilter.IndexIn(Utf8("xbar")));
    }

    [Theory]
    [InlineData(@"\d+")]
    [InlineData("a|b")]
    [InlineData("(?i)abc")]
    public void Regex_without_a_required_literal_has_no_prefilter(string regex)
    {
        ContentPrefilter prefilter = Create(regex, regex: true);

        Assert.True(prefilter.IsEmpty);
        Assert.Equal(0, prefilter.IndexIn(Utf8("abc")));
        Assert.Equal(-1, prefilter.IndexIn(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Whole_word_does_not_change_the_prefilter()
    {
        ContentPrefilter prefilter = Create("foo", caseSensitive: true, wholeWord: true);

        Assert.Equal(0, prefilter.IndexIn(Utf8("food foo")));
    }

    [Fact]
    public void Empty_text_has_no_prefilter()
    {
        Assert.True(Create(string.Empty).IsEmpty);
    }

    [Fact]
    public void Needle_with_a_line_break_has_no_prefilter()
    {
        Assert.True(Create("a\nb", caseSensitive: true).IsEmpty);
    }

    [Fact]
    public void Needle_with_a_replacement_character_has_no_prefilter()
    {
        // Invalid UTF-8 bytes decode to U+FFFD, so the bytes of that character could be a false answer in a byte search.
        Assert.True(Create("\uFFFD", caseSensitive: true).IsEmpty);
    }

    [Fact]
    public void Empty_prefilter_returns_zero_for_any_non_empty_span()
    {
        ContentPrefilter prefilter = Create("a\nb", caseSensitive: true);

        Assert.Equal(0, prefilter.IndexIn(Utf8("zzz")));
        Assert.Equal(0, prefilter.IndexIn("zzz".AsSpan()));
        Assert.Equal(-1, prefilter.IndexIn(ReadOnlySpan<char>.Empty));
    }

    [Fact]
    public void Needle_longer_than_the_text_is_not_found()
    {
        ContentPrefilter prefilter = Create("abcdef");

        Assert.Equal(-1, prefilter.IndexIn(Utf8("abcde")));
        Assert.Equal(-1, prefilter.IndexIn("ABCDE".AsSpan()));
    }

    [Fact]
    public void Null_query_text_throws()
    {
        Assert.Throws<ArgumentNullException>(() => ContentPrefilter.Create(new SearchQuery(null!, false, false, false)));
    }
}
