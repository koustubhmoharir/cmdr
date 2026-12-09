using Dbx.Core.Catalog;
using Dbx.Core.Providers;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The pure parts of the PostgreSQL catalog: the words of the foreign key actions, the generation text of a column, the kind of a
/// relation, and which catalog a provider gets. No database is needed.
/// </summary>
public sealed class PostgresCatalogMappingTests
{
    [Theory]
    [InlineData("a", "NO ACTION")]
    [InlineData("r", "RESTRICT")]
    [InlineData("c", "CASCADE")]
    [InlineData("n", "SET NULL")]
    [InlineData("d", "SET DEFAULT")]
    public void Foreign_key_action_codes_are_the_words_of_the_action(string code, string word)
    {
        Assert.Equal(word, PostgresCatalog.ActionWord(code));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("C")]
    [InlineData("")]
    public void An_unknown_action_code_has_no_word(string code)
    {
        Assert.Null(PostgresCatalog.ActionWord(code));
    }

    [Fact]
    public void An_identity_column_says_always_or_by_default()
    {
        Assert.Equal("identity always", PostgresCatalog.GenerationOf("a", false, null));
        Assert.Equal("identity by default", PostgresCatalog.GenerationOf("d", false, null));
    }

    [Fact]
    public void A_stored_generated_column_gives_its_expression()
    {
        Assert.Equal("generated: (a + b)", PostgresCatalog.GenerationOf(string.Empty, true, "(a + b)"));
        Assert.Equal("generated", PostgresCatalog.GenerationOf(string.Empty, true, null));
    }

    [Fact]
    public void A_serial_column_or_a_plain_default_has_no_generation()
    {
        Assert.Null(PostgresCatalog.GenerationOf(string.Empty, false, null));
    }

    [Theory]
    [InlineData("r", CatalogObjectKind.Table)]
    [InlineData("p", CatalogObjectKind.PartitionedTable)]
    [InlineData("v", CatalogObjectKind.View)]
    [InlineData("m", CatalogObjectKind.MaterializedView)]
    [InlineData("f", CatalogObjectKind.ForeignTable)]
    public void Each_relation_kind_is_its_object_kind(string relkind, CatalogObjectKind kind)
    {
        Assert.Equal(kind, PostgresCatalog.KindOf(relkind));
    }

    [Fact]
    public void A_relation_kind_the_listing_does_not_ask_for_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => PostgresCatalog.KindOf("i"));
    }

    [Fact]
    public void PostgreSQL_has_the_metadata_row_estimate_and_view_definition_capabilities()
    {
        Assert.Equal(
            CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch,
            new PostgresCatalog().Capabilities);
    }

    [Fact]
    public void The_catalog_of_PostgreSQL_is_the_PostgreSQL_catalog_and_other_providers_get_the_generic_one()
    {
        Assert.IsType<PostgresCatalog>(ObjectCatalogs.For(KnownProviders.PostgreSql));
        Assert.IsType<GenericCatalog>(ObjectCatalogs.For(KnownProviders.PostgreSql with { InvariantName = "Some.Other.Provider" }));
    }
}
