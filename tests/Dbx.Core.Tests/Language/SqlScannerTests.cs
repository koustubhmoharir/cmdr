using System.Diagnostics;
using Dbx.Core.Language;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The lexical state of query text at a caret, by the rules of the highlighting grammars: each rule for each dialect, the exact dollar
/// tags, the escapes, nesting, and linear time on long input. The caret is the <c>|</c> in the test text.
/// </summary>
public sealed class SqlScannerTests
{
    /// <summary>The state at the caret marked by <c>|</c> in <paramref name="marked"/>, which must hold exactly one marker.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <returns>The state at the caret.</returns>
    private static SqlLexicalState At(string marked, SqlDialectKind dialect)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0 && marked.IndexOf('|', caret + 1) < 0, "The test text needs exactly one caret marker.");
        return SqlScanner.StateAt(marked.Remove(caret, 1), caret, dialect);
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select 'a'|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select '|a'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select 'a|'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select '|'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select ''|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select 'a'|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select '|a'", SqlLexicalState.String)]
    public void A_plain_string_is_String_inside_and_Code_after_its_closing_quote(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select 'a|''b'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select 'a''|b'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select 'a'|'b'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select 'a''b'|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select 'a'|'b'", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.PostgreSql, "select 'a''b'|", SqlLexicalState.Code)]
    public void A_doubled_quote_is_an_escape_inside_the_string(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData("select N'a|'", SqlLexicalState.String)]
    [InlineData("select N'a'|", SqlLexicalState.Code)]
    [InlineData("select N'a''|b'", SqlLexicalState.String)]
    public void SqlServer_national_strings_follow_the_plain_string_rules(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.SqlServer));
    }

    [Theory]
    [InlineData("select E'a\\'|b'", SqlLexicalState.String)]
    [InlineData("select E'a\\'b'|", SqlLexicalState.Code)]
    [InlineData("select E'a\\\\'|", SqlLexicalState.Code)]
    [InlineData("select E'a\\\\|'", SqlLexicalState.String)]
    [InlineData("select e'a\\'|b'", SqlLexicalState.String)]
    public void PostgreSql_escape_strings_take_backslash_escapes(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.PostgreSql));
    }

    [Theory]
    [InlineData("select 'a\\'|b'", SqlLexicalState.Code)]
    [InlineData("select 'a\\'b|'", SqlLexicalState.Code)]
    [InlineData("select xE'a\\'|b'", SqlLexicalState.Code)]
    public void PostgreSql_plain_strings_have_no_backslash_escapes_and_E_must_start_a_word(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.PostgreSql));
    }

    [Theory]
    [InlineData("select [a]]|b]", SqlLexicalState.QuotedName)]
    [InlineData("select [a]]b]|", SqlLexicalState.Code)]
    [InlineData("select [a]|]b]", SqlLexicalState.QuotedName)]
    [InlineData("select [a|]", SqlLexicalState.QuotedName)]
    [InlineData("select [a]|", SqlLexicalState.Code)]
    [InlineData("select [a''b|", SqlLexicalState.QuotedName)]
    public void SqlServer_brackets_double_the_closing_bracket(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.SqlServer));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select \"a\"\"|b\"", SqlLexicalState.QuotedName)]
    [InlineData(SqlDialectKind.SqlServer, "select \"a\"\"b\"|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select \"a|\"\"b\"", SqlLexicalState.QuotedName)]
    [InlineData(SqlDialectKind.PostgreSql, "select \"a\"\"b\"|", SqlLexicalState.Code)]
    public void Double_quoted_names_double_the_quote_on_both_dialects(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.PostgreSql, "select [a|]", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select [a\\]|", SqlLexicalState.Code)]
    public void Brackets_name_only_on_SqlServer(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select /* a /* b */ c */ x|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select /* a /* b */ c| */ x", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.SqlServer, "select /* a /* b */|", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.SqlServer, "select /* a /* b */ */|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select /*|", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.PostgreSql, "select /* a /* b */ c */ x|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select /* a /* b */ c| */ x", SqlLexicalState.Comment)]
    public void Block_comments_nest(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select /*/ x|", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.SqlServer, "select /**/|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select '/*'|", SqlLexicalState.Code)]
    public void A_block_comment_needs_its_own_star_and_slash_and_a_string_hides_its_markers(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select 1 -- x|", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.SqlServer, "select 1 -- x|\nselect", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.SqlServer, "select 1 -- x\n|select", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select 1 -- x\n|/* y */", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.PostgreSql, "select 1 -- 'x|\nselect 'a'", SqlLexicalState.Comment)]
    [InlineData(SqlDialectKind.PostgreSql, "select 1 -- x\nselect 'a|'", SqlLexicalState.String)]
    public void A_line_comment_runs_to_the_line_end(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData("select $fn$ a $x$ b $fn$|", SqlLexicalState.Code)]
    [InlineData("select $fn$ a $FN$|", SqlLexicalState.String)]
    [InlineData("select $$ a $x$ |", SqlLexicalState.String)]
    [InlineData("select $$ a $$|", SqlLexicalState.Code)]
    [InlineData("select $x$ $$ |", SqlLexicalState.String)]
    [InlineData("select $x$ a $$ b $x$|", SqlLexicalState.Code)]
    [InlineData("select $fn$|", SqlLexicalState.String)]
    [InlineData("select $fn$ a|", SqlLexicalState.String)]
    [InlineData("select $fn$ a $fn$ b|", SqlLexicalState.Code)]
    [InlineData("select $fn$ $fn$$|", SqlLexicalState.Code)]
    public void PostgreSql_dollar_quotes_end_only_at_their_own_tag(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.PostgreSql));
    }

    [Theory]
    [InlineData("select $1|", SqlLexicalState.Code)]
    [InlineData("select $1 $$ x|", SqlLexicalState.String)]
    [InlineData("select a$b$|", SqlLexicalState.Code)]
    [InlineData("select a$b$ x|", SqlLexicalState.Code)]
    [InlineData("select a$b$ $b$ x|", SqlLexicalState.String)]
    [InlineData("select $9$ x|", SqlLexicalState.Code)]
    public void PostgreSql_dollar_signs_that_start_no_quote_are_code(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.PostgreSql));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select $$ x|", SqlLexicalState.Code)]
    [InlineData(SqlDialectKind.SqlServer, "select $fn$ '|", SqlLexicalState.String)]
    public void Dollar_quotes_are_PostgreSql_only(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData(SqlDialectKind.SqlServer, "select 'abc|", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select 'abc''|", SqlLexicalState.String)]
    [InlineData(SqlDialectKind.SqlServer, "select [abc|", SqlLexicalState.QuotedName)]
    [InlineData(SqlDialectKind.PostgreSql, "select \"abc|", SqlLexicalState.QuotedName)]
    [InlineData(SqlDialectKind.PostgreSql, "select E'abc\\|", SqlLexicalState.String)]
    public void An_unclosed_span_at_the_end_runs_to_the_end(SqlDialectKind dialect, string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, dialect));
    }

    [Theory]
    [InlineData("{{x}} 'a|'", SqlLexicalState.String)]
    [InlineData("select '{{.a}}|'", SqlLexicalState.String)]
    [InlineData("select {{.a}}|", SqlLexicalState.Code)]
    [InlineData("select '{{.a'}} x|", SqlLexicalState.Code)]
    public void Placeholders_do_not_change_the_lexical_state(string marked, SqlLexicalState expected)
    {
        Assert.Equal(expected, At(marked, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void The_caret_at_the_start_is_Code()
    {
        Assert.Equal(SqlLexicalState.Code, SqlScanner.StateAt("'abc'", 0, SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void An_offset_beyond_the_text_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SqlScanner.StateAt("abc", 4, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Long_input_is_scanned_in_linear_time()
    {
        // Unclosed spans and comments run to the end, and the dollar tag search must not rescan the text for each character.
        string unclosedString = "'" + new string('x', 200_000);
        string unclosedComment = "/*" + string.Concat(Enumerable.Repeat("/* a ", 40_000));
        string manyDollars = string.Concat(Enumerable.Repeat("$a$ x ", 25_000));

        var watch = Stopwatch.StartNew();
        Assert.Equal(SqlLexicalState.String, SqlScanner.StateAt(unclosedString, unclosedString.Length, SqlDialectKind.PostgreSql));
        Assert.Equal(SqlLexicalState.Comment, SqlScanner.StateAt(unclosedComment, unclosedComment.Length, SqlDialectKind.SqlServer));
        _ = SqlScanner.StateAt(manyDollars, manyDollars.Length, SqlDialectKind.PostgreSql);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Scanning took {watch.Elapsed}.");
    }
}
