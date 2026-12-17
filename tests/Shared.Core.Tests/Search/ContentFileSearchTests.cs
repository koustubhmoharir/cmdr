using System.Text;
using Shared.Core;

namespace Shared.Core.Tests.Search;

/// <summary>
/// The content search of one file, on bytes in memory with a read callback. The expected lines are written out by hand as
/// "line|text|textStart|start+length,..." so that a wrong number, offset or cut is visible in the expectation itself.
/// </summary>
public class ContentFileSearchTests
{
    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>Runs the search over the bytes, with the pattern and the prefilter of the same query.</summary>
    private static ContentFileResult Search(
        byte[] data,
        string text,
        bool caseSensitive = false,
        bool wholeWord = false,
        bool regex = false,
        int bufferSize = ContentFileSearch.DefaultBufferSize,
        int maxLines = 10000,
        CancellationToken cancellationToken = default)
    {
        var query = new SearchQuery(text, caseSensitive, wholeWord, regex);
        SearchPattern pattern = Assert.IsType<SearchPattern>(SearchPattern.Create(query, out string? error));
        Assert.Null(error);
        ContentPrefilter prefilter = ContentPrefilter.Create(query);

        ReadAt read = (buffer, offset) =>
        {
            if (offset >= data.Length)
            {
                return 0;
            }

            int count = (int)Math.Min(buffer.Length, data.Length - offset);
            data.AsSpan((int)offset, count).CopyTo(buffer);
            return count;
        };

        return ContentFileSearch.Search(read, pattern, prefilter, maxLines, bufferSize, cancellationToken);
    }

    private static string Describe(ContentLine line)
    {
        return $"{line.LineNumber}|{line.Text}|{line.TextStart}|{string.Join(",", line.Matches.Select(m => $"{m.Start}+{m.Length}"))}";
    }

    private static string[] Describe(ContentFileResult result)
    {
        return result.Lines.Select(Describe).ToArray();
    }

    [Fact]
    public void Lf_lines_are_searched_with_their_numbers()
    {
        ContentFileResult result = Search(Bytes("alpha\nbeta foo\ngamma\n"), "foo", bufferSize: 64);

        Assert.False(result.IsBinary);
        Assert.Equal(new[] { "2|beta foo|0|5+3" }, Describe(result));
    }

    [Fact]
    public void Crlf_line_break_is_not_part_of_the_text()
    {
        ContentFileResult result = Search(Bytes("one foo\r\ntwo\r\n"), "foo");

        Assert.Equal(new[] { "1|one foo|0|4+3" }, Describe(result));
    }

    [Fact]
    public void Last_line_without_a_line_break_is_searched()
    {
        ContentFileResult result = Search(Bytes("x\nlast foo"), "foo", bufferSize: 16);

        Assert.Equal(new[] { "2|last foo|0|5+3" }, Describe(result));
    }

    [Fact]
    public void Empty_file_has_no_lines_and_is_not_binary()
    {
        ContentFileResult result = Search(Array.Empty<byte>(), "foo");

        Assert.False(result.IsBinary);
        Assert.Empty(result.Lines);
    }

    [Fact]
    public void Empty_lines_count_as_lines()
    {
        ContentFileResult result = Search(Bytes("\n\nfoo\n\n"), "foo", bufferSize: 16);

        Assert.Equal(new[] { "3|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Lone_carriage_return_is_not_a_line_break()
    {
        ContentFileResult result = Search(Bytes("a foo\rb\nno\n"), "foo");

        Assert.Equal(new[] { "1|a foo\rb|0|2+3" }, Describe(result));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    public void Lines_that_straddle_chunks_are_found_with_their_numbers(int bufferSize)
    {
        string text = new string('a', 37) + " foo bbb\nccc foo\n";

        ContentFileResult result = Search(Bytes(text), "foo", bufferSize: bufferSize);

        Assert.Equal(new[] { "1|" + new string('a', 37) + " foo bbb|0|38+3", "2|ccc foo|0|4+3" }, Describe(result));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    public void A_match_straddling_a_chunk_boundary_is_found(int bufferSize)
    {
        // The needle "foo" occupies bytes 14 to 16 and the chunk boundary is at 16 for a 16-byte chunk.
        string text = new string('x', 14) + "foo\n";

        ContentFileResult result = Search(Bytes(text), "foo", bufferSize: bufferSize);

        Assert.Equal(new[] { "1|" + new string('x', 14) + "foo|0|14+3" }, Describe(result));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    public void A_line_longer_than_the_buffer_is_found(int bufferSize)
    {
        string text = new string('x', 100) + "foo\n";

        ContentFileResult result = Search(Bytes(text), "foo", bufferSize: bufferSize);

        Assert.Equal(new[] { "1|" + new string('x', 100) + "foo|0|100+3" }, Describe(result));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(64)]
    public void Line_numbers_are_right_after_many_lines_that_do_not_match(int bufferSize)
    {
        string text = string.Concat(Enumerable.Repeat("bar\n", 999)) + "foo\n";

        ContentFileResult result = Search(Bytes(text), "foo", bufferSize: bufferSize);

        Assert.Equal(new[] { "1000|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void A_nul_byte_in_the_first_chunk_makes_the_file_binary()
    {
        byte[] data = [.. Bytes("abc"), 0, .. Bytes("foo\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 64);

        Assert.True(result.IsBinary);
        Assert.Empty(result.Lines);
        Assert.False(result.StoppedAtNul);
    }

    [Fact]
    public void A_nul_byte_in_a_later_chunk_stops_the_search_and_keeps_the_earlier_lines()
    {
        // The first 16 bytes hold "foo\n" and eight "y\n" pairs, so the NUL at byte 20 is in the second chunk.
        byte[] data = [.. Bytes("foo\n" + string.Concat(Enumerable.Repeat("y\n", 8))), 0, .. Bytes("foo\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.False(result.IsBinary);
        Assert.True(result.StoppedAtNul);
        Assert.Equal(new[] { "1|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void A_utf16_file_without_a_bom_with_nul_bytes_is_binary()
    {
        ContentFileResult result = Search(Encoding.Unicode.GetBytes("foo\n"), "foo", bufferSize: 64);

        Assert.True(result.IsBinary);
    }

    [Fact]
    public void Utf8_byte_order_mark_is_not_part_of_the_first_line()
    {
        byte[] data = [0xEF, 0xBB, 0xBF, .. Bytes("foo\nbar\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.Equal(new[] { "1|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Utf16_little_endian_with_a_bom_is_searched_as_text()
    {
        byte[] data = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\nfoo bar\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.False(result.IsBinary);
        Assert.Equal(new[] { "2|foo bar|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Utf16_big_endian_with_a_bom_is_searched_as_text()
    {
        byte[] data = [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("x\nbar foo\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.Equal(new[] { "2|bar foo|0|4+3" }, Describe(result));
    }

    [Fact]
    public void Utf16_surrogate_pair_split_across_chunks_is_decoded_whole()
    {
        // With the 2-byte BOM, the 16-byte chunk ends after the high surrogate of the emoji, which is 14 to 17 bytes into the text.
        byte[] data = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("xxxxxxx\U0001F600 foo\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.Equal(new[] { "1|xxxxxxx\U0001F600 foo|0|10+3" }, Describe(result));
    }

    [Fact]
    public void Invalid_utf8_bytes_in_a_matching_line_decode_as_replacement_characters()
    {
        byte[] data = [.. Bytes("foo "), 0xFF, .. Bytes(" bar\n")];

        ContentFileResult result = Search(data, "foo", bufferSize: 16);

        Assert.Equal(new[] { "1|foo \uFFFD bar|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Long_line_is_cut_to_500_units_around_its_first_match()
    {
        // The match starts at 200, so the window starts at 100 and is 500 units long.
        string line = new string('a', 200) + "foo" + new string('b', 400);

        ContentFileResult result = Search(Bytes(line + "\n"), "foo");

        string expected = new string('a', 100) + "foo" + new string('b', 397);
        Assert.Equal(new[] { "1|" + expected + "|100|100+3" }, Describe(result));
    }

    [Fact]
    public void Cut_does_not_split_a_surrogate_pair_at_its_start()
    {
        // The window would start at the low surrogate of the emoji (150), so it starts at the high surrogate (149).
        string line = new string('a', 149) + "\U0001F600" + new string('c', 99) + "foo" + new string('b', 300);

        ContentFileResult result = Search(Bytes(line + "\n"), "foo");

        string expected = "\U0001F600" + new string('c', 99) + "foo" + new string('b', 300);
        Assert.Equal(new[] { "1|" + expected + "|149|101+3" }, Describe(result));
    }

    [Fact]
    public void Cut_does_not_split_a_surrogate_pair_at_its_end()
    {
        // The window ends at 500 and its last unit is the high surrogate at 499, so the window ends one unit earlier.
        string line = new string('x', 100) + "foo" + new string('z', 396) + "\U0001F600";

        ContentFileResult result = Search(Bytes(line + "\n"), "foo");

        string expected = new string('x', 100) + "foo" + new string('z', 396);
        Assert.Equal(new[] { "1|" + expected + "|0|100+3" }, Describe(result));
    }

    [Fact]
    public void Matches_beyond_the_cut_are_dropped_and_those_inside_are_kept()
    {
        // Matches at 50, 300 and 703. The window is 0 to 500, so the match at 703 is dropped.
        string line = new string('a', 50) + "foo" + new string('a', 247) + "foo" + new string('a', 400) + "foo" + new string('a', 297);

        ContentFileResult result = Search(Bytes(line + "\n"), "foo");

        string expected = new string('a', 50) + "foo" + new string('a', 247) + "foo" + new string('a', 197);
        Assert.Equal(new[] { "1|" + expected + "|0|50+3,300+3" }, Describe(result));
    }

    [Fact]
    public void Several_matches_on_one_line_are_all_listed()
    {
        ContentFileResult result = Search(Bytes("foo bar foo foo\n"), "foo");

        Assert.Equal(new[] { "1|foo bar foo foo|0|0+3,8+3,12+3" }, Describe(result));
    }

    [Fact]
    public void Whole_word_skips_matches_inside_other_words()
    {
        ContentFileResult result = Search(Bytes("foo food afoo foo\n"), "foo", wholeWord: true);

        Assert.Equal(new[] { "1|foo food afoo foo|0|0+3,14+3" }, Describe(result));
    }

    [Fact]
    public void Regex_anchors_apply_to_each_line()
    {
        ContentFileResult result = Search(Bytes("foo\nfoo bar\nfoo\n"), "^foo$", regex: true, bufferSize: 16);

        Assert.Equal(new[] { "1|foo|0|0+3", "3|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Regex_without_a_required_literal_searches_every_line()
    {
        ContentFileResult result = Search(Bytes("a1\nbb\n22\n"), @"\d+", regex: true, bufferSize: 16);

        Assert.Equal(new[] { "1|a1|0|1+1", "3|22|0|0+2" }, Describe(result));
    }

    [Fact]
    public void Case_insensitive_search_finds_a_kelvin_sign_for_k()
    {
        ContentFileResult result = Search(Bytes("\u212A\nxyz\n"), "k");

        Assert.Equal(new[] { "1|\u212A|0|0+1" }, Describe(result));
    }

    [Fact]
    public void Case_insensitive_search_finds_a_kelvin_sign_in_a_word_with_a_safe_run()
    {
        ContentFileResult result = Search(Bytes("\u212Aey\nno\n"), "key");

        Assert.Equal(new[] { "1|\u212Aey|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Case_sensitive_search_does_not_match_a_kelvin_sign_for_k()
    {
        ContentFileResult result = Search(Bytes("\u212A\n"), "k", caseSensitive: true);

        Assert.Empty(result.Lines);
    }

    [Fact]
    public void Stops_at_the_line_limit_when_another_line_matches()
    {
        ContentFileResult result = Search(Bytes("foo\nfoo\nfoo\n"), "foo", maxLines: 2);

        Assert.True(result.StoppedAtMaxLines);
        Assert.Equal(new[] { "1|foo|0|0+3", "2|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Does_not_report_a_stop_when_the_limit_is_exactly_the_number_of_matches()
    {
        ContentFileResult result = Search(Bytes("foo\nfoo\nfoo\n"), "foo", maxLines: 3);

        Assert.False(result.StoppedAtMaxLines);
        Assert.Equal(3, result.Lines.Count);
    }

    [Fact]
    public void Zero_line_limit_keeps_nothing_and_reports_the_stop()
    {
        ContentFileResult result = Search(Bytes("foo\n"), "foo", maxLines: 0);

        Assert.True(result.StoppedAtMaxLines);
        Assert.Empty(result.Lines);
    }

    [Fact]
    public void Cancellation_throws_before_the_file_is_read()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => Search(Bytes("foo\n"), "foo", cancellationToken: cancellation.Token));
    }

    [Fact]
    public void Negative_line_limit_is_refused()
    {
        var query = new SearchQuery("foo", false, false, false);
        SearchPattern pattern = Assert.IsType<SearchPattern>(SearchPattern.Create(query, out _));

        Assert.Throws<ArgumentOutOfRangeException>(() => ContentFileSearch.Search((_, _) => 0, pattern, ContentPrefilter.Create(query), -1));
    }

    /// <summary>Searches the bytes with a small line limit, so that a test can use a line of a few units.</summary>
    private static ContentFileResult SearchWithLineLimit(byte[] data, string text, int maxLineUnits, int bufferSize = ContentFileSearch.DefaultBufferSize)
    {
        var query = new SearchQuery(text, false, false, false);
        SearchPattern pattern = Assert.IsType<SearchPattern>(SearchPattern.Create(query, out _));
        ReadAt read = (buffer, offset) =>
        {
            if (offset >= data.Length)
            {
                return 0;
            }

            int count = (int)Math.Min(buffer.Length, data.Length - offset);
            data.AsSpan((int)offset, count).CopyTo(buffer);
            return count;
        };

        return ContentFileSearch.SearchWithLineLimit(read, pattern, ContentPrefilter.Create(query), 10000, bufferSize, maxLineUnits, CancellationToken.None);
    }

    [Fact]
    public void Line_longer_than_the_limit_ends_the_search_and_keeps_the_lines_before_it()
    {
        // The long line is read in 4-byte chunks, so the carried line grows past the limit while it is still incomplete.
        byte[] data = Bytes("foo\nfoo\nxxxxxxxxxxxxxxxxxxxx\nfoo\n");

        ContentFileResult result = SearchWithLineLimit(data, "foo", maxLineUnits: 10, bufferSize: 4);

        Assert.True(result.StoppedAtLongLine);
        Assert.False(result.StoppedAtMaxLines);
        Assert.Equal(new[] { "1|foo|0|0+3", "2|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Long_line_inside_one_chunk_is_found_before_it_is_searched()
    {
        // The whole file is one chunk, so the long line is complete and is caught by its length before it is matched.
        byte[] data = Bytes("foo\nxxxxxxxxxxxxxxxxxxxx foo\nfoo\n");

        ContentFileResult result = SearchWithLineLimit(data, "foo", maxLineUnits: 10);

        Assert.True(result.StoppedAtLongLine);
        Assert.Equal(new[] { "1|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Unfinished_last_line_longer_than_the_limit_ends_the_search()
    {
        byte[] data = Bytes("foo\nxxxxxxxxxxxxxxxxxxxx");

        ContentFileResult result = SearchWithLineLimit(data, "foo", maxLineUnits: 10, bufferSize: 8);

        Assert.True(result.StoppedAtLongLine);
        Assert.Equal(new[] { "1|foo|0|0+3" }, Describe(result));
    }

    [Fact]
    public void Line_exactly_at_the_limit_is_searched()
    {
        byte[] data = Bytes("fooxxxxxxx\n");

        ContentFileResult result = SearchWithLineLimit(data, "foo", maxLineUnits: 10, bufferSize: 4);

        Assert.False(result.StoppedAtLongLine);
        Assert.Equal(new[] { "1|fooxxxxxxx|0|0+3" }, Describe(result));
    }
}
