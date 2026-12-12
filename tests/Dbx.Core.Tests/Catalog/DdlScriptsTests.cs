using Dbx.Core.Catalog;
using Dbx.Core.Language;

namespace Dbx.Core.Tests.Catalog;

public sealed class DdlScriptsTests
{
    private static readonly CatalogIndex Index = new("ix_amount", "NONCLUSTERED", true, false,
        [new("amount", true), new("item_id", false)], ["memo_text"], "amount > 0", true);

    private static readonly CatalogDetails Table = new(new("sales", "items"), [],
        [new(1, "item_id", "int", false, null, null, null, []),
         new(2, "amount", "int", false, null, null, null, []),
         new(3, "memo_text", "varchar(25)", true, null, null, null, [])],
        [Index], [], null);

    [Fact]
    public void SqlServer_preserves_index_attributes_and_primary_key_order()
    {
        var primary = Index with { Name = "pk_items", Primary = true, Includes = [], Filter = null, Disabled = false };
        var details = Table with { Indexes = [primary, Index] };
        Assert.Equal(Index, Assert.Single(DdlScripts.StandaloneIndexes(details)));
        string sql = DdlScripts.RecreateIndex(details, SqlDialectKind.SqlServer, Index);
        Assert.Contains("drop index ix_amount on sales.items;", sql);
        Assert.Contains("create unique nonclustered index ix_amount on sales.items (amount desc, item_id)", sql);
        Assert.Contains("include (memo_text)", sql);
        Assert.Contains("where amount > 0;", sql);
        Assert.Contains("alter index ix_amount on sales.items disable;", sql);
        string key = DdlScripts.RecreatePrimaryKey(details, SqlDialectKind.SqlServer);
        Assert.Contains("drop constraint pk_items;", key);
        Assert.Contains("add constraint pk_items primary key nonclustered (amount desc, item_id);", key);
    }

    [Fact]
    public void Postgres_uses_native_expression_and_excludes_constraint_indexes()
    {
        const string definition = "CREATE UNIQUE INDEX ix_amount ON sales.items USING btree (lower(memo_text)) WHERE (amount > 0)";
        var index = Index with { CreateSql = definition, Disabled = false };
        var unique = new CatalogKey("uq_items", CatalogKeyKind.Unique, ["item_id"], null, [], null, null, null, false)
            { ConstraintSql = "UNIQUE (item_id) DEFERRABLE" };
        var owned = index with { Name = unique.Name };
        var details = Table with { Indexes = [index, owned], Keys = [unique] };
        Assert.Equal(index, Assert.Single(DdlScripts.StandaloneIndexes(details)));
        Assert.Throws<NotSupportedException>(() => DdlScripts.RecreateIndex(details, SqlDialectKind.PostgreSql, owned));
        Assert.Equal("drop index sales.ix_amount;\n\n" + definition + ";", DdlScripts.RecreateIndex(details, SqlDialectKind.PostgreSql, index));
        string sql = DdlScripts.RecreateTable(details, SqlDialectKind.PostgreSql);
        Assert.Contains("constraint uq_items UNIQUE (item_id) DEFERRABLE", sql);
        Assert.Contains(definition, sql);
    }

    [Fact]
    public void Table_script_leaves_referencing_tables_alone()
    {
        var fk = new CatalogKey("fk_items", CatalogKeyKind.ForeignKey, ["item_id"], new("sales", "products"),
            ["product_id"], OnDelete: "cascade", OnUpdate: null, Definition: null, Incoming: false);
        var details = Table with { Keys = [fk, fk with { Name = "fk_incoming", Incoming = true }] };
        string sql = DdlScripts.RecreateTable(details, SqlDialectKind.SqlServer);
        Assert.Contains("WARNING", sql);
        Assert.Contains("add constraint fk_items foreign key (item_id) references sales.products (product_id) on delete cascade;", sql);
        Assert.DoesNotContain("fk_incoming", sql);
    }

    [Fact]
    public void Missing_or_unsupported_definitions_cannot_produce_partial_scripts()
    {
        Assert.Throws<NotSupportedException>(() => DdlScripts.RecreatePrimaryKey(Table, SqlDialectKind.SqlServer));
        Assert.Throws<NotSupportedException>(() => DdlScripts.RecreateTable(Table with { Keys = null }, SqlDialectKind.SqlServer));
        Assert.Throws<NotSupportedException>(() => DdlScripts.RecreateTable(Table with { Indexes = [Index with { Kind = "XML" }] }, SqlDialectKind.SqlServer));
        Assert.Throws<NotSupportedException>(() => DdlScripts.RecreateTable(Table with { TableDdlUnavailable = "Inherited table" }, SqlDialectKind.PostgreSql));
    }
}
