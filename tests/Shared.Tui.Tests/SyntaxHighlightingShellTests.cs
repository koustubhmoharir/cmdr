using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The shell grammar (POSIX sh, bash and zsh), with the runs asserted per line.</summary>
public sealed class SyntaxHighlightingShellTests
{
    private static readonly IHighlightingDefinition Shell = SyntaxHighlighting.ForLanguage("shell", string.Empty)!;

    [Fact]
    public void A_comment_at_a_word_start_runs_to_the_line_end()
    {
        Assert.Equal(new[] { ("echo", "Function"), ("# c", "Comment") }, SyntaxRuns.Single(Shell, "echo a # c"));
        Assert.Equal(new[] { ("x", "Key"), ("1", "Number"), ("# note 'q", "Comment") }, SyntaxRuns.Single(Shell, "x=1 # note 'q"));
        Assert.Equal(new[] { ("# function f", "Comment") }, SyntaxRuns.Single(Shell, "# function f"));
    }

    [Fact]
    public void A_hash_inside_a_word_is_not_a_comment_and_dollar_hash_is_a_variable()
    {
        Assert.Equal(
            new[] { ("echo", "Function"), ("$#", "Variable"), ("${#y}", "Variable") },
            SyntaxRuns.Single(Shell, "echo a#b $#x ${#y} a\\#b"));
    }

    [Fact]
    public void Keywords_are_whole_words()
    {
        Assert.Equal(new[] { ("if", "Keyword"), ("then", "Keyword"), ("fi", "Keyword") }, SyntaxRuns.Single(Shell, "if x; then y; fi"));
        Assert.Equal(new[] { ("$if", "Variable") }, SyntaxRuns.Single(Shell, "iffy echo.if -if $if"));
    }

    [Fact]
    public void A_keyword_before_a_dot_a_slash_or_a_dash_is_not_coloured()
    {
        Assert.Empty(SyntaxRuns.Single(Shell, "then/x done-y"));
    }

    [Fact]
    public void A_keyword_after_an_equals_sign_is_not_coloured()
    {
        Assert.Equal(new[] { ("x", "Key") }, SyntaxRuns.Single(Shell, "x=if"));
    }

    [Fact]
    public void A_keyword_inside_double_quotes_is_string_text()
    {
        Assert.Equal(new[] { ("\"if then\"", "String") }, SyntaxRuns.Single(Shell, "\"if then\""));
    }

    [Fact]
    public void Assignment_names_are_keys()
    {
        Assert.Equal(new[] { ("FOO", "Key") }, SyntaxRuns.Single(Shell, "FOO=bar"));
        Assert.Equal(new[] { ("PATH", "Key") }, SyntaxRuns.Single(Shell, "PATH+=x"));
        Assert.Equal(new[] { ("arr", "Key"), ("3", "Number") }, SyntaxRuns.Single(Shell, "arr[3]=x"));
        Assert.Equal(new[] { ("x", "Key"), ("1", "Number"), ("y", "Key"), ("2", "Number") }, SyntaxRuns.Single(Shell, "x=1 y=2"));
        Assert.Empty(SyntaxRuns.Single(Shell, "a==b"));
    }

    [Fact]
    public void A_function_definition_is_a_function_name_and_the_function_keyword_is_a_keyword()
    {
        Assert.Equal(new[] { ("greet", "Function") }, SyntaxRuns.Single(Shell, "greet() {"));
        Assert.Equal(new[] { ("function ", "Keyword"), ("build", "Function") }, SyntaxRuns.Single(Shell, "function build {"));
        Assert.Equal(new[] { ("function ", "Keyword"), ("build", "Function") }, SyntaxRuns.Single(Shell, "function build() {"));
    }

    [Fact]
    public void The_common_builtins_are_functions()
    {
        Assert.Equal(
            new[]
            {
                ("echo", "Function"), ("printf", "Function"), ("read", "Function"), ("cd", "Function"), ("test", "Function"),
                ("pwd", "Function"), ("alias", "Function"), ("command", "Function"), ("type", "Function"), ("umask", "Function"),
                ("wait", "Function"), ("kill", "Function"),
            },
            SyntaxRuns.Single(Shell, "echo printf read cd test pwd alias command type umask wait kill"));
    }

    [Fact]
    public void Numbers_are_whole_words_only()
    {
        Assert.Equal(new[] { ("exit", "Keyword"), ("0", "Number"), ("42", "Number") }, SyntaxRuns.Single(Shell, "exit 0 42 1.5 10x"));
    }

    [Fact]
    public void Variables_are_the_special_parameters_and_the_braces()
    {
        Assert.Equal(
            new[]
            {
                ("$name", "Variable"), ("$1", "Variable"), ("$?", "Variable"), ("$#", "Variable"), ("$@", "Variable"),
                ("$*", "Variable"), ("$$", "Variable"), ("$!", "Variable"), ("$-", "Variable"), ("${x:-y}", "Variable"),
            },
            SyntaxRuns.Single(Shell, "$name $1 $? $# $@ $* $$ $! $- ${x:-y}"));
    }

    [Fact]
    public void A_backslash_makes_a_hash_a_quote_or_a_dollar_literal_outside_quotes()
    {
        Assert.Equal(new[] { ("echo", "Function") }, SyntaxRuns.Single(Shell, "echo \\# \\\" \\' \\$x"));
    }

    [Fact]
    public void Single_quotes_run_over_lines_and_have_no_escapes_or_variables()
    {
        Assert.Equal(new[] { ("echo", "Function"), ("'a\\'", "String") }, SyntaxRuns.Single(Shell, "echo 'a\\' b"));
        var lines = SyntaxRuns.Lines(Shell, "echo 'a\nb $x' c");
        Assert.Equal(new[] { ("echo", "Function"), ("'a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b $x'", "String") }, lines[1]);
    }

    [Fact]
    public void Double_quotes_have_escapes_variables_and_substitutions()
    {
        Assert.Equal(
            new[]
            {
                ("echo", "Function"), ("\"a \\\" ", "String"), ("$x", "Variable"), (" ", "String"), ("${y}", "Variable"),
                (" ", "String"), ("$(", "Punctuation"), ("date", "String"), (")", "Punctuation"), ("\"", "String"),
            },
            SyntaxRuns.Single(Shell, "echo \"a \\\" $x ${y} $(date)\""));
    }

    [Fact]
    public void A_double_quote_inside_a_substitution_does_not_end_the_outer_string()
    {
        Assert.Equal(
            new[]
            {
                ("echo", "Function"), ("\"x ", "String"), ("$(", "Punctuation"), ("echo", "Function"), (" \"in\"", "String"),
                (")", "Punctuation"), (" y\"", "String"),
            },
            SyntaxRuns.Single(Shell, "echo \"x $(echo \"in\") y\""));
    }

    [Fact]
    public void A_quoted_word_inside_a_parameter_expansion_does_not_end_the_outer_string()
    {
        Assert.Equal(
            new[] { ("\"", "String"), ("${x:-", "Variable"), ("\"q\"", "String"), ("}", "Variable"), (" z\"", "String") },
            SyntaxRuns.Single(Shell, "\"${x:-\"q\"} z\""));
    }

    [Fact]
    public void Arithmetic_takes_its_numbers_and_variables_and_the_parentheses_are_punctuation()
    {
        Assert.Equal(
            new[] { ("echo", "Function"), ("$((", "Punctuation"), ("1", "Number"), ("$x", "Variable"), ("))", "Punctuation") },
            SyntaxRuns.Single(Shell, "echo $((1 + $x))"));
    }

    [Fact]
    public void Nested_command_substitutions_close_in_order()
    {
        Assert.Equal(
            new[] { ("x", "Key"), ("$(", "Punctuation"), ("echo", "Function"), ("$(", "Punctuation"), ("))", "Punctuation") },
            SyntaxRuns.Single(Shell, "x=$(echo $(id))"));
    }

    [Fact]
    public void Ansi_c_quotes_take_backslash_escapes_and_run_over_lines()
    {
        Assert.Equal(new[] { ("echo", "Function"), ("$'a\\'b'", "String") }, SyntaxRuns.Single(Shell, "echo $'a\\'b' c"));
        var lines = SyntaxRuns.Lines(Shell, "echo $'a\nb' x");
        Assert.Equal(new[] { ("echo", "Function"), ("$'a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b'", "String") }, lines[1]);
    }

    [Fact]
    public void A_here_document_is_a_string_from_its_tag_to_the_line_holding_only_the_tag()
    {
        var lines = SyntaxRuns.Lines(Shell, "cat <<EOF\nbody $x\nEOF\necho");
        Assert.Equal(new[] { ("<<EOF", "String") }, lines[0]);
        Assert.Equal(new[] { ("body $x", "String") }, lines[1]);
        Assert.Equal(new[] { ("EOF", "String") }, lines[2]);
        Assert.Equal(new[] { ("echo", "Function") }, lines[3]);
    }

    [Fact]
    public void A_here_document_with_a_quoted_tag_and_leading_tabs_ends_at_the_tab_indented_tag()
    {
        var lines = SyntaxRuns.Lines(Shell, "cat <<-'EOT'\n\tx\n\tEOT\necho");
        Assert.Equal(new[] { ("<<-'EOT'", "String") }, lines[0]);
        Assert.Equal(new[] { ("\tx", "String") }, lines[1]);
        Assert.Equal(new[] { ("\tEOT", "String") }, lines[2]);
        Assert.Equal(new[] { ("echo", "Function") }, lines[3]);
    }

    [Fact]
    public void A_here_document_ends_only_at_a_line_holding_the_tag_alone()
    {
        var lines = SyntaxRuns.Lines(Shell, "cat <<EOF\nEOF x\nEOF");
        Assert.Equal(new[] { ("<<EOF", "String") }, lines[0]);
        Assert.Equal(new[] { ("EOF x", "String") }, lines[1]);
        Assert.Equal(new[] { ("EOF", "String") }, lines[2]);
    }

    [Fact]
    public void A_here_string_and_a_shift_are_not_here_documents()
    {
        Assert.Equal(new[] { ("\"x\"", "String") }, SyntaxRuns.Single(Shell, "cat <<<\"x\""));
        Assert.Empty(SyntaxRuns.Single(Shell, "(( a << b ))"));
    }

    [Theory]
    [InlineData("<< EOF", "EOF")]
    [InlineData("<< 'EOF'", "EOF")]
    [InlineData("<<\\EOF", "EOF")]
    [InlineData("<<-\"EOT\"", "EOT")]
    [InlineData("<<EOFX", "EOFX")]
    [InlineData("<< 'MY_TAG2'", "MY_TAG2")]
    public void A_here_document_takes_a_space_or_a_quote_before_its_tag_and_any_tag_in_capitals(string opening, string tag)
    {
        var lines = SyntaxRuns.Lines(Shell, $"cat {opening}\ndon't\n{tag}\necho");
        Assert.Equal(new[] { (opening, "String") }, lines[0]);
        Assert.Equal(new[] { ("don't", "String") }, lines[1]);
        Assert.Equal(new[] { (tag, "String") }, lines[2]);
        Assert.Equal(new[] { ("echo", "Function") }, lines[3]);
    }

    [Fact]
    public void An_apostrophe_in_a_quoted_parameter_expansion_is_text()
    {
        var lines = SyntaxRuns.Lines(Shell, "x=\"${1:?can't read}\"\necho");
        Assert.Equal(new[] { ("x", "Key"), ("\"", "String"), ("${1:?can't read}", "Variable"), ("\"", "String") }, lines[0]);
        Assert.Equal(new[] { ("echo", "Function") }, lines[1]);
    }

    [Fact]
    public void An_escaped_backslash_escapes_nothing_after_it()
    {
        Assert.Equal(new[] { ("\"q\"", "String"), ("$x", "Variable") }, SyntaxRuns.Single(Shell, "a \\\\\"q\" \\\\$x"));
        Assert.Equal(new[] { ("\"\\\\", "String"), ("$x", "Variable"), ("\"", "String") }, SyntaxRuns.Single(Shell, "\"\\\\$x\""));
    }

    [Fact]
    public void A_quote_right_after_a_literal_string_that_ends_in_a_backslash_begins_a_string()
    {
        Assert.Equal(new[] { ("'a\\'\"b\"", "String"), ("echo", "Function") }, SyntaxRuns.Single(Shell, "'a\\'\"b\"; echo"));
    }

    [Fact]
    public void A_double_quoted_string_that_is_not_closed_runs_over_the_next_line()
    {
        var lines = SyntaxRuns.Lines(Shell, "echo \"abc\nx \"");
        Assert.Equal(new[] { ("echo", "Function"), ("\"abc", "String") }, lines[0]);
        Assert.Equal(new[] { ("x \"", "String") }, lines[1]);
    }

    [Fact]
    public void A_realistic_script_is_highlighted_line_by_line()
    {
        string text = """
            #!/bin/sh
            # deploy
            set -e
            NAME="app $(date +%F)"
            for f in *.txt; do
              echo "$f" # file
            done
            cat <<EOF
            body
            EOF
            """;
        var lines = SyntaxRuns.Lines(Shell, text);
        Assert.Equal(new[] { ("#!/bin/sh", "Comment") }, lines[0]);
        Assert.Equal(new[] { ("# deploy", "Comment") }, lines[1]);
        Assert.Equal(new[] { ("set", "Keyword") }, lines[2]);
        Assert.Equal(
            new[]
            {
                ("NAME", "Key"), ("\"app ", "String"), ("$(", "Punctuation"), ("date +%F", "String"), (")", "Punctuation"), ("\"", "String"),
            },
            lines[3]);
        Assert.Equal(new[] { ("for", "Keyword"), ("in", "Keyword"), ("do", "Keyword") }, lines[4]);
        Assert.Equal(
            new[] { ("echo", "Function"), ("\"", "String"), ("$f", "Variable"), ("\"", "String"), ("# file", "Comment") },
            lines[5]);
        Assert.Equal(new[] { ("done", "Keyword") }, lines[6]);
        Assert.Equal(new[] { ("<<EOF", "String") }, lines[7]);
        Assert.Equal(new[] { ("body", "String") }, lines[8]);
        Assert.Equal(new[] { ("EOF", "String") }, lines[9]);
    }
}
