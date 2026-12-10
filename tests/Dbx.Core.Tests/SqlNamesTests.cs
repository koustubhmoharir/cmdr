using Dbx.Core.Language;

namespace Dbx.Core.Tests;

/// <summary>
/// The spelling of a name in SQL: a plain word stays as it is, and any other name is quoted with the dialect's quoting, with the quote
/// characters inside it doubled. A null dialect quotes only what is not a plain word, in ANSI double quotes.
/// </summary>
public sealed class SqlNamesTests
{
    [Theory]
    [InlineData("orders")]
    [InlineData("_staging")]
    [InlineData("customer_id")]
    [InlineData("col2")]
    public void APlainWordStaysAsItIsInEveryDialect(string name)
    {
        Assert.Equal(name, SqlNames.Identifier(name, SqlDialectKind.PostgreSql));
        Assert.Equal(name, SqlNames.Identifier(name, SqlDialectKind.SqlServer));
        Assert.Equal(name, SqlNames.Identifier(name, null));
    }

    [Theory]
    [InlineData("order", "\"order\"", "[order]")]
    [InlineData("ORDER", "\"ORDER\"", "[ORDER]")]
    [InlineData("select", "\"select\"", "[select]")]
    public void AKeywordIsQuotedInTheDialectsThatReserveIt(string name, string postgres, string sqlServer)
    {
        Assert.Equal(postgres, SqlNames.Identifier(name, SqlDialectKind.PostgreSql));
        Assert.Equal(sqlServer, SqlNames.Identifier(name, SqlDialectKind.SqlServer));
    }

    [Fact]
    public void ANullDialectDoesNotCheckKeywords()
    {
        Assert.Equal("order", SqlNames.Identifier("order", null));
    }

    [Fact]
    public void AnUpperCaseNameIsQuotedOnPostgreSqlOnly()
    {
        Assert.Equal("\"Orders\"", SqlNames.Identifier("Orders", SqlDialectKind.PostgreSql));
        Assert.Equal("Orders", SqlNames.Identifier("Orders", SqlDialectKind.SqlServer));
        Assert.Equal("Orders", SqlNames.Identifier("Orders", null));
    }

    [Theory]
    [InlineData("first name", "\"first name\"", "[first name]")]
    [InlineData("first-name", "\"first-name\"", "[first-name]")]
    [InlineData("1st", "\"1st\"", "[1st]")]
    [InlineData("", "\"\"", "[]")]
    public void ANameWithOtherCharactersIsQuoted(string name, string postgres, string sqlServer)
    {
        Assert.Equal(postgres, SqlNames.Identifier(name, SqlDialectKind.PostgreSql));
        Assert.Equal(sqlServer, SqlNames.Identifier(name, SqlDialectKind.SqlServer));
        Assert.Equal(postgres, SqlNames.Identifier(name, null));
    }

    [Fact]
    public void AQuoteCharacterInsideTheNameIsDoubledForEachDialect()
    {
        Assert.Equal("\"a\"\"b\"", SqlNames.Identifier("a\"b", SqlDialectKind.PostgreSql));
        Assert.Equal("[a\"b]", SqlNames.Identifier("a\"b", SqlDialectKind.SqlServer));
        Assert.Equal("\"a\"\"b\"", SqlNames.Identifier("a\"b", null));
    }

    [Fact]
    public void ABracketInsideTheNameIsDoubledOnSqlServer()
    {
        Assert.Equal("[a]]b]", SqlNames.Identifier("a]b", SqlDialectKind.SqlServer));
        Assert.Equal("\"a]b\"", SqlNames.Identifier("a]b", SqlDialectKind.PostgreSql));
    }

    [Fact]
    public void ANullNameIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => SqlNames.Identifier(null!, SqlDialectKind.PostgreSql));
    }
}
