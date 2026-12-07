using System.Text.RegularExpressions;
using Csvedit.Core.Csv;
using Xunit;
using static Csvedit.Core.Tests.Csv.TestCsv;

namespace Csvedit.Core.Tests.Csv;

public class CsvSearchTests
{
    /// <summary>The search kinds of the tests. Contains is a literal search; the others are the regexes that SearchPattern runs for them.</summary>
    public enum Mode { Contains, Prefix, Suffix, Exact, Regex }

    /// <summary>A pattern that times out on the backtracking engine: the first alternative matches "match", the second stalls on a run of a's.</summary>
    private const string TimingOut = @"match|(a+)+\1b";

    private static CsvSearch Search(string text, Mode mode, bool caseSensitive = true, IReadOnlyList<int>? columns = null)
    {
        string pattern = mode switch
        {
            Mode.Prefix => "^" + Regex.Escape(text),
            Mode.Suffix => Regex.Escape(text) + "$",
            Mode.Exact => "^" + Regex.Escape(text) + "$",
            _ => text,
        };
        return new CsvSearch(Pattern(pattern, caseSensitive, regex: mode != Mode.Contains), columns);
    }

    private static (int, int)[] Ranges(IEnumerable<CsvHighlight> highlights) =>
        highlights.Select(h => (h.Start, h.Length)).ToArray();

    [Theory]
    [InlineData(Mode.Contains, "lo W", true, true)]
    [InlineData(Mode.Contains, "lo w", true, false)]
    [InlineData(Mode.Contains, "lo w", false, true)]
    [InlineData(Mode.Contains, "xyz", false, false)]
    [InlineData(Mode.Prefix, "Hel", true, true)]
    [InlineData(Mode.Prefix, "hel", true, false)]
    [InlineData(Mode.Prefix, "hel", false, true)]
    [InlineData(Mode.Prefix, "llo", false, false)]
    [InlineData(Mode.Suffix, "orld", true, true)]
    [InlineData(Mode.Suffix, "ORLD", true, false)]
    [InlineData(Mode.Suffix, "ORLD", false, true)]
    [InlineData(Mode.Suffix, "Hell", false, false)]
    [InlineData(Mode.Exact, "Hello World", true, true)]
    [InlineData(Mode.Exact, "hello world", true, false)]
    [InlineData(Mode.Exact, "hello world", false, true)]
    [InlineData(Mode.Exact, "Hello", false, false)]
    [InlineData(Mode.Regex, "^hel+o", true, false)]
    [InlineData(Mode.Regex, "^Hel+o", true, true)]
    [InlineData(Mode.Regex, "^hel+o", false, true)]
    [InlineData(Mode.Regex, "\\bW\\w+$", true, true)]
    public void Each_mode_matches_with_and_without_case_sensitivity(Mode mode, string text, bool caseSensitive, bool expected) =>
        Assert.Equal(expected, Search(text, mode, caseSensitive).IsFieldMatch("Hello World"));

    [Fact]
    public void Column_selection_limits_the_fields_searched()
    {
        string[] fields = { "a", "needle", "c" };
        Assert.True(Search("needle", Mode.Exact).IsMatch(fields));
        Assert.True(Search("needle", Mode.Exact, columns: new[] { 1 }).IsMatch(fields));
        Assert.False(Search("needle", Mode.Exact, columns: new[] { 0 }).IsMatch(fields));
        Assert.True(Search("needle", Mode.Exact, columns: new[] { 7, 1 }).IsMatch(fields));
        Assert.False(Search("needle", Mode.Exact, columns: new[] { 7 }).IsMatch(fields));
    }

    [Fact]
    public void AppliesTo_follows_the_column_list()
    {
        var all = Search("x", Mode.Contains, columns: null);
        Assert.True(all.AppliesTo(0) && all.AppliesTo(99));

        var some = Search("x", Mode.Contains, columns: new[] { 2 });
        Assert.False(some.AppliesTo(0));
        Assert.True(some.AppliesTo(2));
    }

    [Fact]
    public void Negative_column_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Search("x", Mode.Contains, columns: new[] { -1 }));
    }

    [Fact]
    public void Null_pattern_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new CsvSearch(null!, null));
    }

    [Fact]
    public void Exact_empty_text_matches_no_field_because_empty_matches_are_skipped()
    {
        // "^$" matches the empty field, but SearchPattern skips empty matches, so no field matches an empty Exact search.
        var search = Search("", Mode.Exact);
        Assert.False(search.IsFieldMatch(""));
        Assert.False(search.IsMatch(new[] { "x", "" }));
        Assert.Empty(search.Highlights(""));
    }

    [Fact]
    public void Regex_timeout_finds_nothing_and_sets_TimedOut()
    {
        var search = Search(TimingOut, Mode.Regex);
        string field = new string('a', 40) + "!";
        Assert.False(search.TimedOut);

        Assert.False(search.IsFieldMatch(field));
        Assert.True(search.TimedOut);
        Assert.False(search.IsMatch(new[] { "match" }));
        Assert.Empty(search.Highlights("match"));
        Assert.Equal("match", search.Replace("match", "x"));
    }

    [Fact]
    public void Scan_throws_when_the_pattern_times_out()
    {
        var search = new CsvSearch(Pattern(TimingOut, regex: true), null);
        using var file = new TempCsv(Bytes("x\n" + new string('a', 40) + "!\nmatch\n", CsvEncoding.Utf8));

        Assert.Throws<CsvSearchTimeoutException>(() =>
            CsvFile.Scan(new MemoryStream(file.ReadAll()), Format(CsvEncoding.Utf8), 0, 1, search, int.MaxValue));
        Assert.True(search.TimedOut);
    }

    [Fact]
    public void Count_throws_when_the_pattern_times_out()
    {
        var search = new CsvSearch(Pattern(TimingOut, regex: true), null);
        using var file = new TempCsv(Bytes("match\n" + new string('a', 40) + "!\n", CsvEncoding.Utf8));

        Assert.Throws<CsvSearchTimeoutException>(() =>
            CsvFile.Count(new MemoryStream(file.ReadAll()), Format(CsvEncoding.Utf8), 0, search));
    }

    [Fact]
    public void Replace_all_throws_and_leaves_the_file_untouched_when_the_pattern_times_out()
    {
        var search = new CsvSearch(Pattern(TimingOut, regex: true), null);
        byte[] original = Bytes("match\n" + new string('a', 40) + "!\n", CsvEncoding.Utf8);
        using var file = new TempCsv(original);

        // The first record would change, but the second one times out before the file is replaced.
        Assert.Throws<CsvSearchTimeoutException>(() =>
            CsvFile.ReplaceAll(file.Path, Format(CsvEncoding.Utf8), 0, search, "X"));
        Assert.Equal(original, file.ReadAll());
    }

    [Fact]
    public void Replace_all_to_a_stream_throws_when_the_pattern_times_out()
    {
        var search = new CsvSearch(Pattern(TimingOut, regex: true), null);
        var source = new MemoryStream(Bytes("match\n" + new string('a', 40) + "!\n", CsvEncoding.Utf8));

        Assert.Throws<CsvSearchTimeoutException>(() =>
            CsvFile.ReplaceAll(source, new MemoryStream(), Format(CsvEncoding.Utf8), 0, search, "X"));
    }

    [Fact]
    public void Contains_highlights_every_non_overlapping_occurrence()
    {
        Assert.Equal(new[] { (0, 2), (7, 2) }, Ranges(Search("ab", Mode.Contains).Highlights("ab-AB-xab")));
        Assert.Equal(new[] { (0, 2), (3, 2), (7, 2) }, Ranges(Search("ab", Mode.Contains, false).Highlights("ab-AB-xab")));
        Assert.Equal(new[] { (0, 2), (2, 2) }, Ranges(Search("aa", Mode.Contains).Highlights("aaaa")));
    }

    [Fact]
    public void Prefix_and_suffix_highlight_their_end()
    {
        Assert.Equal(new[] { (0, 2) }, Ranges(Search("ab", Mode.Prefix).Highlights("abab")));
        Assert.Equal(new[] { (2, 2) }, Ranges(Search("ab", Mode.Suffix).Highlights("abab")));
        Assert.Equal(new[] { (0, 2) }, Ranges(Search("AB", Mode.Prefix, false).Highlights("abab")));
    }

    [Fact]
    public void Exact_highlights_the_whole_field_or_nothing()
    {
        Assert.Equal(new[] { (0, 3) }, Ranges(Search("abc", Mode.Exact, false).Highlights("ABC")));
        Assert.Empty(Search("abc", Mode.Exact).Highlights("abcd"));
    }

    [Fact]
    public void Regex_highlights_non_empty_matches()
    {
        Assert.Equal(new[] { (1, 2), (4, 3) }, Ranges(Search("\\d+", Mode.Regex).Highlights("a12b345")));
        Assert.Equal(new[] { (1, 2) }, Ranges(Search("x*", Mode.Regex).Highlights("axxb")));
    }

    [Fact]
    public void Highlights_are_empty_for_a_field_that_does_not_match()
    {
        foreach (var mode in Enum.GetValues<Mode>())
            Assert.Empty(Search("q", mode).Highlights("zzz"));
    }

    [Theory]
    [InlineData(Mode.Contains, "ab", "X", "ab-AB-xab", true, "X-AB-xX")]
    [InlineData(Mode.Contains, "ab", "X", "ab-AB-xab", false, "X-X-xX")]
    [InlineData(Mode.Contains, "ab", "X", "none", false, "none")]
    [InlineData(Mode.Prefix, "ab", "Z", "abcab", true, "Zcab")]
    [InlineData(Mode.Prefix, "ab", "Z", "xab", true, "xab")]
    [InlineData(Mode.Suffix, "ab", "Z", "abcab", true, "abcZ")]
    [InlineData(Mode.Suffix, "AB", "Z", "abcab", false, "abcZ")]
    [InlineData(Mode.Exact, "abc", "Z", "ABC", false, "Z")]
    [InlineData(Mode.Exact, "abc", "Z", "abcd", false, "abcd")]
    [InlineData(Mode.Regex, "(\\d)(\\d)", "$2$1", "a12b34", true, "a21b43")]
    [InlineData(Mode.Regex, "(?<n>\\w+)@", "${n}!", "bob@", true, "bob!")]
    [InlineData(Mode.Regex, "a", "$$", "cat", true, "c$t")]
    [InlineData(Mode.Regex, "[a-c]+", "x", "xyz-1", true, "xyz-1")]
    public void Replace_by_mode(Mode mode, string text, string replacement, string field, bool caseSensitive, string expected) =>
        Assert.Equal(expected, Search(text, mode, caseSensitive).Replace(field, replacement));

    [Fact]
    public void Contains_replacement_is_literal_text()
    {
        Assert.Equal("a$0a", Search("X", Mode.Contains).Replace("aXa", "$0"));
    }
}
