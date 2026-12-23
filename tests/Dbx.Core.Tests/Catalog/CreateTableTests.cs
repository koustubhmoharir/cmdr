using Dbx.Core.Catalog;
using Dbx.Core.Providers;
using Dbx.Core.Templates;

namespace Dbx.Core.Tests.Catalog;

public sealed class CreateTableTests
{
    [Fact]
    public void Scripts_all_dialects()
    {
        Assert.Equal("CREATE TABLE \"s\".\"t\" (\n    \"a\" integer NOT NULL,\n    \"b\" text,\n    PRIMARY KEY (\"a\")\n)", CreateTable.Script(KnownProviders.PostgreSql, "s", "t", [new("a", "integer", true, true), new("b", "text", true, false)]));
        Assert.Equal("CREATE TABLE [s].[t] (\n    [a] int NOT NULL,\n    [b] int NOT NULL,\n    PRIMARY KEY ([a], [b])\n)", CreateTable.Script(KnownProviders.SqlServer, "s", "t", [new("a", "int", false, true), new("b", "int", true, true)]));
        Assert.Equal("CREATE TABLE \"t\" (\n    \"a\" number NOT NULL\n)", CreateTable.Script(KnownProviders.Oracle, "", "t", [new("a", "number", false, false)]));
    }

    [Fact]
    public void Escapes_template_and_identifiers()
    {
        string sql = CreateTable.Script(KnownProviders.PostgreSql, "", "a{{b\"c", [new("x", "varchar(42)", true, false)]);
        Assert.Contains("\\{{", sql);
        Assert.Contains("\"a{{b\"\"c\"", SqlTemplate.Parse(sql).Render(KnownProviders.PostgreSql.Dialect!, new Dictionary<string, string>()).Sql);
    }

    [Fact]
    public void Rejects_invalid_inputs()
    {
        Assert.Throws<DbxException>(() => CreateTable.Script(KnownProviders.PostgreSql, "", "t", []));
        Assert.Throws<DbxException>(() => CreateTable.Script(KnownProviders.PostgreSql, "", "t", [new("x", "integer; DROP TABLE t", true, false)]));
        Assert.Throws<DbxException>(() => CreateTable.Script(KnownProviders.PostgreSql, "", "t", [new("x", "integer", true, false), new("X", "integer", true, false)]));
        Assert.Throws<DbxException>(() => CreateTable.Script(KnownProviders.PostgreSql, "", "t\n", [new("x", "integer", true, false)]));
    }
    [Fact]
    public void Validates_provider_specific_sizes()
    {
        foreach (var (provider, type) in new[]
        {
            (KnownProviders.SqlServer, "nvarchar(max)"),
            (KnownProviders.SqlServer, "decimal(38, 2)"),
            (KnownProviders.PostgreSql, "numeric(1000, 2)"),
            (KnownProviders.Oracle, "number(38, 2)")
        })
            Assert.Contains(type, CreateTable.Script(provider, "", "t", [new("value", type, true, false)]));

        foreach (var (provider, type) in new[]
        {
            (KnownProviders.SqlServer, "decimal(39, 2)"),
            (KnownProviders.SqlServer, "nvarchar(4001)"),
            (KnownProviders.Oracle, "number(39)"),
            (KnownProviders.Oracle, "varchar2(max)"),
            (KnownProviders.PostgreSql, "numeric(1001, 2)"),
            (KnownProviders.PostgreSql, "varchar(10)\n")
        })
        {
            var error = Assert.Throws<DbxException>(() => CreateTable.Script(provider, "", "t", [new("value", type, true, false)]));
            Assert.Contains("value", error.Message);
        }
    }
}
