using Dbx.Core.Catalog;
using Dbx.Core.Language;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests;

/// <summary>
/// The statements that the catalog's details give: the exact texts for PostgreSQL and SQL Server, the key and generated columns, the
/// tables without a primary key, the alias rules, the null dialect, and the escaping of <c>{{</c> for the template.
/// </summary>
public sealed class StatementScriptsTests
{
    private static readonly CatalogObjectRef Orders = new("ptycheck", "orders");

    private static CatalogColumn Column(int ordinal, string name, string type, bool? nullable, string? defaultExpression = null, string? generation = null) =>
        new(ordinal, name, type, nullable, defaultExpression, generation, null, []);

    private static CatalogIndex PrimaryIndex(params CatalogIndexColumn[] columns) =>
        new("orders_pkey", null, true, true, columns, [], null, null);

    /// <summary>
    /// The orders table: an identity id (the primary key), a not null customer, a nullable total and a created time with a default.
    /// </summary>
    private static CatalogDetails OrdersDetails(bool withKey = true) => new(
        Orders,
        [],
        [
            Column(1, "id", "bigint", false, generation: "identity"),
            Column(2, "customer_id", "integer", false),
            Column(3, "total", "numeric(12,2)", true),
            Column(4, "created", "timestamp with time zone", true, "now()"),
        ],
        withKey ? [PrimaryIndex(new CatalogIndexColumn("id", false))] : [],
        [],
        null);

    private static string Lines(params string[] lines) => string.Join("\n", lines);

    [Fact]
    public void SelectOfOrdersInPostgreSql()
    {
        string text = StatementScripts.Select(OrdersDetails(), SqlDialectKind.PostgreSql);

        Assert.Equal(
            Lines(
                "select",
                "    o.id,",
                "    o.customer_id,",
                "    o.total,",
                "    o.created",
                "from ptycheck.orders o",
                "-- where",
                "--     o.id = null",
                "-- order by",
                "--     o.id"),
            text);
    }

    [Fact]
    public void InsertOfOrdersInPostgreSqlLeavesOutTheGeneratedColumn()
    {
        string text = StatementScripts.Insert(OrdersDetails(), SqlDialectKind.PostgreSql);

        Assert.Equal(
            Lines(
                "insert into ptycheck.orders (",
                "    customer_id,",
                "    total,",
                "    created",
                ") values (",
                "    null, -- customer_id integer not null",
                "    null, -- total numeric(12,2)",
                "    null  -- created timestamp with time zone default now()",
                ")"),
            text);
    }

    [Fact]
    public void UpdateOfOrdersInPostgreSqlSetsTheNonKeyColumnsAligned()
    {
        string text = StatementScripts.Update(OrdersDetails(), SqlDialectKind.PostgreSql);

        Assert.Equal(
            Lines(
                "update ptycheck.orders",
                "set",
                "    customer_id = null, -- integer not null",
                "    total = null,       -- numeric(12,2)",
                "    created = null      -- timestamp with time zone default now()",
                "where",
                "    id = null -- bigint"),
            text);
    }

    [Fact]
    public void DeleteOfOrdersInPostgreSql()
    {
        string text = StatementScripts.Delete(OrdersDetails(), SqlDialectKind.PostgreSql);

        Assert.Equal(
            Lines(
                "delete from ptycheck.orders",
                "where",
                "    id = null -- bigint"),
            text);
    }

    [Fact]
    public void SqlServerQuotesAKeywordColumnAndKeepsTheSchema()
    {
        var details = new CatalogDetails(
            new CatalogObjectRef("dbo", "orders"),
            [],
            [
                Column(1, "id", "bigint", false, generation: "identity"),
                Column(2, "order", "int", false),
            ],
            [PrimaryIndex(new CatalogIndexColumn("id", false))],
            [],
            null);

        Assert.Equal(
            Lines(
                "select",
                "    o.id,",
                "    o.[order]",
                "from dbo.orders o",
                "-- where",
                "--     o.id = null",
                "-- order by",
                "--     o.id"),
            StatementScripts.Select(details, SqlDialectKind.SqlServer));
        Assert.Equal(
            Lines(
                "insert into dbo.orders (",
                "    [order]",
                ") values (",
                "    null  -- order int not null",
                ")"),
            StatementScripts.Insert(details, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void CompositeKeyWithADescendingColumn()
    {
        var details = new CatalogDetails(
            new CatalogObjectRef("ptycheck", "line_items"),
            [],
            [
                Column(1, "tenant_id", "integer", false),
                Column(2, "created", "timestamp with time zone", false),
                Column(3, "qty", "integer", true),
            ],
            [PrimaryIndex(new CatalogIndexColumn("tenant_id", false), new CatalogIndexColumn("created", true))],
            [],
            null);

        Assert.Equal(
            Lines(
                "select",
                "    li.tenant_id,",
                "    li.created,",
                "    li.qty",
                "from ptycheck.line_items li",
                "-- where",
                "--     li.tenant_id = null",
                "--     and li.created = null",
                "-- order by",
                "--     li.tenant_id, li.created desc"),
            StatementScripts.Select(details, SqlDialectKind.PostgreSql));
        Assert.Equal(
            Lines(
                "update ptycheck.line_items",
                "set",
                "    qty = null -- integer",
                "where",
                "    tenant_id = null   -- integer",
                "    and created = null -- timestamp with time zone"),
            StatementScripts.Update(details, SqlDialectKind.PostgreSql));
        Assert.Equal(
            Lines(
                "delete from ptycheck.line_items",
                "where",
                "    tenant_id = null   -- integer",
                "    and created = null -- timestamp with time zone"),
            StatementScripts.Delete(details, SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void SelectUpdateAndDeleteWithoutAPrimaryKey()
    {
        CatalogDetails details = OrdersDetails(withKey: false);

        Assert.Equal(
            Lines(
                "select",
                "    o.id,",
                "    o.customer_id,",
                "    o.total,",
                "    o.created",
                "from ptycheck.orders o"),
            StatementScripts.Select(details, SqlDialectKind.PostgreSql));
        Assert.Equal(
            Lines(
                "update ptycheck.orders",
                "set",
                "    customer_id = null, -- integer not null",
                "    total = null,       -- numeric(12,2)",
                "    created = null      -- timestamp with time zone default now()",
                "where",
                "    1 = 0 -- no primary key: write the condition"),
            StatementScripts.Update(details, SqlDialectKind.PostgreSql));
        Assert.Equal(
            Lines(
                "delete from ptycheck.orders",
                "where",
                "    1 = 0 -- no primary key: write the condition"),
            StatementScripts.Delete(details, SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void UpdateWithNoSettableColumnStillEmitsTheStatement()
    {
        var details = new CatalogDetails(
            Orders,
            [],
            [Column(1, "id", "bigint", false, generation: "identity")],
            [PrimaryIndex(new CatalogIndexColumn("id", false))],
            [],
            null);

        Assert.Equal(
            Lines(
                "update ptycheck.orders",
                "set",
                "    -- no column to set",
                "where",
                "    id = null -- bigint"),
            StatementScripts.Update(details, SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void InsertOfAllGeneratedColumnsUsesDefaultValues()
    {
        var details = new CatalogDetails(
            Orders,
            [],
            [
                Column(1, "id", "bigint", false, generation: "identity"),
                Column(2, "total", "numeric(12,2)", true, generation: "computed"),
            ],
            [],
            [],
            null);

        Assert.Equal("insert into ptycheck.orders default values", StatementScripts.Insert(details, SqlDialectKind.PostgreSql));
    }

    [Theory]
    [InlineData("orders", "o")]
    [InlineData("order_items", "oi")]
    [InlineData("OrderItems", "oi")]
    [InlineData("ORDERS", "o")]
    [InlineData("HTTPRequests", "hr")]
    [InlineData("sales-2024 data", "s2d")]
    [InlineData("as_of", "ao")]
    [InlineData("a_s", "t")]
    [InlineData("2024_sales", "t")]
    [InlineData("_", "t")]
    public void TheAliasIsTheInitialsOfTheTableName(string table, string alias)
    {
        var details = new CatalogDetails(new CatalogObjectRef(null, table), [], [Column(1, "id", "bigint", false)], [], [], null);

        string fromLine = StatementScripts.Select(details, SqlDialectKind.PostgreSql).Split('\n').Single(line => line.StartsWith("from ", StringComparison.Ordinal));

        Assert.EndsWith(" " + alias, fromLine, StringComparison.Ordinal);
    }

    [Fact]
    public void NullDialectQuotesOnlyWhatIsNotAPlainWord()
    {
        var details = new CatalogDetails(
            new CatalogObjectRef(null, "order_items"),
            [],
            [
                Column(1, "order", "int", true),
                Column(2, "a b", "text", true),
            ],
            [],
            [],
            null);

        Assert.Equal(
            Lines(
                "select",
                "    oi.order,",
                "    oi.\"a b\"",
                "from order_items oi"),
            StatementScripts.Select(details, null));
    }

    [Fact]
    public void ColumnsThatTheCatalogDoesNotListAreRejected()
    {
        var details = new CatalogDetails(Orders, [], null, [], [], null);

        Assert.Throws<ArgumentException>(() => StatementScripts.Select(details, SqlDialectKind.PostgreSql));
        Assert.Throws<ArgumentException>(() => StatementScripts.Insert(details, SqlDialectKind.PostgreSql));
        Assert.Throws<ArgumentException>(() => StatementScripts.Update(details, SqlDialectKind.PostgreSql));
        Assert.Throws<ArgumentException>(() => StatementScripts.Delete(details, SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void DoubleBracesInNamesAndDefaultsAreEscapedForTheTemplate()
    {
        var details = new CatalogDetails(
            Orders,
            [],
            [Column(1, "a{{b", "text", false, "'x{{y}}'")],
            [],
            [],
            null);

        string text = StatementScripts.Insert(details, SqlDialectKind.PostgreSql);

        string expected = Lines(
            "insert into ptycheck.orders (",
            "    \"a{{b\"",
            ") values (",
            "    null  -- a{{b text not null default 'x{{y}}'",
            ")");
        Assert.Contains("\"a\\{{b\"", text, StringComparison.Ordinal);
        SqlTemplate template = SqlTemplate.Parse(text);
        Assert.Equal(expected, template.Render(PostgresDialect.Instance, new Dictionary<string, string>()).Sql);
    }
}
