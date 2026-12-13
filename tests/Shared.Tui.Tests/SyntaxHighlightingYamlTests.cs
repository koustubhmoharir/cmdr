using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The YAML grammar, with the runs asserted per line. The colon after a key is not coloured.</summary>
public sealed class SyntaxHighlightingYamlTests
{
    private static readonly IHighlightingDefinition Yaml = SyntaxHighlighting.ForLanguage("yaml", string.Empty)!;

    [Fact]
    public void A_comment_at_the_line_start_runs_to_the_line_end()
    {
        Assert.Equal(new[] { ("#x", "Comment") }, SyntaxRuns.Single(Yaml, "#x"));
    }

    [Fact]
    public void A_comment_after_white_space_runs_to_the_line_end_and_its_apostrophe_is_text()
    {
        Assert.Equal(new[] { ("key", "Key"), ("# c", "Comment") }, SyntaxRuns.Single(Yaml, "key: value # c"));
        Assert.Equal(
            new[] { ("key", "Key"), ("'x'", "String"), ("# c 'q", "Comment") },
            SyntaxRuns.Single(Yaml, "key: 'x' # c 'q"));
    }

    [Fact]
    public void A_hash_inside_a_plain_value_is_text()
    {
        Assert.Equal(new[] { ("url", "Key") }, SyntaxRuns.Single(Yaml, "url: http://x#y"));
        Assert.Equal(new[] { ("key", "Key") }, SyntaxRuns.Single(Yaml, "key: a#b"));
    }

    [Fact]
    public void Plain_and_quoted_keys_are_keys()
    {
        Assert.Equal(new[] { ("\"quoted key\"", "Key"), ("'v'", "String") }, SyntaxRuns.Single(Yaml, "\"quoted key\": 'v'"));
        Assert.Equal(new[] { ("'single key'", "Key") }, SyntaxRuns.Single(Yaml, "'single key':"));
        Assert.Equal(new[] { ("my key", "Key") }, SyntaxRuns.Single(Yaml, "my key: x"));
    }

    [Fact]
    public void A_single_quoted_value_takes_doubled_quotes_as_escapes()
    {
        Assert.Equal(new[] { ("k", "Key"), ("'x ''y'' z'", "String") }, SyntaxRuns.Single(Yaml, "k: 'x ''y'' z'"));
    }

    [Fact]
    public void An_apostrophe_inside_a_plain_word_starts_nothing()
    {
        Assert.Equal(new[] { ("don't", "Key"), ("1", "Number") }, SyntaxRuns.Single(Yaml, "don't: 1"));
        Assert.Empty(SyntaxRuns.Single(Yaml, "say don't 'x"));
    }

    [Fact]
    public void A_double_quoted_value_has_escapes_and_a_hash_inside_is_text()
    {
        Assert.Equal(new[] { ("k", "Key"), ("\"a\\\"b # c\"", "String") }, SyntaxRuns.Single(Yaml, @"k: ""a\""b # c"""));
    }

    [Fact]
    public void An_unclosed_quote_ends_at_the_line_end()
    {
        Assert.Equal(new[] { ("k", "Key"), ("\"abc", "String") }, SyntaxRuns.Single(Yaml, "k: \"abc"));
        Assert.Equal(new[] { ("k", "Key"), ("'abc", "String") }, SyntaxRuns.Single(Yaml, "k: 'abc"));
        var lines = SyntaxRuns.Lines(Yaml, "- \"unclosed\n  x: 'y");
        Assert.Equal(new[] { ("\"unclosed", "String") }, lines[0]);
        Assert.Equal(new[] { ("x", "Key"), ("'y", "String") }, lines[1]);
    }

    [Fact]
    public void A_quote_that_does_not_start_a_value_or_a_key_is_text()
    {
        Assert.Equal(new[] { ("a", "Key") }, SyntaxRuns.Single(Yaml, "a: b 'c' \"d\""));
        Assert.Empty(SyntaxRuns.Single(Yaml, "say \"hi\" 'there'"));
    }

    [Fact]
    public void A_quoted_string_without_a_colon_after_it_is_a_string()
    {
        Assert.Equal(new[] { ("\"a\"", "String") }, SyntaxRuns.Single(Yaml, "\"a\" b"));
    }

    [Fact]
    public void Anchors_and_aliases_are_variables()
    {
        Assert.Equal(new[] { ("&x", "Variable") }, SyntaxRuns.Single(Yaml, "- &x value"));
        Assert.Equal(new[] { ("ref", "Key"), ("*b", "Variable") }, SyntaxRuns.Single(Yaml, "ref: *b"));
    }

    [Fact]
    public void Tags_are_types()
    {
        Assert.Equal(new[] { ("k", "Key"), ("!!str", "Section"), ("5", "Number") }, SyntaxRuns.Single(Yaml, "k: !!str 5"));
        Assert.Equal(new[] { ("!custom", "Section") }, SyntaxRuns.Single(Yaml, "!custom text"));
    }

    [Fact]
    public void Document_markers_and_directives_are_directives()
    {
        var lines = SyntaxRuns.Lines(Yaml, "%YAML 1.2\n---\n...\n--- text");
        Assert.Equal(new[] { ("%YAML 1.2", "Directive") }, lines[0]);
        Assert.Equal(new[] { ("---", "Directive") }, lines[1]);
        Assert.Equal(new[] { ("...", "Directive") }, lines[2]);
        Assert.Equal(new[] { ("---", "Directive") }, lines[3]);
    }

    [Fact]
    public void The_constants_are_whole_plain_values()
    {
        var lines = SyntaxRuns.Lines(Yaml, "- true\n- True\n- FALSE\n- ~\n- null\n- Null\n- NULL");
        Assert.Equal(7, lines.Count);
        foreach (var line in lines)
        {
            Assert.Single(line);
            Assert.Equal("Constant", line[0].Colour);
        }

        Assert.Empty(SyntaxRuns.Single(Yaml, "- truex"));
        Assert.Empty(SyntaxRuns.Single(Yaml, "- a true"));
    }

    [Fact]
    public void A_number_is_coloured_only_as_a_whole_plain_value()
    {
        Assert.Equal(new[] { ("12", "Number") }, SyntaxRuns.Single(Yaml, "- 12"));
        Assert.Empty(SyntaxRuns.Single(Yaml, "- 12ab"));
        Assert.Empty(SyntaxRuns.Single(Yaml, "- 1.2.3"));
        Assert.Empty(SyntaxRuns.Single(Yaml, "- 0xG"));
    }

    [Fact]
    public void Numbers_take_the_yaml_forms()
    {
        var lines = SyntaxRuns.Lines(Yaml, "- 42\n- 0x1F\n- 0o17\n- 1.5e3\n- .inf\n- -.Inf\n- +12\n- .nan\n- 3.");
        Assert.Equal(new[] { ("42", "Number") }, lines[0]);
        Assert.Equal(new[] { ("0x1F", "Number") }, lines[1]);
        Assert.Equal(new[] { ("0o17", "Number") }, lines[2]);
        Assert.Equal(new[] { ("1.5e3", "Number") }, lines[3]);
        Assert.Equal(new[] { (".inf", "Number") }, lines[4]);
        Assert.Equal(new[] { ("-.Inf", "Number") }, lines[5]);
        Assert.Equal(new[] { ("+12", "Number") }, lines[6]);
        Assert.Equal(new[] { (".nan", "Number") }, lines[7]);
        Assert.Equal(new[] { ("3.", "Number") }, lines[8]);
    }

    [Fact]
    public void A_value_followed_by_a_comment_after_a_space_is_still_whole()
    {
        Assert.Equal(new[] { ("k", "Key"), ("12", "Number"), ("# c", "Comment") }, SyntaxRuns.Single(Yaml, "k: 12 # c"));
        Assert.Equal(new[] { ("k", "Key") }, SyntaxRuns.Single(Yaml, "k: 12#c"));
    }

    [Fact]
    public void A_number_or_constant_after_an_anchor_or_a_tag_is_a_whole_value()
    {
        Assert.Equal(new[] { ("k", "Key"), ("&a", "Variable"), ("1", "Number") }, SyntaxRuns.Single(Yaml, "k: &a 1"));
        Assert.Equal(new[] { ("&a", "Variable"), ("true", "Constant") }, SyntaxRuns.Single(Yaml, "- &a true"));
    }

    [Fact]
    public void Flow_collections_colour_their_indicators_keys_values_and_numbers()
    {
        Assert.Equal(
            new[]
            {
                ("{", "Punctuation"), ("a", "Key"), ("1", "Number"), (",", "Punctuation"), ("b", "Key"), ("[", "Punctuation"),
                ("true", "Constant"), (",", "Punctuation"), ("2.5e3", "Number"), ("]}", "Punctuation"),
            },
            SyntaxRuns.Single(Yaml, "{a: 1, b: [true, 2.5e3]}"));
    }

    [Fact]
    public void A_key_after_a_dash_is_a_key()
    {
        Assert.Equal(new[] { ("name", "Key") }, SyntaxRuns.Single(Yaml, "- name: x"));
        Assert.Equal(new[] { ("k", "Key"), ("1", "Number") }, SyntaxRuns.Single(Yaml, "- - k: 1"));
        Assert.Equal(new[] { ("\"q\"", "Key"), ("1", "Number") }, SyntaxRuns.Single(Yaml, "- \"q\": 1"));
    }

    [Fact]
    public void A_key_after_a_question_mark_is_a_key()
    {
        Assert.Equal(new[] { ("k", "Key"), ("1", "Number") }, SyntaxRuns.Single(Yaml, "? k: 1"));
    }

    [Fact]
    public void Block_scalar_indicators_are_punctuation()
    {
        Assert.Equal(new[] { ("k", "Key"), ("|", "Punctuation") }, SyntaxRuns.Single(Yaml, "k: |"));
        Assert.Equal(new[] { ("k", "Key"), (">-2", "Punctuation") }, SyntaxRuns.Single(Yaml, "k: >-2"));
        Assert.Equal(new[] { ("k", "Key"), ("|", "Punctuation"), ("# c", "Comment") }, SyntaxRuns.Single(Yaml, "k: |  # c"));
    }

    [Fact]
    public void A_block_scalar_body_is_coloured_as_plain_yaml()
    {
        // The engine has no indentation state (see Yaml.xshd): a body line that looks like a key is coloured as one.
        var lines = SyntaxRuns.Lines(Yaml, "k: |\n  key: x");
        Assert.Equal(new[] { ("key", "Key") }, lines[1]);
    }

    [Fact]
    public void A_quoted_value_holding_a_hash_is_not_a_comment()
    {
        Assert.Equal(new[] { ("k", "Key"), ("\"# not\"", "String") }, SyntaxRuns.Single(Yaml, "k: \"# not\""));
    }

    [Fact]
    public void A_realistic_document_is_highlighted_line_by_line()
    {
        string text = """
            %YAML 1.2
            ---
            # service
            name: "web"   # the name
            ports:
              - 8080
              - &dflt 9090
            tags: [a, 'b', !!str c]
            enabled: yes
            check: ~
            ...
            """;
        var lines = SyntaxRuns.Lines(Yaml, text);
        Assert.Equal(new[] { ("%YAML 1.2", "Directive") }, lines[0]);
        Assert.Equal(new[] { ("---", "Directive") }, lines[1]);
        Assert.Equal(new[] { ("# service", "Comment") }, lines[2]);
        Assert.Equal(new[] { ("name", "Key"), ("\"web\"", "String"), ("# the name", "Comment") }, lines[3]);
        Assert.Equal(new[] { ("ports", "Key") }, lines[4]);
        Assert.Equal(new[] { ("8080", "Number") }, lines[5]);
        Assert.Equal(new[] { ("&dflt", "Variable"), ("9090", "Number") }, lines[6]);
        Assert.Equal(
            new[]
            {
                ("tags", "Key"), ("[", "Punctuation"), (",", "Punctuation"), ("'b'", "String"), (",", "Punctuation"),
                ("!!str", "Section"), ("]", "Punctuation"),
            },
            lines[7]);
        Assert.Equal(new[] { ("enabled", "Key") }, lines[8]);
        Assert.Equal(new[] { ("check", "Key"), ("~", "Constant") }, lines[9]);
        Assert.Equal(new[] { ("...", "Directive") }, lines[10]);
    }
}
