using System.Text.RegularExpressions;
using Csvedit.Core.Csv;
using Xunit;

namespace Csvedit.Core.Tests.Csv;

public class CsvSearchTests
{
    private static CsvSearch Search(string text, CsvSearchMode mode, bool caseSensitive = true,
        IReadOnlyList<int>? columns = null, TimeSpan? timeout = null) =>
        new(text, mode, caseSensitive, columns, timeout);

    private static (int, int)[] Ranges(IEnumerable<CsvHighlight> highlights) =>
        highlights.Select(h => (h.Start, h.Length)).ToArray();

    [Theory]
    [InlineData(CsvSearchMode.Contains, "lo W", true, true)]
    [InlineData(CsvSearchMode.Contains, "lo w", true, false)]
    [InlineData(CsvSearchMode.Contains, "lo w", false, true)]
    [InlineData(CsvSearchMode.Contains, "xyz", false, false)]
    [InlineData(CsvSearchMode.Prefix, "Hel", true, true)]
    [InlineData(CsvSearchMode.Prefix, "hel", true, false)]
    [InlineData(CsvSearchMode.Prefix, "hel", false, true)]
    [InlineData(CsvSearchMode.Prefix, "llo", false, false)]
    [InlineData(CsvSearchMode.Suffix, "orld", true, true)]
    [InlineData(CsvSearchMode.Suffix, "ORLD", true, false)]
    [InlineData(CsvSearchMode.Suffix, "ORLD", false, true)]
    [InlineData(CsvSearchMode.Suffix, "Hell", false, false)]
    [InlineData(CsvSearchMode.Exact, "Hello World", true, true)]
    [InlineData(CsvSearchMode.Exact, "hello world", true, false)]
    [InlineData(CsvSearchMode.Exact, "hello world", false, true)]
    [InlineData(CsvSearchMode.Exact, "Hello", false, false)]
    [InlineData(CsvSearchMode.Regex, "^hel+o", true, false)]
    [InlineData(CsvSearchMode.Regex, "^Hel+o", true, true)]
    [InlineData(CsvSearchMode.Regex, "^hel+o", false, true)]
    [InlineData(CsvSearchMode.Regex, "\\bW\\w+$", true, true)]
    public void Each_mode_matches_with_and_without_case_sensitivity(CsvSearchMode mode, string text, bool caseSensitive, bool expected) =>
        Assert.Equal(expected, Search(text, mode, caseSensitive).IsFieldMatch("Hello World"));

    [Fact]
    public void Column_selection_limits_the_fields_searched()
    {
        string[] fields = { "a", "needle", "c" };
        Assert.True(Search("needle", CsvSearchMode.Exact).IsMatch(fields));
        Assert.True(Search("needle", CsvSearchMode.Exact, columns: new[] { 1 }).IsMatch(fields));
        Assert.False(Search("needle", CsvSearchMode.Exact, columns: new[] { 0 }).IsMatch(fields));
        Assert.True(Search("needle", CsvSearchMode.Exact, columns: new[] { 7, 1 }).IsMatch(fields));
        Assert.False(Search("needle", CsvSearchMode.Exact, columns: new[] { 7 }).IsMatch(fields));
    }

    [Fact]
    public void AppliesTo_follows_the_column_list()
    {
        var all = Search("x", CsvSearchMode.Contains, columns: null);
        Assert.True(all.AppliesTo(0) && all.AppliesTo(99));

        var some = Search("x", CsvSearchMode.Contains, columns: new[] { 2 });
        Assert.False(some.AppliesTo(0));
        Assert.True(some.AppliesTo(2));
    }

    [Fact]
    public void Negative_column_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Search("x", CsvSearchMode.Contains, columns: new[] { -1 }));
    }

    [Theory]
    [InlineData(CsvSearchMode.Contains)]
    [InlineData(CsvSearchMode.Prefix)]
    [InlineData(CsvSearchMode.Suffix)]
    [InlineData(CsvSearchMode.Regex)]
    public void Empty_text_is_rejected_except_for_exact(CsvSearchMode mode) =>
        Assert.Throws<ArgumentException>(() => Search("", mode));

    [Fact]
    public void Exact_empty_text_matches_empty_fields_only()
    {
        var search = Search("", CsvSearchMode.Exact);
        Assert.True(search.IsFieldMatch(""));
        Assert.False(search.IsFieldMatch("x"));
        Assert.True(search.IsMatch(new[] { "x", "" }));
        Assert.Empty(search.Highlights(""));
    }

    [Fact]
    public void Invalid_regex_throws_an_argument_exception_with_the_parser_message()
    {
        var parseError = Assert.Throws<RegexParseException>(() => new Regex("("));
        var ex = Assert.Throws<ArgumentException>(() => Search("(", CsvSearchMode.Regex));
        Assert.Equal(parseError.Message, ex.Message);
    }

    [Fact]
    public void Regex_timeout_surfaces_as_regex_match_timeout()
    {
        var search = Search("(a+)+$", CsvSearchMode.Regex, timeout: TimeSpan.FromMilliseconds(50));
        string field = new string('a', 40) + "!";
        Assert.Throws<RegexMatchTimeoutException>(() => search.IsFieldMatch(field));
        Assert.Throws<RegexMatchTimeoutException>(() => search.Highlights(field));
        Assert.Throws<RegexMatchTimeoutException>(() => search.Replace(field, "x"));
    }

    [Fact]
    public void Contains_highlights_every_non_overlapping_occurrence()
    {
        Assert.Equal(new[] { (0, 2), (7, 2) }, Ranges(Search("ab", CsvSearchMode.Contains).Highlights("ab-AB-xab")));
        Assert.Equal(new[] { (0, 2), (3, 2), (7, 2) }, Ranges(Search("ab", CsvSearchMode.Contains, false).Highlights("ab-AB-xab")));
        Assert.Equal(new[] { (0, 2), (2, 2) }, Ranges(Search("aa", CsvSearchMode.Contains).Highlights("aaaa")));
    }

    [Fact]
    public void Prefix_and_suffix_highlight_their_end()
    {
        Assert.Equal(new[] { (0, 2) }, Ranges(Search("ab", CsvSearchMode.Prefix).Highlights("abab")));
        Assert.Equal(new[] { (2, 2) }, Ranges(Search("ab", CsvSearchMode.Suffix).Highlights("abab")));
        Assert.Equal(new[] { (0, 2) }, Ranges(Search("AB", CsvSearchMode.Prefix, false).Highlights("abab")));
    }

    [Fact]
    public void Exact_highlights_the_whole_field_or_nothing()
    {
        Assert.Equal(new[] { (0, 3) }, Ranges(Search("abc", CsvSearchMode.Exact, false).Highlights("ABC")));
        Assert.Empty(Search("abc", CsvSearchMode.Exact).Highlights("abcd"));
    }

    [Fact]
    public void Regex_highlights_non_empty_matches()
    {
        Assert.Equal(new[] { (1, 2), (4, 3) }, Ranges(Search("\\d+", CsvSearchMode.Regex).Highlights("a12b345")));
        Assert.Equal(new[] { (1, 2) }, Ranges(Search("x*", CsvSearchMode.Regex).Highlights("axxb")));
    }

    [Fact]
    public void Highlights_are_empty_for_a_field_that_does_not_match()
    {
        foreach (var mode in Enum.GetValues<CsvSearchMode>())
            Assert.Empty(Search("q", mode).Highlights("zzz"));
    }

    [Theory]
    [InlineData(CsvSearchMode.Contains, "ab", "X", "ab-AB-xab", true, "X-AB-xX")]
    [InlineData(CsvSearchMode.Contains, "ab", "X", "ab-AB-xab", false, "X-X-xX")]
    [InlineData(CsvSearchMode.Contains, "ab", "X", "none", false, "none")]
    [InlineData(CsvSearchMode.Prefix, "ab", "Z", "abcab", true, "Zcab")]
    [InlineData(CsvSearchMode.Prefix, "ab", "Z", "xab", true, "xab")]
    [InlineData(CsvSearchMode.Suffix, "ab", "Z", "abcab", true, "abcZ")]
    [InlineData(CsvSearchMode.Suffix, "AB", "Z", "abcab", false, "abcZ")]
    [InlineData(CsvSearchMode.Exact, "abc", "Z", "ABC", false, "Z")]
    [InlineData(CsvSearchMode.Exact, "abc", "Z", "abcd", false, "abcd")]
    [InlineData(CsvSearchMode.Regex, "(\\d)(\\d)", "$2$1", "a12b34", true, "a21b43")]
    [InlineData(CsvSearchMode.Regex, "(?<n>\\w+)@", "${n}!", "bob@", true, "bob!")]
    [InlineData(CsvSearchMode.Regex, "a", "$$", "cat", true, "c$t")]
    [InlineData(CsvSearchMode.Regex, "[a-c]+", "x", "xyz-1", true, "xyz-1")]
    public void Replace_by_mode(CsvSearchMode mode, string text, string replacement, string field, bool caseSensitive, string expected) =>
        Assert.Equal(expected, Search(text, mode, caseSensitive).Replace(field, replacement));

    [Fact]
    public void Contains_replacement_is_literal_text()
    {
        Assert.Equal("a$0a", Search("X", CsvSearchMode.Contains).Replace("aXa", "$0"));
    }
}
