using Dbx.Core.Language;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The statement around a caret and the names it defines: the span between semicolons and, on SQL Server, GO lines; the table references
/// after FROM, JOIN, UPDATE and INTO and after the commas of a FROM list; the aliases, subqueries and CTEs. The caret is the <c>|</c> in the
/// test text; expected values are written by hand.
/// </summary>
public sealed class SqlStatementTests
{
    /// <summary>Runs the analysis with the caret marked by <c>|</c> in <paramref name="marked"/>.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <returns>The text without the marker, and the analysis.</returns>
    private static (string Text, StatementAnalysis Analysis) Run(string marked, SqlDialectKind dialect)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0 && marked.IndexOf('|', caret + 1) < 0, "The test text needs exactly one caret marker.");
        string text = marked.Remove(caret, 1);
        return (text, SqlStatement.Analyze(text, caret, dialect));
    }

    /// <summary>The span of the statement at the caret, as text.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <returns>The statement's text, from its span.</returns>
    private static string SpanText(string marked, SqlDialectKind dialect)
    {
        (string text, StatementAnalysis analysis) = Run(marked, dialect);
        return text.Substring(analysis.Start, analysis.End - analysis.Start);
    }

    /// <summary>The references of the statement at the caret, described as text.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <returns>The descriptions, in text order.</returns>
    private static string[] Refs(string marked, SqlDialectKind dialect) =>
        Run(marked, dialect).Analysis.References.Select(Describe).ToArray();

    /// <summary>A reference written as text: its kind, its qualified name and its alias.</summary>
    /// <param name="reference">The reference.</param>
    /// <returns>The description.</returns>
    private static string Describe(SqlReference reference)
    {
        string kind = reference.Kind switch
        {
            SqlReferenceKind.Table => "Table",
            SqlReferenceKind.Subquery => "Subquery",
            _ => "Cte",
        };
        string qualified = reference.Schema is null ? reference.Name : reference.Schema + "." + reference.Name;
        return reference.Alias is null ? $"{kind} {qualified}" : $"{kind} {qualified} as {reference.Alias}";
    }

    [Fact]
    public void The_span_runs_between_the_semicolons_around_the_caret()
    {
        Assert.Equal(" select 2", SpanText("select 1; select |2; select 3", SqlDialectKind.SqlServer));
        Assert.Equal("select 1", SpanText("select 1|; select 2", SqlDialectKind.SqlServer));
        Assert.Equal(" select 2", SpanText("select 1;| select 2", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_text_without_semicolons_is_one_span()
    {
        Assert.Equal("select 1\nselect 2", SpanText("select 1\nselect |2", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void On_SQL_Server_a_GO_line_ends_the_statement()
    {
        Assert.Equal("\nselect 2", SpanText("select 1\nGO\nselect |2", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_GO_line_may_be_indented_and_carry_a_count_with_spaces_around()
    {
        Assert.Equal("\nselect 2", SpanText("select 1\n  go 10  \nselect |2", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void On_PostgreSQL_GO_is_a_word_and_ends_nothing()
    {
        Assert.Equal("select 1\nGO\nselect 2", SpanText("select 1\nGO\nselect |2", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_GO_with_a_trailing_comment_is_not_a_GO_line()
    {
        Assert.Equal("select 1\nGO -- x\nselect 2", SpanText("select 1\nGO -- x\nselect |2", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_GO_inside_a_block_comment_ends_nothing()
    {
        Assert.Equal("/*\nGO\n*/ select 2", SpanText("/*\nGO\n*/ select |2", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_GO_at_the_start_and_at_the_end_of_the_text()
    {
        Assert.Equal("\nselect 2", SpanText("GO\nselect |2", SqlDialectKind.SqlServer));
        Assert.Equal(string.Empty, SpanText("select 1\nGO|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_caret_after_a_GO_line_is_in_the_statement_after_it()
    {
        Assert.Equal(["Table customers as c"], Refs("select * from orders\nGO\nselect * from customers c|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void References_do_not_cross_a_semicolon()
    {
        Assert.Equal(["Table customers as c"], Refs("select * from orders; select * from customers c|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_table_after_FROM_with_no_alias()
    {
        Assert.Equal(["Table orders"], Refs("select * from orders|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void An_alias_with_AS_and_without_it()
    {
        Assert.Equal(["Table orders as o"], Refs("select * from orders as o|", SqlDialectKind.SqlServer));
        Assert.Equal(["Table orders as o"], Refs("select * from orders o|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_keyword_after_a_table_is_not_an_alias()
    {
        Assert.Equal(["Table orders"], Refs("select * from orders where x = 1|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Bracketed_and_schema_qualified_names_are_read_with_their_unquoted_values()
    {
        Assert.Equal(
            ["Table dbo.Order Lines as ol", "Table My]Tab as t"],
            Refs("select * from [dbo].[Order Lines] ol, [My]]Tab] t|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void With_three_parts_the_last_two_are_the_schema_and_the_name()
    {
        Assert.Equal(["Table dbo.orders"], Refs("select * from srv.db.dbo.orders|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_FROM_list_continues_at_each_comma()
    {
        Assert.Equal(["Table a", "Table b as c", "Table d"], Refs("select * from a, b c, d|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void Each_join_starts_a_reference_and_ends_the_list_before_it()
    {
        Assert.Equal(
            ["Table a", "Table b", "Table c as cc"],
            Refs("select * from a join b on a.x = b.y left join c as cc on 1 = 1|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_comma_after_a_keyword_that_ends_the_list_starts_no_reference()
    {
        Assert.Equal(["Table a"], Refs("select * from a where x in (1, 2), b|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_subquery_with_an_alias_defines_a_known_name_and_the_list_goes_on()
    {
        Assert.Equal(["Subquery s", "Table b"], Refs("select * from (select 1 x) s, b|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_subquery_without_an_alias_defines_nothing()
    {
        Assert.Empty(Refs("select * from (select 1) where 1 = 1|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_lateral_subquery_on_PostgreSQL_defines_its_alias()
    {
        Assert.Equal(["Subquery x"], Refs("select * from lateral (select 1) x|", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void Common_table_expressions_define_known_names_with_and_without_columns()
    {
        Assert.Equal(
            ["Cte a", "Cte b", "Table a"],
            Refs("with a as (select 1), b (x, y) as (select 2) select * from a|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void WITH_RECURSIVE_names_the_common_table_expression()
    {
        Assert.Equal(["Cte r", "Table r"], Refs("with recursive r as (select 1) select * from r|", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_table_hint_after_WITH_does_not_end_the_list()
    {
        Assert.Equal(["Table orders", "Table b"], Refs("select * from orders with (nolock), b|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void UPDATE_and_INSERT_INTO_name_their_table()
    {
        Assert.Equal(["Table orders"], Refs("update orders set x = 1|", SqlDialectKind.SqlServer));
        Assert.Equal(["Table orders"], Refs("insert into orders (a, b) values (1, 2)|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void A_name_followed_by_a_dot_is_not_yet_a_reference()
    {
        Assert.Empty(Refs("select * from dbo.|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void On_PostgreSQL_a_GO_word_after_a_table_is_an_alias()
    {
        Assert.Equal(
            ["Table orders as GO", "Table customers as c"],
            Refs("select * from orders\nGO\nselect * from customers c|", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void A_name_defined_twice_is_listed_twice_in_text_order()
    {
        Assert.Equal(
            ["Table orders as o", "Table customers as o"],
            Refs("select * from orders o join customers o on 1 = 1|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void The_commas_of_a_FROM_list_are_recorded_and_no_others()
    {
        // "select a, b from c, d": the first comma (index 8) is in the select list, the second (index 18) is in the FROM list.
        (_, StatementAnalysis analysis) = Run("select a, b from c, d|", SqlDialectKind.SqlServer);

        Assert.Equal([18], analysis.FromListCommas.ToArray());
    }
}
