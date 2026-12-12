using Dbx.Core.Language;
using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Language;

public sealed class SqlDefinitionTests
{
    private static readonly SchemaInfo Schema = new(new DbSchema(["sales", "archive"],
        [new("sales", "orders", SchemaObjectKind.Table), new("archive", "orders", SchemaObjectKind.Table),
         new("sales", "open orders", SchemaObjectKind.View)], [], ["sales"], false), new SchemaColumns());

    [Theory]
    [InlineData("select * from orders|", "sales", "orders")]
    [InlineData("select or|ders.id from orders", "sales", "orders")]
    [InlineData("select * from arch|ive.orders", "archive", "orders")]
    [InlineData("select archive.or|ders.id", "archive", "orders")]
    [InlineData("select * from \"sales\".\"open |orders\"", "sales", "open orders")]
    [InlineData("select * from [sales].[|open orders]", "sales", "open orders", SqlDialectKind.SqlServer)]
    public void Resolves_the_identifier_at_the_caret(string sql, string owner, string name, SqlDialectKind dialect = SqlDialectKind.PostgreSql)
    {
        var obj = SqlDefinition.At(sql.Replace("|", ""), sql.IndexOf('|'), dialect, Schema);
        Assert.Equal(owner, obj?.Schema);
        Assert.Equal(name, obj?.Name);
    }

    [Theory]
    [InlineData("select 'or|ders'")]
    [InlineData("-- or|ders")]
    [InlineData("/* or|ders */")]
    [InlineData("select * from {{or|ders}}")]
    [InlineData("select * from missing.or|ders")]
    [InlineData("select * from or|ders.missing")]
    [InlineData("select * from orders.mis|sing")]
    [InlineData("select * from orders join or|ders.missing on true")]
    [InlineData("select * from orders join orders.mis|sing on true")]
    [InlineData("select * from |unknown")]
    public void Does_not_load_unresolved_names_or_non_code(string sql)
    {
        Assert.Null(SqlDefinition.At(sql.Replace("|", ""), sql.IndexOf('|'), SqlDialectKind.PostgreSql, Schema));
    }
}
