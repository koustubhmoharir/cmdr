using Dbx.Core.Catalog;

namespace Dbx.Core.Tests;

/// <summary>
/// The primary key of a table from its details: the primary index with its directions, the outgoing primary key without them when there
/// is no primary index, and none otherwise. Incoming keys are never the table's own key.
/// </summary>
public sealed class CatalogPrimaryKeyTests
{
    private static readonly CatalogObjectRef Table = new("ptycheck", "orders");

    private static CatalogDetails Details(IReadOnlyList<CatalogIndex>? indexes, IReadOnlyList<CatalogKey>? keys) =>
        new(Table, [], null, indexes, keys, null);

    private static CatalogIndex Index(string name, bool? primary, params CatalogIndexColumn[] columns) =>
        new(name, null, null, primary, columns, [], null, null);

    private static CatalogKey Key(string name, CatalogKeyKind kind, bool incoming, params string[] columns) =>
        new(name, kind, columns, null, [], null, null, null, incoming);

    [Fact]
    public void ThePrimaryIndexGivesTheColumnsWithTheirDirections()
    {
        CatalogIndex primary = Index(
            "orders_pkey",
            true,
            new CatalogIndexColumn("customer_id", false),
            new CatalogIndexColumn("created", true),
            new CatalogIndexColumn("total", null));

        IReadOnlyList<CatalogKeyColumn> columns = CatalogPrimaryKey.Columns(Details([primary], null));

        Assert.Equal(
            [new CatalogKeyColumn("customer_id", false), new CatalogKeyColumn("created", true), new CatalogKeyColumn("total", null)],
            columns);
    }

    [Fact]
    public void TheFirstPrimaryIndexIsUsedWhenNonPrimaryIndexesComeFirst()
    {
        CatalogIndex other = Index("orders_customer", false, new CatalogIndexColumn("customer_id", true));
        CatalogIndex primary = Index("orders_pkey", true, new CatalogIndexColumn("id", null));

        IReadOnlyList<CatalogKeyColumn> columns = CatalogPrimaryKey.Columns(Details([other, primary], null));

        Assert.Equal([new CatalogKeyColumn("id", null)], columns);
    }

    [Fact]
    public void WithoutAPrimaryIndexTheOutgoingPrimaryKeyGivesTheOrderWithoutDirections()
    {
        CatalogKey key = Key("orders_pkey", CatalogKeyKind.PrimaryKey, false, "id", "line");

        IReadOnlyList<CatalogKeyColumn> columns = CatalogPrimaryKey.Columns(Details(null, [key]));

        Assert.Equal([new CatalogKeyColumn("id", null), new CatalogKeyColumn("line", null)], columns);
    }

    [Fact]
    public void APrimaryIndexTakesPrecedenceOverTheKey()
    {
        CatalogIndex primary = Index("orders_pkey", true, new CatalogIndexColumn("id", true));
        CatalogKey key = Key("orders_pkey", CatalogKeyKind.PrimaryKey, false, "id");

        IReadOnlyList<CatalogKeyColumn> columns = CatalogPrimaryKey.Columns(Details([primary], [key]));

        Assert.Equal([new CatalogKeyColumn("id", true)], columns);
    }

    [Fact]
    public void APrimaryIndexWithNoColumnsHidesTheKey()
    {
        CatalogIndex primary = Index("orders_pkey", true);
        CatalogKey key = Key("orders_pkey", CatalogKeyKind.PrimaryKey, false, "id");

        Assert.Empty(CatalogPrimaryKey.Columns(Details([primary], [key])));
    }

    [Fact]
    public void ATableWithNeitherGivesNoKey()
    {
        Assert.Empty(CatalogPrimaryKey.Columns(Details([], [])));
        Assert.Empty(CatalogPrimaryKey.Columns(Details(null, null)));
    }

    [Fact]
    public void IncomingPrimaryKeysAndOtherKindsAreIgnored()
    {
        CatalogKey incoming = Key("child_parent_fk", CatalogKeyKind.PrimaryKey, true, "parent_id");
        CatalogKey unique = Key("orders_code", CatalogKeyKind.Unique, false, "code");

        Assert.Empty(CatalogPrimaryKey.Columns(Details(null, [incoming, unique])));
    }

    [Fact]
    public void AnIncomingPrimaryKeyIsNotTakenWhenTheOutgoingOneFollows()
    {
        CatalogKey incoming = Key("child_pkey", CatalogKeyKind.PrimaryKey, true, "child_id");
        CatalogKey outgoing = Key("orders_pkey", CatalogKeyKind.PrimaryKey, false, "id");

        Assert.Equal([new CatalogKeyColumn("id", null)], CatalogPrimaryKey.Columns(Details(null, [incoming, outgoing])));
    }
}
