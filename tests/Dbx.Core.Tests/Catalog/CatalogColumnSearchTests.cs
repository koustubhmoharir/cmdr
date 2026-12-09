using Dbx.Core.Catalog;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The pure parts of the column search: the order and the cap of its result, and the LIKE pattern the catalogs bind for the text (the
/// expected values are written out by hand, not computed the way the code computes them).
/// </summary>
public sealed class CatalogColumnSearchTests
{
    [Fact]
    public void The_matches_are_in_listing_order_whatever_the_order_they_were_read_in()
    {
        var columns = new Dictionary<CatalogObjectRef, List<string>>
        {
            [new CatalogObjectRef("sales", "orders")] = ["id"],
            [new CatalogObjectRef("Archive", "Old")] = ["code"],
            [new CatalogObjectRef(null, "loose")] = ["name"],
            [new CatalogObjectRef("sales", "Customers")] = ["email", "name"],
        };

        CatalogColumnSearch result = CatalogColumnSearch.Of(columns, 10);

        Assert.False(result.Capped);
        Assert.Equal(
            [(null, "loose"), ("Archive", "Old"), ("sales", "Customers"), ("sales", "orders")],
            result.Matches.Select(match => (match.Ref.Schema, match.Ref.Name)));
        Assert.Equal(["email", "name"], result.Matches[2].Columns);
    }

    [Fact]
    public void A_cap_keeps_the_first_objects_in_listing_order_and_says_so()
    {
        var columns = new Dictionary<CatalogObjectRef, List<string>>
        {
            [new CatalogObjectRef("s", "b")] = ["x"],
            [new CatalogObjectRef("s", "a")] = ["x"],
            [new CatalogObjectRef("s", "c")] = ["x"],
        };

        CatalogColumnSearch result = CatalogColumnSearch.Of(columns, 2);

        Assert.True(result.Capped);
        Assert.Equal(["a", "b"], result.Matches.Select(match => match.Ref.Name));
    }

    [Fact]
    public void A_cap_equal_to_the_matches_is_not_capped()
    {
        var columns = new Dictionary<CatalogObjectRef, List<string>> { [new CatalogObjectRef("s", "a")] = ["x"] };

        CatalogColumnSearch result = CatalogColumnSearch.Of(columns, 1);

        Assert.False(result.Capped);
        Assert.Single(result.Matches);
    }

    [Fact]
    public async Task The_generic_catalog_has_no_column_search_and_refuses_one_before_it_reads_anything()
    {
        Assert.False(new GenericCatalog().Capabilities.HasFlag(CatalogCapabilities.ColumnSearch));
        await Assert.ThrowsAsync<NotSupportedException>(() => new GenericCatalog().SearchColumnsAsync(null!, "x", 10, CancellationToken.None));
    }

    [Fact]
    public void PostgreSQL_contains_pattern_escapes_the_wildcards_and_the_backslash_and_has_no_clause()
    {
        // a % _ \ b : the % and _ and \ get a backslash; the pattern has a % on both sides and no quotes or escape clause.
        string pattern = PostgresDialect.Instance.MakeLikePattern("a%_\\b", LikePattern.Contains, quotesAndEscapeChar: false);

        Assert.Equal("%a\\%\\_\\\\b%", pattern);
    }

    [Fact]
    public void SQL_Server_contains_pattern_also_escapes_the_brackets()
    {
        // a [ b ] ' : the brackets get a backslash too, and a bound value keeps the single quote as it is.
        string pattern = SqlServerDialect.Instance.MakeLikePattern("a[b]'", LikePattern.Contains, quotesAndEscapeChar: false);

        Assert.Equal("%a\\[b\\]'%", pattern);
    }
}
