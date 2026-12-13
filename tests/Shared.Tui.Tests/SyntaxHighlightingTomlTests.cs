using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The TOML grammar, with the runs asserted per line.</summary>
public sealed class SyntaxHighlightingTomlTests
{
    private static readonly IHighlightingDefinition Toml = SyntaxHighlighting.ForLanguage("toml", string.Empty)!;

    [Fact]
    public void A_comment_runs_to_the_line_end()
    {
        Assert.Equal(new[] { ("# c", "Comment") }, SyntaxRuns.Single(Toml, "# c"));
        Assert.Equal(
            new[] { ("a", "Key"), ("=", "Punctuation"), ("1", "Number"), ("# c", "Comment") },
            SyntaxRuns.Single(Toml, "a = 1 # c"));
    }

    [Fact]
    public void A_table_header_is_a_section_with_its_brackets()
    {
        Assert.Equal(new[] { ("[table]", "Section") }, SyntaxRuns.Single(Toml, "[table]"));
        Assert.Equal(new[] { ("[[arr]]", "Section") }, SyntaxRuns.Single(Toml, "[[arr]]"));
        Assert.Equal(new[] { ("[ a . \"b c\" ]", "Section") }, SyntaxRuns.Single(Toml, "[ a . \"b c\" ]"));
    }

    [Fact]
    public void A_header_may_be_followed_by_a_comment_only()
    {
        Assert.Equal(
            new[] { ("[a.\"b.c\".d]", "Section"), ("# trailing", "Comment") },
            SyntaxRuns.Single(Toml, "[a.\"b.c\".d]   # trailing"));
        Assert.Equal(new[] { ("[[arr]]", "Section"), ("# c", "Comment") }, SyntaxRuns.Single(Toml, "[[arr]]   # c"));
    }

    [Fact]
    public void A_bracket_line_that_is_not_a_header_is_punctuation()
    {
        Assert.Equal(
            new[] { ("[", "Punctuation"), ("1", "Number"), (",", "Punctuation"), ("2", "Number"), ("],", "Punctuation") },
            SyntaxRuns.Single(Toml, "[1, 2],"));
        Assert.Equal(new[] { ("[", "Punctuation"), ("]", "Punctuation") }, SyntaxRuns.Single(Toml, "[a] b"));
    }

    [Fact]
    public void A_quoted_key_in_a_header_may_hold_a_bracket()
    {
        Assert.Equal(new[] { ("[\"a]b\"]", "Section") }, SyntaxRuns.Single(Toml, "[\"a]b\"]"));
    }

    [Fact]
    public void Bare_quoted_and_dotted_keys_before_an_equals_sign_are_keys()
    {
        Assert.Equal(
            new[] { ("dotted", "Key"), (".", "Punctuation"), ("key", "Key"), ("=", "Punctuation"), ("1", "Number") },
            SyntaxRuns.Single(Toml, "dotted.key = 1"));
        Assert.Equal(
            new[] { ("\"q key\"", "Key"), ("=", "Punctuation"), ("'v'", "String") },
            SyntaxRuns.Single(Toml, "\"q key\" = 'v'"));
        Assert.Equal(
            new[] { ("'lit key'", "Key"), ("=", "Punctuation"), ("2", "Number") },
            SyntaxRuns.Single(Toml, "'lit key' = 2"));
        Assert.Equal(
            new[] { ("\"a\"", "Key"), (".", "Punctuation"), ("\"b\"", "Key"), ("=", "Punctuation"), ("1", "Number") },
            SyntaxRuns.Single(Toml, "\"a\".\"b\" = 1"));
    }

    [Fact]
    public void Keys_of_an_inline_table_are_keys()
    {
        Assert.Equal(
            new[]
            {
                ("t", "Key"), ("=", "Punctuation"), ("{", "Punctuation"), ("k", "Key"), ("=", "Punctuation"), ("1", "Number"),
                (",", "Punctuation"), ("\"q\"", "Key"), ("=", "Punctuation"), ("false", "Constant"), ("}", "Punctuation"),
            },
            SyntaxRuns.Single(Toml, "t = { k = 1, \"q\" = false }"));
    }

    [Fact]
    public void A_basic_string_has_escapes_and_a_hash_inside_is_text()
    {
        Assert.Equal(
            new[] { ("s", "Key"), ("=", "Punctuation"), ("\"a\\\"b # c\"", "String") },
            SyntaxRuns.Single(Toml, @"s = ""a\""b # c"""));
    }

    [Fact]
    public void A_literal_string_has_no_escapes()
    {
        Assert.Equal(
            new[] { ("l", "Key"), ("=", "Punctuation"), ("'x # \\y'", "String") },
            SyntaxRuns.Single(Toml, @"l = 'x # \y'"));
    }

    [Fact]
    public void An_unclosed_single_line_string_ends_at_the_line_end()
    {
        var lines = SyntaxRuns.Lines(Toml, "s = \"abc\nk = 1");
        Assert.Equal(new[] { ("s", "Key"), ("=", "Punctuation"), ("\"abc", "String") }, lines[0]);
        Assert.Equal(new[] { ("k", "Key"), ("=", "Punctuation"), ("1", "Number") }, lines[1]);
    }

    [Fact]
    public void A_multi_line_basic_string_runs_over_lines_with_its_escapes()
    {
        var lines = SyntaxRuns.Lines(Toml, "s = \"\"\"a\nb \\\" c\"\"\"\nd = 1");
        Assert.Equal(new[] { ("s", "Key"), ("=", "Punctuation"), ("\"\"\"a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b \\\" c\"\"\"", "String") }, lines[1]);
        Assert.Equal(new[] { ("d", "Key"), ("=", "Punctuation"), ("1", "Number") }, lines[2]);
    }

    [Fact]
    public void A_multi_line_literal_string_runs_over_lines()
    {
        var lines = SyntaxRuns.Lines(Toml, "s = '''a\nb''' # x");
        Assert.Equal(new[] { ("s", "Key"), ("=", "Punctuation"), ("'''a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b'''", "String"), ("# x", "Comment") }, lines[1]);
    }

    [Fact]
    public void Numbers_take_underscores_the_radix_forms_floats_and_inf_and_nan()
    {
        Assert.Equal(
            new[]
            {
                ("n", "Key"), ("=", "Punctuation"), ("1_000", "Number"), ("0xFF", "Number"), ("0o17", "Number"), ("0b1010", "Number"),
                ("3.5e-2", "Number"), ("-4", "Number"), ("+5.0", "Number"), ("inf", "Number"), ("-nan", "Number"),
            },
            SyntaxRuns.Single(Toml, "n = 1_000 + 0xFF + 0o17 + 0b1010 + 3.5e-2 + -4 + +5.0 + inf + -nan"));
    }

    [Fact]
    public void Dates_and_times_are_numbers()
    {
        Assert.Equal(new[] { ("d", "Key"), ("=", "Punctuation"), ("1979-05-27T07:32:00Z", "Number") }, SyntaxRuns.Single(Toml, "d = 1979-05-27T07:32:00Z"));
        Assert.Equal(new[] { ("t", "Key"), ("=", "Punctuation"), ("07:32:00.5", "Number") }, SyntaxRuns.Single(Toml, "t = 07:32:00.5"));
        Assert.Equal(
            new[] { ("d", "Key"), ("=", "Punctuation"), ("1979-05-27 07:32:00-07:00", "Number") },
            SyntaxRuns.Single(Toml, "d = 1979-05-27 07:32:00-07:00"));
    }

    [Fact]
    public void The_booleans_are_constants_as_whole_words()
    {
        Assert.Equal(new[] { ("b", "Key"), ("=", "Punctuation"), ("true", "Constant") }, SyntaxRuns.Single(Toml, "b = true"));
        Assert.Equal(new[] { ("x", "Key"), ("=", "Punctuation") }, SyntaxRuns.Single(Toml, "x = trueish"));
    }

    [Fact]
    public void A_realistic_document_is_highlighted_line_by_line()
    {
        string text = """
            # server config
            title = "demo"  # shown
            [server]
            host = '127.0.0.1'
            ports = [8080, 8081]
            [[users]]
            name = "a"
            created = 2024-01-02T03:04:05Z
            """;
        var lines = SyntaxRuns.Lines(Toml, text);
        Assert.Equal(new[] { ("# server config", "Comment") }, lines[0]);
        Assert.Equal(
            new[] { ("title", "Key"), ("=", "Punctuation"), ("\"demo\"", "String"), ("# shown", "Comment") },
            lines[1]);
        Assert.Equal(new[] { ("[server]", "Section") }, lines[2]);
        Assert.Equal(new[] { ("host", "Key"), ("=", "Punctuation"), ("'127.0.0.1'", "String") }, lines[3]);
        Assert.Equal(
            new[]
            {
                ("ports", "Key"), ("=", "Punctuation"), ("[", "Punctuation"), ("8080", "Number"), (",", "Punctuation"),
                ("8081", "Number"), ("]", "Punctuation"),
            },
            lines[4]);
        Assert.Equal(new[] { ("[[users]]", "Section") }, lines[5]);
        Assert.Equal(new[] { ("name", "Key"), ("=", "Punctuation"), ("\"a\"", "String") }, lines[6]);
        Assert.Equal(
            new[] { ("created", "Key"), ("=", "Punctuation"), ("2024-01-02T03:04:05Z", "Number") },
            lines[7]);
    }

    [Fact]
    public void A_float_after_a_comma_is_a_number_and_a_dotted_key_after_a_comma_is_a_key()
    {
        Assert.Equal(
            new[]
            {
                ("a", "Key"), ("=", "Punctuation"), ("[", "Punctuation"), ("1.5", "Number"), (",", "Punctuation"), ("2.5", "Number"),
                ("]", "Punctuation"),
            },
            SyntaxRuns.Single(Toml, "a = [1.5, 2.5]"));
        Assert.Equal(
            new[]
            {
                ("a", "Key"), ("=", "Punctuation"), ("{", "Punctuation"), ("b", "Key"), ("=", "Punctuation"), ("1", "Number"),
                (",", "Punctuation"), ("c", "Key"), (".", "Punctuation"), ("d", "Key"), ("=", "Punctuation"), ("2", "Number"),
                ("}", "Punctuation"),
            },
            SyntaxRuns.Single(Toml, "a = {b = 1, c.d = 2}"));
    }
}
