using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>
/// The readable form of a schema pattern, checked against exact expected text. The expectations are written by hand from the rules: a visible
/// character is written out, a syntax character is escaped, an invisible one keeps its escape and is named, and anything that would change the
/// parsed pattern comes back as it was written. The inputs with a Unicode escape are regular strings, so the backslash of the escape is doubled.
/// </summary>
public sealed class PatternTextTests
{
    [Theory]
    // A visible character is written out; a syntax character is escaped outside a class.
    [InlineData("\\u0041", "A")]
    [InlineData(@"\x41", "A")]
    [InlineData("\\u{41}", "A")]
    [InlineData("\\u0030", "0")]
    [InlineData("\\u002E", @"\.")]
    [InlineData("\\u0028\\u0029", @"\(\)")]
    [InlineData("\\u005E\\u0024\\u005C\\u002A\\u002B\\u003F", @"\^\$\\\*\+\?")]
    [InlineData("\\u007B\\u007D\\u007C\\u002F", @"\{\}\|\/")]
    [InlineData("\\u005B\\u005D", @"\[\]")]
    [InlineData("^\\u0041\\u002B\\u0030$", @"^A\+0$")]
    // A hyphen outside a class is a plain character.
    [InlineData("\\u002D", "-")]
    // Inside a class the class syntax is escaped: the hyphen, the bracket, the backslash and the caret.
    [InlineData("[\\u002D\\u005D\\u005C\\u005E]", @"[\-\]\\\^]")]
    [InlineData("[\\u002E\\u002A]", "[.*]")]
    // A code point above the BMP is written out whole; a surrogate pair written as two escapes is one code point.
    [InlineData("\\u{1F600}", "\U0001F600")]
    [InlineData("\\uD83D\\uDE00", "\U0001F600")]
    // The letter escapes of the control characters that are not invisible.
    [InlineData("\\u0009", @"\t")]
    [InlineData("\\u000A", @"\n")]
    [InlineData("\\u000B", @"\v")]
    [InlineData("\\u000C", @"\f")]
    [InlineData("\\u000D", @"\r")]
    [InlineData("[\\u0009-\\u000D]", @"[\t-\r]")]
    [InlineData(@"\x0B", @"\v")]
    // NUL becomes \0 unless a digit follows it, where \0 would read as a different escape.
    [InlineData("\\u0000", @"\0")]
    [InlineData("^[^\\u0000]*$", @"^[^\0]*$")]
    [InlineData("\\u00001", "\\u00001")]
    // Escapes that denote invisible characters stay as written.
    [InlineData("\\u0020", "\\u0020")]
    [InlineData("\\u00A0", "\\u00A0")]
    [InlineData("\\u2028", "\\u2028")]
    [InlineData("\\u0085", "\\u0085")]
    [InlineData("\\u200B", "\\u200B")]
    [InlineData("\\u0301", "\\u0301")]
    [InlineData("\\uE000", "\\uE000")]
    [InlineData("\\u0378", "\\u0378")]
    [InlineData("\\uD800", "\\uD800")]
    [InlineData(@"\x1F", @"\x1F")]
    // A backslash that is escaped is not an escape: its text is untouched.
    [InlineData("\\\\u0041", "\\\\u0041")]
    [InlineData("\\\\\\u0041", "\\\\A")]
    // Class escapes are not character escapes.
    [InlineData(@"\s\d\w\S", @"\s\d\w\S")]
    // Plain text, and text with no escape at all, comes back unchanged.
    [InlineData("^[a-z]+$", "^[a-z]+$")]
    [InlineData("", "")]
    public void Readable_writes_visible_characters_out_and_keeps_the_rest(string pattern, string expected)
    {
        Assert.Equal(expected, PatternText.Readable(pattern));
    }

    [Theory]
    // A backreference that the rewrite would merge with a following digit reads as another group, so the original is kept.
    [InlineData("(a)\\1\\u0030", "(a)\\1\\u0030")]
    [InlineData("(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)\\1\\u0030", "(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)\\1\\u0030")]
    // A pattern that does not parse is returned as it was written, whatever the rewrite would have said.
    [InlineData("(\\u0061", "(\\u0061")]
    [InlineData("[\\u0061", "[\\u0061")]
    [InlineData("a{2,1}\\u0030", "a{2,1}\\u0030")]
    public void A_change_that_would_alter_the_parse_or_an_unparsable_pattern_is_returned_as_written(string pattern, string expected)
    {
        Assert.Equal(expected, PatternText.Readable(pattern));
    }

    [Fact]
    public void A_pattern_whose_rewrite_keeps_the_same_tree_is_rewritten()
    {
        // A digit after a visible character does not join a backreference: the tree is the same, so the rewrite is used.
        Assert.Equal(@"(a)\1A", PatternText.Readable("(a)\\1\\u0041"));
    }

    [Theory]
    // The cmdr config schema's patterns, as the JSON file decodes them.
    [InlineData(
        "[^\\t\\n\\u000b\\f\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000]",
        "[^\\t\\n\\v\\f\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000]")]
    [InlineData("^[^\\u0000]*$", "^[^\\0]*$")]
    [InlineData("^[^=\\u0000]+$", "^[^=\\0]+$")]
    public void The_cmdr_schema_patterns_read_as_expected(string pattern, string expected)
    {
        Assert.Equal(expected, PatternText.Readable(pattern));
    }

    [Fact]
    public void The_cmdr_whitespace_class_lists_its_remaining_escapes_in_order()
    {
        const string pattern = "[^\\t\\n\\u000b\\f\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000]";

        IReadOnlyList<(string Escape, string Name)> escapes = PatternText.InvisibleEscapes(PatternText.Readable(pattern));

        var expected = new (string Escape, string Name)[]
        {
            (@"\v", "vertical tab"),
            (@"\f", "form feed"),
            ("\\u0085", "next line (NEL)"),
            ("\\u00a0", "no-break space"),
            ("\\u1680", "ogham space mark"),
            ("\\u2000", "en quad"),
            ("\\u200a", "hair space"),
            ("\\u2028", "line separator"),
            ("\\u2029", "paragraph separator"),
            ("\\u202f", "narrow no-break space"),
            ("\\u205f", "medium mathematical space"),
            ("\\u3000", "ideographic space"),
        };
        Assert.Equal(expected, escapes);
    }

    [Fact]
    public void The_cmdr_nul_pattern_lists_the_null_escape()
    {
        IReadOnlyList<(string Escape, string Name)> escapes = PatternText.InvisibleEscapes(PatternText.Readable("^[^\\u0000]*$"));

        Assert.Equal(new[] { (Escape: @"\0", Name: "null") }, escapes);
    }

    [Theory]
    // A range lists both of its endpoints.
    [InlineData("\\u2000-\\u200a", new[] { "\\u2000|en quad", "\\u200a|hair space" })]
    // The order is the order of first appearance, and a code point is listed once however many escapes denote it.
    [InlineData("\\u00A0\\xA0\\u00a0", new[] { "\\u00A0|no-break space" })]
    [InlineData("\\v\\f\\v\\u0085\\f", new[] { @"\v|vertical tab", @"\f|form feed", "\\u0085|next line (NEL)" })]
    [InlineData("\\0\\x01\\x1F\\x7F\\u0080", new[] { @"\0|null", @"\x01|start of heading", @"\x1F|unit separator", @"\x7F|delete", "\\u0080|control character U+0080" })]
    // The tab, line feed and carriage return have their letters and are not listed; a class escape is not an escape of a character.
    [InlineData(@"\t\n\r\s\d\w", new string[0])]
    // A visible character is not listed even when it is written as an escape.
    [InlineData("\\u0041\\x30", new string[0])]
    // The control characters are named by their standard names, and the zero-width and format characters by theirs.
    [InlineData("\\u200B\\u200E\\u202E\\u2066\\u2069\\uFEFF", new[] { "\\u200B|zero width space", "\\u200E|left-to-right mark", "\\u202E|right-to-left override", "\\u2066|left-to-right isolate", "\\u2069|pop directional isolate", "\\uFEFF|zero width no-break space (BOM)" })]
    // A fallback names the category and the code point.
    [InlineData("\\uE000\\u0301\\u0378\\u0600\\uD800", new[] { "\\uE000|private-use character U+E000", "\\u0301|combining mark U+0301", "\\u0378|unassigned U+0378", "\\u0600|format character U+0600", "\\uD800|surrogate U+D800" })]
    // An escape with braces or a surrogate pair is one escape, written as it is.
    [InlineData("\\u{E000}\\uDB80\\uDC00", new[] { "\\u{E000}|private-use character U+E000", "\\uDB80\\uDC00|private-use character U+F0000" })]
    public void InvisibleEscapes_lists_each_invisible_escape_once_in_order(string readable, string[] expected)
    {
        IReadOnlyList<(string Escape, string Name)> escapes = PatternText.InvisibleEscapes(readable);

        Assert.Equal(expected.Select(entry => entry.Split('|')).Select(parts => (parts[0], parts[1])), escapes);
    }

    [Fact]
    public void InvisibleEscapes_of_a_pattern_with_no_escapes_is_empty()
    {
        Assert.Empty(PatternText.InvisibleEscapes("^[a-z]+$"));
    }
}
