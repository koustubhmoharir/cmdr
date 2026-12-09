using Dbx.Core.Catalog;
using Dbx.Core.Providers;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The pure parts of the SQL Server catalog: the type text of a column, its generation text, the words of the foreign key actions, the
/// collation shown for a column, the text of an extended property value, and the kind of an object. The expected texts are the ones SQL
/// Server's own type and value names give. No database is needed.
/// </summary>
public sealed class SqlServerCatalogMappingTests
{
    [Theory]
    [InlineData(0, "NO ACTION")]
    [InlineData(1, "CASCADE")]
    [InlineData(2, "SET NULL")]
    [InlineData(3, "SET DEFAULT")]
    public void Foreign_key_action_codes_are_the_words_of_the_action(int code, string word)
    {
        Assert.Equal(word, SqlServerCatalog.ActionWord(code));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(-1)]
    public void An_unknown_action_code_has_no_word(int code)
    {
        Assert.Null(SqlServerCatalog.ActionWord(code));
    }

    [Theory]
    [InlineData("nvarchar", 100, "nvarchar(50)")]
    [InlineData("nchar", 10, "nchar(5)")]
    [InlineData("nvarchar", -1, "nvarchar(max)")]
    [InlineData("varchar", 20, "varchar(20)")]
    [InlineData("char", 3, "char(3)")]
    [InlineData("varchar", -1, "varchar(max)")]
    [InlineData("varbinary", -1, "varbinary(max)")]
    [InlineData("binary", 16, "binary(16)")]
    [InlineData("int", 4, "int")]
    [InlineData("float", 8, "float")]
    [InlineData("xml", -1, "xml")]
    public void A_character_or_binary_type_has_its_length_or_max_and_a_national_type_its_characters(string type, int maxLength, string text)
    {
        Assert.Equal(text, SqlServerCatalog.TypeText(type, false, null, maxLength, 0, 0));
    }

    [Theory]
    [InlineData("decimal", 10, 2, "decimal(10,2)")]
    [InlineData("numeric", 18, 0, "numeric(18,0)")]
    [InlineData("datetime2", 27, 7, "datetime2(7)")]
    [InlineData("datetimeoffset", 34, 3, "datetimeoffset(3)")]
    [InlineData("time", 16, 0, "time(0)")]
    public void A_numeric_or_date_type_has_its_precision_or_fractional_scale(string type, int precision, int scale, string text)
    {
        Assert.Equal(text, SqlServerCatalog.TypeText(type, false, null, -1, precision, scale));
    }

    [Theory]
    [InlineData("timestamp")]
    [InlineData("rowversion")]
    public void A_timestamp_or_rowversion_column_is_a_rowversion(string type)
    {
        Assert.Equal("rowversion", SqlServerCatalog.TypeText(type, false, null, 8, 0, 0));
    }

    [Fact]
    public void A_user_defined_type_is_its_bracketed_schema_and_name()
    {
        Assert.Equal("[dbo].[Money2]", SqlServerCatalog.TypeText("Money2", true, "dbo", 8, 19, 4));
        Assert.Equal("[Money2]", SqlServerCatalog.TypeText("Money2", true, null, 8, 19, 4));
        Assert.Equal("[dbo].[a]]b]", SqlServerCatalog.TypeText("a]b", true, "dbo", 8, 0, 0));
    }

    [Fact]
    public void An_identity_column_says_its_seed_and_increment()
    {
        Assert.Equal("identity(1,1)", SqlServerCatalog.GenerationOf("1", "1", false, null, false, "int"));
        Assert.Equal("identity(-5,10)", SqlServerCatalog.GenerationOf("-5", "10", false, null, false, "int"));
    }

    [Fact]
    public void A_computed_column_gives_its_expression_and_says_when_it_is_persisted()
    {
        Assert.Equal("computed: ([a]+[b])", SqlServerCatalog.GenerationOf(null, null, true, "([a]+[b])", false, "int"));
        Assert.Equal("computed persisted: ([a]*[b])", SqlServerCatalog.GenerationOf(null, null, true, "([a]*[b])", true, "int"));
    }

    [Fact]
    public void A_timestamp_or_rowversion_column_is_a_rowversion_generation()
    {
        Assert.Equal("rowversion", SqlServerCatalog.GenerationOf(null, null, false, null, false, "timestamp"));
        Assert.Equal("rowversion", SqlServerCatalog.GenerationOf(null, null, false, null, false, "rowversion"));
    }

    [Fact]
    public void A_plain_column_has_no_generation()
    {
        Assert.Null(SqlServerCatalog.GenerationOf(null, null, false, null, false, "int"));
    }

    [Fact]
    public void A_column_in_the_database_default_collation_has_no_collation_shown()
    {
        Assert.Null(SqlServerCatalog.CollationOf("Latin1_General_CI_AS", "Latin1_General_CI_AS"));
        Assert.Null(SqlServerCatalog.CollationOf("latin1_general_ci_as", "Latin1_General_CI_AS"));
    }

    [Fact]
    public void A_column_in_another_collation_shows_it_and_a_column_with_none_shows_nothing()
    {
        Assert.Equal("Latin1_General_CS_AS", SqlServerCatalog.CollationOf("Latin1_General_CS_AS", "Latin1_General_CI_AS"));
        Assert.Null(SqlServerCatalog.CollationOf(null, "Latin1_General_CI_AS"));
    }

    [Fact]
    public void A_null_extended_property_value_is_the_empty_text()
    {
        Assert.Equal(string.Empty, SqlServerCatalog.PropertyText(null));
        Assert.Equal(string.Empty, SqlServerCatalog.PropertyText(DBNull.Value));
    }

    [Fact]
    public void A_string_property_value_is_the_text_as_it_is_with_its_line_breaks()
    {
        Assert.Equal("first line\nsecond\tline", SqlServerCatalog.PropertyText("first line\nsecond\tline"));
    }

    [Theory]
    [InlineData(42, "42")]
    [InlineData(-7, "-7")]
    [InlineData(9_000_000_000L, "9000000000")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    [InlineData(2.5, "2.5")]
    public void Numeric_and_boolean_property_values_are_their_invariant_text(object value, string text)
    {
        Assert.Equal(text, SqlServerCatalog.PropertyText(value));
    }

    [Fact]
    public void A_decimal_property_value_keeps_its_scale()
    {
        Assert.Equal("1.50", SqlServerCatalog.PropertyText(1.50m));
    }

    [Fact]
    public void A_date_and_time_property_value_is_the_text_of_its_value()
    {
        Assert.Equal("2026-01-02 03:04:05", SqlServerCatalog.PropertyText(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)));
        Assert.Equal("13:05:09", SqlServerCatalog.PropertyText(new TimeSpan(0, 13, 5, 9)));
    }

    [Fact]
    public void A_unique_identifier_property_value_is_its_lower_case_text()
    {
        Assert.Equal(
            "12345678-1234-1234-1234-123456789abc",
            SqlServerCatalog.PropertyText(Guid.Parse("12345678-1234-1234-1234-123456789ABC")));
    }

    [Fact]
    public void A_binary_property_value_is_all_its_bytes_in_hex_and_is_not_shortened()
    {
        Assert.Equal("0x0AFF", SqlServerCatalog.PropertyText(new byte[] { 0x0A, 0xFF }));
        Assert.Equal("0x", SqlServerCatalog.PropertyText(Array.Empty<byte>()));
        Assert.Equal("0x" + new string('0', 140), SqlServerCatalog.PropertyText(new byte[70]));
    }

    [Theory]
    [InlineData("U", CatalogObjectKind.Table)]
    [InlineData("V", CatalogObjectKind.View)]
    public void Each_object_type_is_its_object_kind(string type, CatalogObjectKind kind)
    {
        Assert.Equal(kind, SqlServerCatalog.KindOf(type));
    }

    [Fact]
    public void An_object_type_the_listing_does_not_ask_for_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerCatalog.KindOf("P"));
    }

    [Fact]
    public void SQL_Server_has_the_metadata_row_estimate_and_view_definition_capabilities()
    {
        Assert.Equal(
            CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch,
            new SqlServerCatalog().Capabilities);
    }

    [Fact]
    public void The_catalog_of_SQL_Server_is_the_SQL_Server_catalog_and_an_unknown_provider_gets_the_generic_one()
    {
        Assert.IsType<SqlServerCatalog>(ObjectCatalogs.For(KnownProviders.SqlServer));
        Assert.IsType<GenericCatalog>(ObjectCatalogs.For(KnownProviders.SqlServer with { InvariantName = "Some.Other.Provider" }));
    }
}
