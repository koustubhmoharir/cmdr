using Terminal.Gui.Editor.Highlighting;

namespace Shared.Tui.Tests;

/// <summary>The .env grammar, with the runs asserted per line. The rules follow the reader of Cfgedit.Core (EnvParser).</summary>
public sealed class SyntaxHighlightingEnvTests
{
    private static readonly IHighlightingDefinition Env = SyntaxHighlighting.ForLanguage("env", string.Empty)!;

    [Fact]
    public void A_comment_line_is_a_comment()
    {
        Assert.Equal(new[] { ("# c", "Comment") }, SyntaxRuns.Single(Env, "# c"));
        Assert.Equal(new[] { ("# c", "Comment") }, SyntaxRuns.Single(Env, "   # c"));
    }

    [Fact]
    public void The_export_keyword_is_taken_only_before_a_key()
    {
        Assert.Equal(new[] { ("export", "Keyword"), ("KEY", "Key") }, SyntaxRuns.Single(Env, "export KEY=1"));
        Assert.Equal(new[] { ("export", "Key") }, SyntaxRuns.Single(Env, "export = 1"));
        Assert.Equal(new[] { ("exported", "Key") }, SyntaxRuns.Single(Env, "exported=1"));
    }

    [Fact]
    public void A_key_may_hold_dots_and_dashes_and_follows_its_indentation()
    {
        Assert.Equal(new[] { ("A.B-C", "Key") }, SyntaxRuns.Single(Env, "A.B-C=1"));
        Assert.Equal(new[] { ("KEY", "Key") }, SyntaxRuns.Single(Env, "  KEY = v"));
        Assert.Empty(SyntaxRuns.Single(Env, "1A=2"));
    }

    [Fact]
    public void A_hash_after_white_space_in_an_unquoted_value_is_a_comment()
    {
        Assert.Equal(new[] { ("K", "Key"), ("# c", "Comment") }, SyntaxRuns.Single(Env, "K=v # c"));
        Assert.Equal(new[] { ("K", "Key"), ("# c", "Comment") }, SyntaxRuns.Single(Env, "K= # c"));
    }

    [Fact]
    public void A_hash_straight_after_a_non_space_is_part_of_the_value()
    {
        Assert.Equal(new[] { ("K", "Key") }, SyntaxRuns.Single(Env, "K=a#b"));
        Assert.Equal(new[] { ("K", "Key") }, SyntaxRuns.Single(Env, "K=#b"));
    }

    [Fact]
    public void A_double_quoted_value_has_backslash_escapes()
    {
        Assert.Equal(new[] { ("K", "Key"), ("\"a\\\"b\"", "String") }, SyntaxRuns.Single(Env, @"K=""a\""b"""));
    }

    [Fact]
    public void A_single_quoted_value_is_literal_with_no_variables_and_no_escapes()
    {
        Assert.Equal(new[] { ("K", "Key"), ("'$X \\n'", "String") }, SyntaxRuns.Single(Env, @"K='$X \n'"));
    }

    [Fact]
    public void A_variable_is_taken_in_an_unquoted_value_and_in_a_double_quoted_one()
    {
        Assert.Equal(
            new[] { ("K", "Key"), ("$HOME", "Variable"), ("${X:-y}", "Variable") },
            SyntaxRuns.Single(Env, "K=$HOME/${X:-y}"));
        Assert.Equal(
            new[] { ("K", "Key"), ("\"a ", "String"), ("$B", "Variable"), (" c\"", "String") },
            SyntaxRuns.Single(Env, "K=\"a $B c\""));
    }

    [Fact]
    public void A_dollar_without_a_name_is_not_a_variable()
    {
        Assert.Equal(new[] { ("K", "Key") }, SyntaxRuns.Single(Env, "K=$"));
        Assert.Equal(new[] { ("K", "Key") }, SyntaxRuns.Single(Env, "K=$1x"));
    }

    [Fact]
    public void A_double_quoted_value_may_run_over_lines()
    {
        var lines = SyntaxRuns.Lines(Env, "K=\"a\nb $H\"");
        Assert.Equal(new[] { ("K", "Key"), ("\"a", "String") }, lines[0]);
        Assert.Equal(new[] { ("b ", "String"), ("$H", "Variable"), ("\"", "String") }, lines[1]);
    }

    [Fact]
    public void A_single_quoted_value_may_run_over_lines_and_has_no_variables()
    {
        var lines = SyntaxRuns.Lines(Env, "K='x\ny $Z'");
        Assert.Equal(new[] { ("K", "Key"), ("'x", "String") }, lines[0]);
        Assert.Equal(new[] { ("y $Z'", "String") }, lines[1]);
    }

    [Fact]
    public void A_realistic_file_is_highlighted_line_by_line()
    {
        string text = """
            # app settings
            export DATABASE_URL="postgres://$USER@localhost/db" # local
            API_KEY='abc$XYZ'
            PORT=8080
            GREETING="hello \"world\""
            """;
        var lines = SyntaxRuns.Lines(Env, text);
        Assert.Equal(new[] { ("# app settings", "Comment") }, lines[0]);
        Assert.Equal(
            new[]
            {
                ("export", "Keyword"), ("DATABASE_URL", "Key"), ("\"postgres://", "String"), ("$USER", "Variable"),
                ("@localhost/db\"", "String"), ("# local", "Comment"),
            },
            lines[1]);
        Assert.Equal(new[] { ("API_KEY", "Key"), ("'abc$XYZ'", "String") }, lines[2]);
        Assert.Equal(new[] { ("PORT", "Key") }, lines[3]);
        Assert.Equal(new[] { ("GREETING", "Key"), ("\"hello \\\"world\\\"\"", "String") }, lines[4]);
    }
}
