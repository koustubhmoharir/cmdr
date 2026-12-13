using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The JSON grammar (JSON, JSON with comments and JSON5), with the runs asserted per line.</summary>
public sealed class SyntaxHighlightingJsonTests
{
    private static readonly IHighlightingDefinition Json = SyntaxHighlighting.ForLanguage("json", string.Empty)!;

    [Fact]
    public void A_line_comment_runs_to_the_end_of_its_line()
    {
        Assert.Equal(
            new[] { ("{", "Punctuation"), ("// a \"b {", "Comment") },
            SyntaxRuns.Single(Json, "{ // a \"b {"));
    }

    [Fact]
    public void A_block_comment_spans_lines_and_its_contents_are_not_code()
    {
        var lines = SyntaxRuns.Lines(Json, "/* it's { \"x\"\n} */ 1");
        Assert.Equal(new[] { ("/* it's { \"x\"", "Comment") }, lines[0]);
        Assert.Equal(new[] { ("} */", "Comment"), ("1", "Number") }, lines[1]);
    }

    [Fact]
    public void An_apostrophe_or_a_brace_in_a_comment_does_not_change_what_follows()
    {
        var lines = SyntaxRuns.Lines(Json, "// it's {\n\"a\"");
        Assert.Equal(new[] { ("// it's {", "Comment") }, lines[0]);
        Assert.Equal(new[] { ("\"a\"", "String") }, lines[1]);
        Assert.Equal(
            new[] { ("/* { */", "Comment"), ("[", "Punctuation"), ("1", "Number"), ("]", "Punctuation") },
            SyntaxRuns.Single(Json, "/* { */ [1]"));
    }

    [Fact]
    public void A_string_with_backslash_escapes_is_one_string()
    {
        Assert.Equal(new[] { (@"""a\""b\\""", "String") }, SyntaxRuns.Single(Json, @"""a\""b\\"""));
        Assert.Equal(new[] { ("\"a\\\\\"", "String"), ("1", "Number") }, SyntaxRuns.Single(Json, @"""a\\"" 1"));
    }

    [Fact]
    public void A_single_quoted_string_is_a_string()
    {
        Assert.Equal(new[] { ("'it\\'s'", "String") }, SyntaxRuns.Single(Json, @"'it\'s'"));
    }

    [Fact]
    public void An_unclosed_string_ends_at_its_line_end()
    {
        var lines = SyntaxRuns.Lines(Json, "\"abc\n5");
        Assert.Equal(new[] { ("\"abc", "String") }, lines[0]);
        Assert.Equal(new[] { ("5", "Number") }, lines[1]);
    }

    [Fact]
    public void A_string_holding_slashes_is_not_a_comment()
    {
        Assert.Equal(new[] { ("\"a//b\"", "String") }, SyntaxRuns.Single(Json, "\"a//b\""));
        Assert.Equal(new[] { ("\"/*\"", "String") }, SyntaxRuns.Single(Json, "\"/*\""));
    }

    [Fact]
    public void A_string_followed_by_a_colon_is_a_key()
    {
        Assert.Equal(
            new[] { ("{", "Punctuation"), ("\"k\"", "Key"), (":", "Punctuation"), ("1", "Number"), ("}", "Punctuation") },
            SyntaxRuns.Single(Json, "{\"k\":1}"));
        Assert.Equal(
            new[] { ("\"k\"", "Key"), (":", "Punctuation"), ("true", "Constant") },
            SyntaxRuns.Single(Json, "\"k\" : true"));
        Assert.Equal(new[] { ("'k'", "Key"), (":", "Punctuation"), ("1", "Number") }, SyntaxRuns.Single(Json, "'k': 1"));
    }

    [Fact]
    public void A_key_may_hold_slashes_and_escaped_quotes()
    {
        Assert.Equal(
            new[] { ("{", "Punctuation"), ("\"http://x\"", "Key"), (":", "Punctuation"), ("1", "Number"), ("}", "Punctuation") },
            SyntaxRuns.Single(Json, "{\"http://x\": 1}"));
        Assert.Equal(
            new[] { ("{", "Punctuation"), ("\"a\\\"b\"", "Key"), (":", "Punctuation"), ("1", "Number"), ("}", "Punctuation") },
            SyntaxRuns.Single(Json, @"{""a\""b"": 1}"));
    }

    [Fact]
    public void A_string_that_is_not_followed_by_a_colon_is_a_string()
    {
        Assert.Equal(
            new[] { ("[", "Punctuation"), ("\"k\"", "String"), (",", "Punctuation"), ("\"j\"", "String"), ("]", "Punctuation") },
            SyntaxRuns.Single(Json, "[\"k\", \"j\"]"));
    }

    [Fact]
    public void An_unquoted_json5_key_is_a_key()
    {
        Assert.Equal(
            new[]
            {
                ("{", "Punctuation"), ("a", "Key"), (":", "Punctuation"), ("1", "Number"), (",", "Punctuation"), ("$b_2", "Key"),
                (":", "Punctuation"), ("2", "Number"), ("}", "Punctuation"),
            },
            SyntaxRuns.Single(Json, "{a: 1, $b_2: 2}"));
    }

    [Fact]
    public void The_constants_are_true_false_null_infinity_and_nan_as_whole_words()
    {
        Assert.Equal(
            new[]
            {
                ("[", "Punctuation"), ("true", "Constant"), (",", "Punctuation"), ("false", "Constant"), (",", "Punctuation"),
                ("null", "Constant"), (",", "Punctuation"), ("Infinity", "Constant"), (",", "Punctuation"), ("-Infinity", "Constant"),
                (",", "Punctuation"), ("NaN", "Constant"), ("]", "Punctuation"),
            },
            SyntaxRuns.Single(Json, "[true, false, null, Infinity, -Infinity, NaN]"));
        Assert.Empty(SyntaxRuns.Single(Json, "truex nullable NaNa"));
    }

    [Fact]
    public void A_constant_name_before_a_colon_is_a_key()
    {
        Assert.Equal(
            new[] { ("{", "Punctuation"), ("true", "Key"), (":", "Punctuation"), ("false", "Constant"), ("}", "Punctuation") },
            SyntaxRuns.Single(Json, "{true: false}"));
    }

    [Fact]
    public void Numbers_have_a_sign_a_fraction_an_exponent_a_hexadecimal_form_or_a_leading_or_trailing_dot()
    {
        Assert.Equal(
            new[]
            {
                ("[", "Punctuation"), ("-1.5e+3", "Number"), (",", "Punctuation"), (".5", "Number"), (",", "Punctuation"),
                ("5.", "Number"), (",", "Punctuation"), ("0x1F", "Number"), (",", "Punctuation"), ("+2", "Number"), (",", "Punctuation"),
                ("1e5", "Number"), (",", "Punctuation"), ("0.5E-2", "Number"), ("]", "Punctuation"),
            },
            SyntaxRuns.Single(Json, "[-1.5e+3, .5, 5., 0x1F, +2, 1e5, 0.5E-2]"));
    }

    [Fact]
    public void Numbers_that_run_into_letters_or_dots_are_not_coloured()
    {
        Assert.Empty(SyntaxRuns.Single(Json, "1x 0x 12abc 1.2.3"));
    }

    [Fact]
    public void Braces_brackets_colons_and_commas_are_punctuation()
    {
        Assert.Equal(new[] { ("{}[]:,", "Punctuation") }, SyntaxRuns.Single(Json, "{}[]:,"));
    }

    [Fact]
    public void Braces_inside_a_string_are_part_of_the_string()
    {
        Assert.Equal(new[] { ("\"{}\"", "String") }, SyntaxRuns.Single(Json, "\"{}\""));
    }

    [Fact]
    public void A_block_comment_that_is_not_closed_runs_to_the_next_line_that_closes_it()
    {
        var lines = SyntaxRuns.Lines(Json, "/* a\nb */ 2");
        Assert.Equal(new[] { ("/* a", "Comment") }, lines[0]);
        Assert.Equal(new[] { ("b */", "Comment"), ("2", "Number") }, lines[1]);
    }

    [Fact]
    public void A_realistic_jsonc_document_is_highlighted_line_by_line()
    {
        string text = """
            {
              // the name
              "name": "app", /* block */
              "port": 8080,
              "tags": ["a", 'b'],
              "on": true,
              "x": null
            }
            """;
        var lines = SyntaxRuns.Lines(Json, text);
        Assert.Equal(new[] { ("{", "Punctuation") }, lines[0]);
        Assert.Equal(new[] { ("// the name", "Comment") }, lines[1]);
        Assert.Equal(
            new[] { ("\"name\"", "Key"), (":", "Punctuation"), ("\"app\"", "String"), (",", "Punctuation"), ("/* block */", "Comment") },
            lines[2]);
        Assert.Equal(new[] { ("\"port\"", "Key"), (":", "Punctuation"), ("8080", "Number"), (",", "Punctuation") }, lines[3]);
        Assert.Equal(
            new[]
            {
                ("\"tags\"", "Key"), (":", "Punctuation"), ("[", "Punctuation"), ("\"a\"", "String"), (",", "Punctuation"),
                ("'b'", "String"), ("],", "Punctuation"),
            },
            lines[4]);
        Assert.Equal(
            new[] { ("\"on\"", "Key"), (":", "Punctuation"), ("true", "Constant"), (",", "Punctuation") },
            lines[5]);
        Assert.Equal(new[] { ("\"x\"", "Key"), (":", "Punctuation"), ("null", "Constant") }, lines[6]);
        Assert.Equal(new[] { ("}", "Punctuation") }, lines[7]);
    }
}
