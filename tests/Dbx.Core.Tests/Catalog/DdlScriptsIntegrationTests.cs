using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Language;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

[Collection(CatalogTests.Name)]
public sealed class DdlScriptsIntegrationTests
{
    [PostgresFact]
    public Task PostgreSql_scripts_round_trip_table_primary_key_and_index() => RoundTripAsync(true);

    [SqlServerFact]
    public Task SqlServer_scripts_round_trip_table_primary_key_and_index() => RoundTripAsync(false);

    private static async Task RoundTripAsync(bool postgres)
    {
        string id = Guid.NewGuid().ToString("N");
        string table = "dbx DDL's_" + id;
        string key = "pk_" + id;
        string index = "ix_{{name}}_" + id;
        string schema = postgres ? "public" : "dbo";
        string qualified = postgres ? $"\"{schema}\".\"{table}\"" : $"[{schema}].[{table}]";
        string quotedKey = postgres ? $"\"{key}\"" : $"[{key}]";
        string quotedIndex = postgres ? $"\"{index}\"" : $"[{index}]";
        var provider = postgres ? KnownProviders.PostgreSql : KnownProviders.SqlServer;
        var spec = new ConnectionSpec(TestDatabases.Database, provider.InvariantName, provider,
            postgres ? TestDatabases.PostgresConnectionString() : TestDatabases.SqlServerConnectionString(), [], []);
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        var reference = new CatalogObjectRef(schema, table);
        SqlDialectKind kind = postgres ? SqlDialectKind.PostgreSql : SqlDialectKind.SqlServer;
        ISqlDialect dialect = postgres ? PostgresDialect.Instance : SqlServerDialect.Instance;
        string create = postgres
            ? $"create table {qualified} (id integer generated always as identity (start with 20 increment by 3), n serial, part integer not null, amount integer not null default 7, label text default 'none', total integer generated always as (amount + part) stored, constraint {quotedKey} primary key (part, id))"
            : $"create table {qualified} (id int identity(1,1) not null, part int not null, amount int not null default 7, label varchar(50) null constraint [df_{id}] default 'none', total as (amount + part) persisted, constraint {quotedKey} primary key (part, id))";
        string createIndex = $"create index {quotedIndex} on {qualified} (amount desc, part) include (label) where amount > 0";
        try
        {
            await ExecuteAsync(opener, spec, create);
            await ExecuteAsync(opener, spec, createIndex);
            CatalogDetails before = await LoadAsync(opener, spec, reference);
            CatalogKey primary = Assert.Single(before.Keys!, item => item.Kind == CatalogKeyKind.PrimaryKey);
            Assert.Equal(new[] { "part", "id" }, primary.Columns);
            CatalogIndex originalIndex = Assert.Single(before.Indexes!, item => item.Name == index);
            Assert.Equal(new[] { ("amount", (bool?)true), ("part", (bool?)false) }, originalIndex.Columns.Select(item => (item.Name, item.Descending)));
            Assert.Equal(new[] { "label" }, originalIndex.Includes);
            Assert.NotNull(originalIndex.Filter);
            Assert.NotNull(Assert.Single(before.Columns!, item => item.Name == "id").Generation);
            Assert.NotNull(Assert.Single(before.Columns!, item => item.Name == "total").Generation);
            Assert.NotNull(Assert.Single(before.Columns!, item => item.Name == "amount").Default);
            Assert.NotNull(Assert.Single(before.Columns!, item => item.Name == "label").Default);

            string tableScript = DdlScripts.RecreateTable(before, kind);
            string keyScript = DdlScripts.RecreatePrimaryKey(before, kind);
            string indexScript = DdlScripts.RecreateIndex(before, kind, originalIndex);
            await ExecuteAsync(opener, spec, Render(tableScript, dialect));
            CatalogDetails afterTable = await LoadAsync(opener, spec, reference);
            Assert.Equal(before.Columns!.Select(Column), afterTable.Columns!.Select(Column));
            Assert.Equal(before.Columns!.Select(c => c.OwnedSequence), afterTable.Columns!.Select(c => c.OwnedSequence));
            Assert.Equal(before.Columns!.Select(c => c.DefaultConstraint), afterTable.Columns!.Select(c => c.DefaultConstraint));
            Assert.Equal(primary.Columns, Assert.Single(afterTable.Keys!, item => item.Kind == CatalogKeyKind.PrimaryKey).Columns);
            AssertIndex(originalIndex, Assert.Single(afterTable.Indexes!, item => item.Name == index));
            await ExecuteAsync(opener, spec, Render(keyScript, dialect));
            CatalogDetails afterKey = await LoadAsync(opener, spec, reference);
            Assert.Equal(primary.Columns, Assert.Single(afterKey.Keys!, item => item.Kind == CatalogKeyKind.PrimaryKey).Columns);
            await ExecuteAsync(opener, spec, Render(indexScript, dialect));
            CatalogDetails afterIndex = await LoadAsync(opener, spec, reference);
            CatalogIndex restored = Assert.Single(afterIndex.Indexes!, item => item.Name == index);
            AssertIndex(originalIndex, restored);
        }
        finally
        {
            await ExecuteAsync(opener, spec, $"drop table if exists {qualified}");
        }
    }

    private static (int, string, string, bool?, string?, string?, string?) Column(CatalogColumn column) =>
        (column.Ordinal, column.Name, column.DataType, column.Nullable, column.Default, column.Generation, column.Collation);

    private static void AssertIndex(CatalogIndex expected, CatalogIndex actual)
    {
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Unique, actual.Unique);
        Assert.Equal(expected.Columns, actual.Columns);
        Assert.Equal(expected.Includes, actual.Includes);
        Assert.Equal(expected.Filter, actual.Filter);
    }

    private static string Render(string script, ISqlDialect dialect)
    {
        SqlRender rendered = SqlTemplate.Parse(script).Render(dialect, new Dictionary<string, string>());
        Assert.Empty(rendered.MissingVariables);
        return rendered.Sql;
    }

    private static async Task<CatalogDetails> LoadAsync(ConnectionOpener opener, ConnectionSpec spec, CatalogObjectRef reference)
    {
        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await new CatalogLoader(opener).LoadDetailsAsync(spec, [reference], CancellationToken.None);
        return details[reference];
    }

    private static async Task ExecuteAsync(ConnectionOpener opener, ConnectionSpec spec, string sql)
    {
        await using OpenedConnection opened = await opener.OpenAsync(spec, CancellationToken.None);
        using DbCommand command = opened.Connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
