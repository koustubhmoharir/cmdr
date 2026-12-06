using Dbx.Core.Language;
using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The completion with a schema: member completion after <c>x.</c> (aliases, table names, schemas, unloaded columns, subqueries, CTEs,
/// nearest definitions), table positions, elsewhere in code, the kinds of items, quoting of schema names, the sort order, the placeholder
/// kinds, and <see cref="SqlCompletion.ColumnsWanted"/>. The caret is the <c>|</c> in the test text; the expected lists are written by hand.
/// </summary>
public sealed class SqlCompletionSchemaTests
{
    /// <summary>Runs the completion with the caret marked by <c>|</c>.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <param name="schema">The schema, or null.</param>
    /// <param name="variables">The connection variables.</param>
    /// <returns>The completion, or null.</returns>
    private static CompletionResult? Complete(string marked, SqlDialectKind dialect, ISchemaInfo? schema, params string[] variables)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        Assert.True(caret >= 0 && marked.IndexOf('|', caret + 1) < 0, "The test text needs exactly one caret marker.");
        SqlVocabulary vocabulary = dialect == SqlDialectKind.SqlServer ? SqlVocabulary.SqlServer : SqlVocabulary.PostgreSql;
        return SqlCompletion.Complete(marked.Remove(caret, 1), caret, vocabulary, variables, schema);
    }

    /// <summary>Asserts the range, the automatic opening and the items of a result. The replaced range ends at the caret.</summary>
    /// <param name="result">The result.</param>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="length">The length of the replaced range.</param>
    /// <param name="opensAutomatically">The expected automatic opening.</param>
    /// <param name="items">The expected items, in order.</param>
    private static void Expect(
        CompletionResult? result,
        string marked,
        int length,
        bool opensAutomatically,
        params (string Text, CompletionItemKind Kind)[] items)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        Assert.NotNull(result);
        Assert.Equal(caret - length, result.Start);
        Assert.Equal(length, result.Length);
        Assert.Equal(opensAutomatically, result.OpensAutomatically);
        Assert.Equal(items.Select(i => new CompletionItem(i.Text, i.Kind)).ToList(), result.Items);
    }

    /// <summary>The objects whose columns a statement wants, for the text with the caret marker.</summary>
    /// <param name="marked">The text with the caret marker.</param>
    /// <param name="dialect">The dialect.</param>
    /// <returns>The objects.</returns>
    private static IReadOnlyList<SchemaObject> Wanted(string marked, SqlDialectKind dialect)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        return SqlCompletion.ColumnsWanted(marked.Remove(caret, 1), caret, dialect, CompletionSchemas.Sample());
    }

    /// <summary>A schema with the given names and objects, for the quoting tests. Its columns: <c>orders_x</c> has <c>order</c>, <c>Total Sum</c> and <c>Mixed</c>.</summary>
    /// <param name="schemas">The schemas.</param>
    /// <param name="searchPath">The search path.</param>
    /// <param name="objects">The objects, which include <c>orders_x</c>.</param>
    /// <returns>The schema information.</returns>
    private static SchemaInfo Quoting(string[] schemas, string[] searchPath, SchemaObject[] objects)
    {
        var names = new DbSchema(schemas, objects, [], searchPath, false);
        var columns = new SchemaColumns();
        columns.Request([OrdersX]);
        columns.Loaded(
            [OrdersX],
            new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>>
            {
                [OrdersX] = [new SchemaColumn("order", "integer", 1), new SchemaColumn("Total Sum", "integer", 2), new SchemaColumn("Mixed", "integer", 3)],
            });
        return new SchemaInfo(names, columns);
    }

    /// <summary>A table named <c>order</c>, a keyword, in <c>dbo</c>.</summary>
    private static readonly SchemaObject OrderTable = new("dbo", "order", SchemaObjectKind.Table);

    /// <summary>A table named <c>Items 2</c>, with a space, in <c>dbo</c>.</summary>
    private static readonly SchemaObject ItemsTable = new("dbo", "Items 2", SchemaObjectKind.Table);

    /// <summary>A table named <c>orders_x</c> in <c>dbo</c>, whose columns are loaded in the quoting tests.</summary>
    private static readonly SchemaObject OrdersX = new("dbo", "orders_x", SchemaObjectKind.Table);

    [Fact]
    public void A_member_of_an_alias_is_the_columns_of_its_table()
    {
        Expect(
            Complete("select o.| from orders o", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select o.| from orders o",
            0,
            opensAutomatically: true,
            ("customer_id", CompletionItemKind.Column),
            ("id", CompletionItemKind.Column),
            ("total", CompletionItemKind.Column));
    }

    [Fact]
    public void A_member_of_a_table_written_by_name_is_its_columns()
    {
        Expect(
            Complete("select orders.| from orders", SqlDialectKind.PostgreSql, CompletionSchemas.Sample()),
            "select orders.| from orders",
            0,
            opensAutomatically: true,
            ("customer_id", CompletionItemKind.Column),
            ("id", CompletionItemKind.Column),
            ("total", CompletionItemKind.Column));
    }

    [Fact]
    public void A_member_of_a_schema_is_its_tables_views_and_routines()
    {
        Expect(
            Complete("select dbo.|", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select dbo.|",
            0,
            opensAutomatically: true,
            ("customers", CompletionItemKind.Table),
            ("get_total", CompletionItemKind.Routine),
            ("orders", CompletionItemKind.Table),
            ("v_totals", CompletionItemKind.View));
    }

    [Fact]
    public void A_typed_word_after_a_schema_filters_its_members()
    {
        Expect(
            Complete("select dbo.o|", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select dbo.o|",
            1,
            opensAutomatically: true,
            ("orders", CompletionItemKind.Table));
    }

    [Fact]
    public void A_member_of_an_unloaded_view_is_nothing()
    {
        Assert.Null(Complete("select v.| from dbo.v_totals v", SqlDialectKind.SqlServer, CompletionSchemas.Sample()));
    }

    [Fact]
    public void A_member_of_a_CTE_is_nothing()
    {
        Assert.Null(Complete("with c as (select 1 x) select c.|", SqlDialectKind.SqlServer, CompletionSchemas.Sample()));
    }

    [Fact]
    public void A_member_of_a_subquery_alias_is_nothing()
    {
        Assert.Null(Complete("select s.| from (select 1 id) s", SqlDialectKind.SqlServer, CompletionSchemas.Sample()));
    }

    [Fact]
    public void A_member_of_a_member_two_dots_back_is_nothing()
    {
        Assert.Null(Complete("select dbo.orders.| from dbo.orders", SqlDialectKind.SqlServer, CompletionSchemas.Sample()));
    }

    [Fact]
    public void A_member_needs_a_schema()
    {
        Assert.Null(Complete("select o.| from orders o", SqlDialectKind.SqlServer, null));
    }

    [Fact]
    public void The_nearest_definition_before_the_caret_wins_when_an_alias_is_defined_twice()
    {
        // Both definitions follow the caret; customers is nearer.
        Expect(
            Complete("select o.| from customers o join orders o", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select o.| from customers o join orders o",
            0,
            opensAutomatically: true,
            ("id", CompletionItemKind.Column),
            ("name", CompletionItemKind.Column));
    }

    [Fact]
    public void The_nearest_definition_after_the_caret_wins_when_an_alias_is_defined_twice()
    {
        Expect(
            Complete("select 1 from customers o join orders o on o.|", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select 1 from customers o join orders o on o.|",
            0,
            opensAutomatically: true,
            ("customer_id", CompletionItemKind.Column),
            ("id", CompletionItemKind.Column),
            ("total", CompletionItemKind.Column));
    }

    [Fact]
    public void After_FROM_the_tables_and_views_of_the_search_path_and_the_schemas_are_offered()
    {
        Expect(
            Complete("select * from |", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select * from |",
            0,
            opensAutomatically: false,
            ("customers", CompletionItemKind.Table),
            ("dbo", CompletionItemKind.Schema),
            ("orders", CompletionItemKind.Table),
            ("sales", CompletionItemKind.Schema),
            ("v_totals", CompletionItemKind.View));
    }

    [Fact]
    public void A_typed_word_after_FROM_filters_the_tables()
    {
        Expect(
            Complete("select * from o|", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select * from o|",
            1,
            opensAutomatically: false,
            ("orders", CompletionItemKind.Table));
    }

    [Fact]
    public void After_a_comma_of_a_FROM_list_the_tables_are_offered()
    {
        Expect(
            Complete("select * from orders o, |", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select * from orders o, |",
            0,
            opensAutomatically: false,
            ("customers", CompletionItemKind.Table),
            ("dbo", CompletionItemKind.Schema),
            ("orders", CompletionItemKind.Table),
            ("sales", CompletionItemKind.Schema),
            ("v_totals", CompletionItemKind.View));
    }

    [Fact]
    public void After_a_comma_outside_a_FROM_list_nothing_is_offered_for_an_empty_word()
    {
        Assert.Null(Complete("select a, | from orders", SqlDialectKind.SqlServer, CompletionSchemas.Sample()));
    }

    [Fact]
    public void Elsewhere_the_vocabulary_the_loaded_columns_and_the_tables_of_the_search_path_are_offered_in_sorted_order()
    {
        // Items sort by their lower-case names ordinally, and "_" sorts before letters: customer_id before customers. "cursor" is before both.
        Expect(
            Complete("select cu| from orders o", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select cu| from orders o",
            2,
            opensAutomatically: true,
            ("cume_dist", CompletionItemKind.Function),
            ("current", CompletionItemKind.Keyword),
            ("current_date", CompletionItemKind.Keyword),
            ("current_time", CompletionItemKind.Keyword),
            ("current_timestamp", CompletionItemKind.Keyword),
            ("current_user", CompletionItemKind.Keyword),
            ("cursor", CompletionItemKind.Keyword),
            ("customer_id", CompletionItemKind.Column),
            ("customers", CompletionItemKind.Table));
    }

    [Fact]
    public void Vocabulary_items_are_upper_case_for_an_upper_case_word_and_schema_names_keep_their_case()
    {
        Expect(
            Complete("select CU| from orders o", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select CU| from orders o",
            2,
            opensAutomatically: true,
            ("CUME_DIST", CompletionItemKind.Function),
            ("CURRENT", CompletionItemKind.Keyword),
            ("CURRENT_DATE", CompletionItemKind.Keyword),
            ("CURRENT_TIME", CompletionItemKind.Keyword),
            ("CURRENT_TIMESTAMP", CompletionItemKind.Keyword),
            ("CURRENT_USER", CompletionItemKind.Keyword),
            ("CURSOR", CompletionItemKind.Keyword),
            ("customer_id", CompletionItemKind.Column),
            ("customers", CompletionItemKind.Table));
    }

    [Fact]
    public void An_alias_is_offered_quoted_as_the_dialect_quotes_it()
    {
        Expect(
            Complete("select my| from orders \"My Alias\"", SqlDialectKind.SqlServer, CompletionSchemas.Sample()),
            "select my| from orders \"My Alias\"",
            2,
            opensAutomatically: true,
            ("[My Alias]", CompletionItemKind.Alias));
    }

    [Fact]
    public void Without_a_schema_the_vocabulary_items_carry_their_kinds()
    {
        Expect(
            Complete("select cou|", SqlDialectKind.SqlServer, null),
            "select cou|",
            3,
            opensAutomatically: true,
            ("count", CompletionItemKind.Function),
            ("count_big", CompletionItemKind.Function));
    }

    [Fact]
    public void Placeholder_items_carry_the_kinds_of_their_sigil()
    {
        Expect(
            Complete("select {{.|", SqlDialectKind.SqlServer, null, "schema", "Owner", "alpha"),
            "select {{.|",
            0,
            opensAutomatically: true,
            ("alpha", CompletionItemKind.Variable),
            ("Owner", CompletionItemKind.Variable),
            ("schema", CompletionItemKind.Variable));

        Expect(
            Complete("{{@p}} {{@|", SqlDialectKind.PostgreSql, null),
            "{{@p}} {{@|",
            0,
            opensAutomatically: true,
            ("p", CompletionItemKind.Parameter));

        Expect(
            Complete("{{^|", SqlDialectKind.PostgreSql, null),
            "{{^|",
            0,
            opensAutomatically: true,
            ("now", CompletionItemKind.Keyword),
            ("true", CompletionItemKind.Keyword),
            ("false", CompletionItemKind.Keyword));
    }

    [Fact]
    public void Schema_names_that_need_quoting_are_quoted_on_SQL_Server()
    {
        SchemaInfo schema = Quoting(["dbo", "Sales Team", "order", "Users", "a]b"], [], [OrdersX]);

        Expect(
            Complete("select * from |", SqlDialectKind.SqlServer, schema),
            "select * from |",
            0,
            opensAutomatically: false,
            ("[a]]b]", CompletionItemKind.Schema),
            ("dbo", CompletionItemKind.Schema),
            ("[order]", CompletionItemKind.Schema),
            ("[Sales Team]", CompletionItemKind.Schema),
            ("Users", CompletionItemKind.Schema));
    }

    [Fact]
    public void Schema_names_that_need_quoting_are_quoted_on_PostgreSQL_including_upper_case()
    {
        SchemaInfo schema = Quoting(["dbo", "Sales Team", "order", "Users"], [], [OrdersX]);

        Expect(
            Complete("select * from |", SqlDialectKind.PostgreSql, schema),
            "select * from |",
            0,
            opensAutomatically: false,
            ("dbo", CompletionItemKind.Schema),
            ("\"order\"", CompletionItemKind.Schema),
            ("\"Sales Team\"", CompletionItemKind.Schema),
            ("\"Users\"", CompletionItemKind.Schema));
    }

    [Fact]
    public void Object_names_are_quoted_when_needed_on_PostgreSQL()
    {
        SchemaInfo schema = Quoting(["dbo"], ["dbo"], [OrderTable, ItemsTable, OrdersX]);

        Expect(
            Complete("select dbo.| from dbo.orders_x", SqlDialectKind.PostgreSql, schema),
            "select dbo.| from dbo.orders_x",
            0,
            opensAutomatically: true,
            ("\"Items 2\"", CompletionItemKind.Table),
            ("\"order\"", CompletionItemKind.Table),
            ("orders_x", CompletionItemKind.Table));
    }

    [Fact]
    public void Object_names_are_quoted_when_needed_on_SQL_Server()
    {
        SchemaInfo schema = Quoting(["dbo"], ["dbo"], [OrderTable, ItemsTable, OrdersX]);

        Expect(
            Complete("select dbo.| from dbo.orders_x", SqlDialectKind.SqlServer, schema),
            "select dbo.| from dbo.orders_x",
            0,
            opensAutomatically: true,
            ("[Items 2]", CompletionItemKind.Table),
            ("[order]", CompletionItemKind.Table),
            ("orders_x", CompletionItemKind.Table));
    }

    [Fact]
    public void Column_names_are_quoted_when_needed_on_PostgreSQL()
    {
        SchemaInfo schema = Quoting(["dbo"], ["dbo"], [OrdersX]);

        Expect(
            Complete("select orders_x.| from dbo.orders_x", SqlDialectKind.PostgreSql, schema),
            "select orders_x.| from dbo.orders_x",
            0,
            opensAutomatically: true,
            ("\"Mixed\"", CompletionItemKind.Column),
            ("\"order\"", CompletionItemKind.Column),
            ("\"Total Sum\"", CompletionItemKind.Column));
    }

    [Fact]
    public void Column_names_are_quoted_when_needed_on_SQL_Server()
    {
        SchemaInfo schema = Quoting(["dbo"], ["dbo"], [OrdersX]);

        Expect(
            Complete("select orders_x.| from dbo.orders_x", SqlDialectKind.SqlServer, schema),
            "select orders_x.| from dbo.orders_x",
            0,
            opensAutomatically: true,
            ("Mixed", CompletionItemKind.Column),
            ("[order]", CompletionItemKind.Column),
            ("[Total Sum]", CompletionItemKind.Column));
    }

    [Fact]
    public void ColumnsWanted_lists_the_unloaded_objects_of_the_statement_in_text_order()
    {
        Assert.Equal(
            new[] { CompletionSchemas.Invoices, CompletionSchemas.Totals },
            Wanted("select * from dbo.orders o join sales.invoices i on 1 = 1 join dbo.v_totals t on 1 = 1 join nope n on 1 = 1|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ColumnsWanted_is_empty_for_loaded_objects()
    {
        Assert.Empty(Wanted("select * from customers|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ColumnsWanted_resolves_a_bare_name_through_the_schemas()
    {
        Assert.Equal(new[] { CompletionSchemas.Invoices }, Wanted("select * from invoices|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ColumnsWanted_does_not_depend_on_the_lexical_state_at_the_caret()
    {
        Assert.Equal(new[] { CompletionSchemas.Invoices }, Wanted("select * from invoices -- x|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ColumnsWanted_lists_an_object_once_and_a_subquery_nothing()
    {
        Assert.Equal(new[] { CompletionSchemas.Invoices }, Wanted("select * from invoices a join invoices b on 1 = 1|", SqlDialectKind.SqlServer));
        Assert.Empty(Wanted("select * from (select 1) x|", SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ColumnsWanted_reads_only_the_statement_at_the_caret_and_quoted_names_on_PostgreSQL()
    {
        Assert.Equal(new[] { CompletionSchemas.Invoices }, Wanted("select * from dbo.orders; select * from \"sales\".\"invoices\"|", SqlDialectKind.PostgreSql));
    }
}
