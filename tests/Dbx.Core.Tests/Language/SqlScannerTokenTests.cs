using Dbx.Core.Language;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The code tokens of query text: each kind with its offsets, the unquoting of quoted names, placeholders in code (opaque, escaped or
/// unclosed), and no tokens inside strings, comments or dollar-quoted bodies. The expected tokens are written by hand from the offsets.
/// </summary>
public sealed class SqlScannerTokenTests
{
    /// <summary>A token written out, for the expected lists.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="start">The start offset.</param>
    /// <param name="end">The end offset.</param>
    /// <param name="text">The text as written.</param>
    /// <param name="value">The value.</param>
    /// <returns>The token.</returns>
    private static SqlToken T(SqlTokenKind kind, int start, int end, string text, string value) => new(kind, start, end, text, value);

    [Fact]
    public void Every_kind_of_code_token_is_enumerated_with_its_offsets()
    {
        string text = "select a.b, [c d], \"e\"\"f\" from t;";
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 6, "select", "select"),
            T(SqlTokenKind.Word, 7, 8, "a", "a"),
            T(SqlTokenKind.Dot, 8, 9, ".", "."),
            T(SqlTokenKind.Word, 9, 10, "b", "b"),
            T(SqlTokenKind.Comma, 10, 11, ",", ","),
            T(SqlTokenKind.QuotedName, 12, 17, "[c d]", "c d"),
            T(SqlTokenKind.Comma, 17, 18, ",", ","),
            T(SqlTokenKind.QuotedName, 19, 25, "\"e\"\"f\"", "e\"f"),
            T(SqlTokenKind.Word, 26, 30, "from", "from"),
            T(SqlTokenKind.Word, 31, 32, "t", "t"),
            T(SqlTokenKind.Semicolon, 32, 33, ";", ";"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens(text, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Parentheses_are_their_own_tokens()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 1, "f", "f"),
            T(SqlTokenKind.OpenParen, 1, 2, "(", "("),
            T(SqlTokenKind.Word, 2, 3, "x", "x"),
            T(SqlTokenKind.CloseParen, 3, 4, ")", ")"),
            T(SqlTokenKind.Semicolon, 4, 5, ";", ";"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("f(x);", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Strings_and_comments_produce_no_tokens()
    {
        // The dot, parenthesis, semicolon and comma inside the string and the comments are not tokens.
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 1, "a", "a"),
            T(SqlTokenKind.Word, 21, 22, "b", "b"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("a '.(;' /* , */ -- ;\nb", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_dollar_quoted_body_produces_no_tokens_on_PostgreSQL()
    {
        SqlToken[] expected = [T(SqlTokenKind.Word, 10, 11, "x", "x")];

        Assert.Equal(expected, SqlScanner.Tokens("$$ ; ( $$ x", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_bracket_is_a_quoted_name_on_SQL_Server_and_an_other_token_on_PostgreSQL()
    {
        SqlToken[] sqlServer = [T(SqlTokenKind.QuotedName, 0, 6, "[a]]b]", "a]b")];
        SqlToken[] postgreSql =
        [
            T(SqlTokenKind.Other, 0, 1, "[", "["),
            T(SqlTokenKind.Word, 1, 2, "a", "a"),
            T(SqlTokenKind.Other, 2, 3, "]", "]"),
        ];

        Assert.Equal(sqlServer, SqlScanner.Tokens("[a]]b]", SqlDialectKind.SqlServer));
        Assert.Equal(postgreSql, SqlScanner.Tokens("[a]", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void An_unclosed_bracketed_name_is_a_token_with_the_value_so_far()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 6, "select", "select"),
            T(SqlTokenKind.QuotedName, 7, 11, "[abc", "abc"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("select [abc", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void An_unclosed_quoted_name_unescapes_its_doubled_quotes_so_far()
    {
        // The text is "ab"" with no closing quote: the doubled quote is one quote in the value.
        SqlToken[] expected = [T(SqlTokenKind.QuotedName, 0, 5, "\"ab\"\"", "ab\"")];

        Assert.Equal(expected, SqlScanner.Tokens("\"ab\"\"", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void An_empty_quoted_name_has_an_empty_value()
    {
        SqlToken[] expected = [T(SqlTokenKind.QuotedName, 0, 2, "\"\"", "")];

        Assert.Equal(expected, SqlScanner.Tokens("\"\"", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_placeholder_in_code_is_one_opaque_token()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 6, "select", "select"),
            T(SqlTokenKind.Placeholder, 7, 13, "{{.a}}", "{{.a}}"),
            T(SqlTokenKind.Word, 14, 15, "x", "x"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("select {{.a}} x", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_quote_inside_a_placeholder_starts_nothing()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Placeholder, 0, 5, "{{'}}", "{{'}}"),
            T(SqlTokenKind.Word, 6, 7, "a", "a"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("{{'}} a", SqlDialectKind.SqlServer));
        Assert.Equal(SqlLexicalState.Code, SqlScanner.StateAt("{{'}} a", 3, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void An_unclosed_placeholder_runs_to_the_end_of_its_line()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 1, "x", "x"),
            T(SqlTokenKind.Placeholder, 2, 7, "{{abc", "{{abc"),
            T(SqlTokenKind.Word, 8, 9, "y", "y"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("x {{abc\ny", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void An_escaped_placeholder_is_not_a_token_and_its_braces_are_other_tokens()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Other, 0, 1, "\\", "\\"),
            T(SqlTokenKind.Other, 1, 2, "{", "{"),
            T(SqlTokenKind.Other, 2, 3, "{", "{"),
            T(SqlTokenKind.Word, 3, 4, "a", "a"),
            T(SqlTokenKind.Other, 4, 5, "}", "}"),
            T(SqlTokenKind.Other, 5, 6, "}", "}"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("\\{{a}}", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Numbers_variables_temporary_names_and_positional_parameters_are_other_tokens()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Other, 0, 3, "@@v", "@@v"),
            T(SqlTokenKind.Other, 4, 6, "#t", "#t"),
            T(SqlTokenKind.Other, 7, 9, "$1", "$1"),
            T(SqlTokenKind.Other, 10, 14, "12ab", "12ab"),
            T(SqlTokenKind.Dot, 15, 16, ".", "."),
            T(SqlTokenKind.Other, 16, 17, "5", "5"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("@@v #t $1 12ab .5", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void White_space_is_not_a_token_and_line_breaks_of_both_kinds_separate_words()
    {
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 1, "a", "a"),
            T(SqlTokenKind.Word, 3, 4, "b", "b"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("a\r\nb", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void An_unclosed_block_comment_and_an_unclosed_string_produce_no_tokens()
    {
        Assert.Empty(SqlScanner.Tokens("/* a 'b", SqlDialectKind.SqlServer));
        Assert.Empty(SqlScanner.Tokens("'a .b", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_backslash_escape_in_an_E_string_does_not_end_it_on_PostgreSQL()
    {
        // In E'…' the backslash escapes the quote, so the string runs on to the last quote: the E before it and the x after are the tokens.
        SqlToken[] expected =
        [
            T(SqlTokenKind.Word, 0, 1, "E", "E"),
            T(SqlTokenKind.Word, 10, 11, "x", "x"),
        ];

        Assert.Equal(expected, SqlScanner.Tokens("E'a\\'b.c' x", SqlDialectKind.PostgreSql));
    }
}
