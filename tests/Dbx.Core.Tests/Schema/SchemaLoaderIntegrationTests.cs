using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Schema;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Schema;

/// <summary>
/// Loading names and columns from the dedicated <c>dbx_tests</c> databases. Each test creates uniquely named objects in the default
/// schema and drops them in <c>finally</c>. Visible skips when the databases are not configured.
/// </summary>
[Collection(CatalogTests.Name)]
public sealed class SchemaLoaderIntegrationTests
{
    [PostgresFact]
    public async Task PostgreSQL_lists_tables_views_routines_the_search_path_and_no_system_schemas()
    {
        await AssertListsAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString(), ["pg_catalog", "information_schema"]);
    }

    [SqlServerFact]
    public async Task SQL_Server_lists_tables_views_routines_the_search_path_and_no_system_schemas()
    {
        await AssertListsAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString(), ["sys", "INFORMATION_SCHEMA"]);
    }

    [PostgresFact]
    public async Task PostgreSQL_loads_the_columns_of_a_table_a_view_and_skips_a_missing_object()
    {
        await AssertColumnsAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_loads_the_columns_of_a_table_a_view_and_skips_a_missing_object()
    {
        await AssertColumnsAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_columns_loaded_in_chunks_are_all_present()
    {
        Fixture fixture = Fixture.Create(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            // Chunks of one object: each object is its own query, and every one must still come back.
            var loader = new SchemaLoader(setup.Opener, SchemaLoader.DefaultObjectCap, 1);

            var columns = await loader.LoadColumnsAsync(fixture.Spec, [fixture.TableObject, fixture.ViewObject], CancellationToken.None);

            Assert.Equal(4, columns[fixture.TableObject].Count);
            Assert.Equal(2, columns[fixture.ViewObject].Count);
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    [PostgresFact]
    public async Task PostgreSQL_a_cancelled_load_gives_OperationCanceledException()
    {
        await AssertCancelledAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_a_cancelled_load_gives_OperationCanceledException()
    {
        await AssertCancelledAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [PostgresFact]
    public async Task PostgreSQL_a_tiny_cap_sets_the_flag_and_keeps_the_first_objects()
    {
        await AssertCapAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_a_tiny_cap_sets_the_flag_and_keeps_the_first_objects()
    {
        await AssertCapAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    private static async Task AssertListsAsync(ProviderInfo provider, string connectionString, string[] systemSchemas)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            DbSchema schema = await new SchemaLoader(setup.Opener).LoadObjectsAsync(fixture.Spec, CancellationToken.None);

            Assert.Contains(schema.Objects, obj => obj == fixture.TableObject);
            Assert.Contains(schema.Objects, obj => obj == fixture.ViewObject);
            Assert.Contains(schema.Routines, routine => routine == fixture.FunctionRoutine);
            Assert.Contains(schema.Routines, routine => routine == fixture.ProcedureRoutine);
            Assert.Contains(fixture.Schema, schema.Schemas);
            Assert.Contains(fixture.Schema, schema.SearchPath);
            Assert.False(schema.ObjectCapReached);
            Assert.Equal(fixture.TableObject, schema.FindObject(fixture.Schema, fixture.Table));
            Assert.Equal(fixture.TableObject, schema.ResolveObject(fixture.Table));
            Assert.Equal(fixture.ProcedureRoutine, schema.ResolveRoutine(fixture.Procedure));
            Assert.All(systemSchemas, system => Assert.DoesNotContain(system, schema.Schemas));
            Assert.DoesNotContain(schema.Objects, obj => systemSchemas.Contains(obj.Schema));
            Assert.DoesNotContain(schema.Routines, routine => systemSchemas.Contains(routine.Schema));
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertColumnsAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            var missing = new SchemaObject(fixture.Schema, "dbx_missing_" + Guid.NewGuid().ToString("N"), SchemaObjectKind.Table);
            var loader = new SchemaLoader(setup.Opener);

            IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>> columns =
                await loader.LoadColumnsAsync(fixture.Spec, [fixture.TableObject, fixture.ViewObject, missing], CancellationToken.None);

            Assert.Equal(fixture.ExpectedTableColumns, columns[fixture.TableObject]);
            Assert.Equal(fixture.ExpectedViewColumns, columns[fixture.ViewObject]);
            Assert.False(columns.ContainsKey(missing));
            Assert.Equal(2, columns.Count);
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertCancelledAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            var loader = new SchemaLoader(setup.Opener);
            var cancelled = new CancellationToken(true);

            await Assert.ThrowsAsync<OperationCanceledException>(() => loader.LoadObjectsAsync(fixture.Spec, cancelled));
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                loader.LoadColumnsAsync(fixture.Spec, [fixture.TableObject], cancelled));
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertCapAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            // The fixture alone has four objects and routines in the default schema, so a cap of two is always hit.
            DbSchema capped = await new SchemaLoader(setup.Opener, 2).LoadObjectsAsync(fixture.Spec, CancellationToken.None);

            Assert.True(capped.ObjectCapReached);
            Assert.Equal(2, capped.Objects.Count + capped.Routines.Count);
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    /// <summary>The objects a test creates, their names and the columns the loader must report for them.</summary>
    private sealed class Fixture
    {
        private Fixture(ConnectionSpec spec, ISqlDialect dialect, bool postgres, string id)
        {
            Spec = spec;
            Dialect = dialect;
            Postgres = postgres;
            Schema = postgres ? "public" : "dbo";
            Table = postgres ? "DbxMixed_" + id : "Dbx Mixed " + id;
            View = "dbx_view_" + id;
            Function = "dbx_fn_" + id;
            Procedure = "dbx_proc_" + id;
        }

        public ConnectionSpec Spec { get; }

        public ISqlDialect Dialect { get; }

        public bool Postgres { get; }

        public string Schema { get; }

        public string Table { get; }

        public string View { get; }

        public string Function { get; }

        public string Procedure { get; }

        public SchemaObject TableObject => new(Schema, Table, SchemaObjectKind.Table);

        public SchemaObject ViewObject => new(Schema, View, SchemaObjectKind.View);

        public SchemaRoutine FunctionRoutine => new(Schema, Function, SchemaRoutineKind.Function);

        public SchemaRoutine ProcedureRoutine => new(Schema, Procedure, SchemaRoutineKind.Procedure);

        public IReadOnlyList<SchemaColumn> ExpectedTableColumns => Postgres
            ? [new("id", "integer", 1), new("label", "character varying(50)", 2), new("amount", "numeric(10,2)", 3), new("flag", "boolean", 4)]
            : [new("id", "int", 1), new("label", "varchar(50)", 2), new("amount", "decimal(10,2)", 3), new("flag", "bit", 4)];

        public IReadOnlyList<SchemaColumn> ExpectedViewColumns => Postgres
            ? [new("id", "integer", 1), new("label", "character varying(50)", 2)]
            : [new("id", "int", 1), new("label", "varchar(50)", 2)];

        public static Fixture Create(ProviderInfo provider, string connectionString)
        {
            bool postgres = provider.InvariantName == KnownProviders.PostgreSql.InvariantName;
            string id = Guid.NewGuid().ToString("N");
            var spec = new ConnectionSpec(TestDatabases.Database, provider.InvariantName, provider, connectionString, [], []);
            return new Fixture(spec, provider.Dialect!, postgres, id);
        }

        public string Qualified(string name) => Dialect.QuoteIdentifier(Schema) + "." + Dialect.QuoteIdentifier(name);

        public IReadOnlyList<string> CreateStatements()
        {
            if (Postgres)
            {
                return
                [
                    $"create table {Qualified(Table)} (id integer not null, label varchar(50) not null, amount numeric(10,2), flag boolean)",
                    $"create view {Qualified(View)} as select id, label from {Qualified(Table)}",
                    $"create function {Qualified(Function)}() returns integer language sql as $$ select 1 $$",
                    $"create procedure {Qualified(Procedure)}() language sql as $$ select 1 $$",
                ];
            }

            return
            [
                $"create table {Qualified(Table)} (id int not null, label varchar(50) not null, amount decimal(10,2) null, flag bit null)",
                $"create view {Qualified(View)} as select id, label from {Qualified(Table)}",
                $"create function {Qualified(Function)}() returns int as begin return 1; end",
                $"create procedure {Qualified(Procedure)} as select 1",
            ];
        }

        public IReadOnlyList<string> DropStatements()
        {
            return
            [
                $"drop procedure if exists {Qualified(Procedure)}",
                $"drop function if exists {Qualified(Function)}",
                $"drop view if exists {Qualified(View)}",
                $"drop table if exists {Qualified(Table)}",
            ];
        }
    }

    /// <summary>Creates a fixture's objects on one connection and drops them again.</summary>
    private sealed class Setup
    {
        private readonly Fixture fixture;

        public Setup(Fixture fixture)
        {
            this.fixture = fixture;
            Opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        }

        public ConnectionOpener Opener { get; }

        public Task CreateAsync() => ExecuteAsync(fixture.CreateStatements());

        public Task DropAsync() => ExecuteAsync(fixture.DropStatements());

        private async Task ExecuteAsync(IReadOnlyList<string> statements)
        {
            await using OpenedConnection opened = await Opener.OpenAsync(fixture.Spec, CancellationToken.None);
            foreach (string sql in statements)
            {
                using DbCommand command = opened.Connection.CreateCommand();
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}
