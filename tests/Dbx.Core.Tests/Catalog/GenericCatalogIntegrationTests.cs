using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The catalog loader on the dedicated <c>dbx_tests</c> databases, with the generic catalog. Each test creates a parent table (primary
/// key, unique constraint, default), a child table (foreign key, computed column, composite index) and a view, all with unique names in
/// the default schema, and drops them in <c>finally</c>. Visible skips when the databases are not configured.
/// </summary>
[Collection(CatalogTests.Name)]
public sealed class GenericCatalogIntegrationTests
{
    [PostgresFact]
    public async Task PostgreSQL_lists_the_tables_and_the_view_of_the_fixture_and_no_system_schemas()
    {
        await AssertListsAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString(), ["pg_catalog", "information_schema"]);
    }

    [SqlServerFact]
    public async Task SQL_Server_lists_the_tables_and_the_view_of_the_fixture_and_no_system_schemas()
    {
        await AssertListsAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString(), ["sys", "INFORMATION_SCHEMA"]);
    }

    [PostgresFact]
    public async Task PostgreSQL_table_details_give_the_columns_in_ordinal_order_with_their_types_defaults_and_nullability()
    {
        await AssertTableColumnsAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_table_details_give_the_columns_in_ordinal_order_with_their_types_defaults_and_nullability()
    {
        await AssertTableColumnsAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [PostgresFact]
    public async Task PostgreSQL_view_details_give_its_columns_and_no_indexes_and_no_keys_because_the_provider_does_not_list_them()
    {
        await AssertViewAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_view_details_give_its_columns_and_no_indexes_or_keys()
    {
        await AssertViewAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [PostgresFact]
    public async Task PostgreSQL_indexes_come_with_their_columns_and_the_keys_are_not_listed()
    {
        await AssertIndexesAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString(), keysListed: false);
    }

    [SqlServerFact]
    public async Task SQL_Server_indexes_come_with_their_columns_and_the_foreign_key_is_listed_by_name()
    {
        await AssertIndexesAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString(), keysListed: true);
    }

    [PostgresFact]
    public async Task PostgreSQL_absent_objects_have_no_entry_and_duplicates_are_read_once()
    {
        await AssertAbsentAndDuplicatesAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_absent_objects_have_no_entry_and_duplicates_are_read_once()
    {
        await AssertAbsentAndDuplicatesAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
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
            CatalogListing listing = await setup.ListAsync(fixture, CatalogLoader.DefaultObjectCap);

            Assert.Contains((fixture.Schema, fixture.Parent, CatalogObjectKind.Table), listing.Objects.Select(Entry));
            Assert.Contains((fixture.Schema, fixture.Child, CatalogObjectKind.Table), listing.Objects.Select(Entry));
            Assert.Contains((fixture.Schema, fixture.View, CatalogObjectKind.View), listing.Objects.Select(Entry));
            Assert.DoesNotContain(listing.Objects, obj => systemSchemas.Contains(obj.Ref.Schema));
            Assert.All(listing.Objects, obj => Assert.Empty(obj.Metadata));
            Assert.All(listing.Objects, obj => Assert.Null(obj.RowEstimate));
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertTableColumnsAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
                await setup.DetailsAsync(fixture, [fixture.ParentRef, fixture.ChildRef]);

            Assert.Equal(fixture.ExpectedParentColumns, Columns(details[fixture.ParentRef].Columns));
            Assert.Equal(fixture.ExpectedChildColumns, Columns(details[fixture.ChildRef].Columns));
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertViewAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await setup.DetailsAsync(fixture, [fixture.ViewRef]);

            CatalogDetails view = details[fixture.ViewRef];
            Assert.Equal(fixture.ExpectedViewColumns, Columns(view.Columns));
            Assert.Empty(view.Indexes!);
            Assert.Null(view.Definition);
            Assert.Equal(fixture.ViewKeysExpectation, view.Keys is null ? null : view.Keys.Count);
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertIndexesAsync(ProviderInfo provider, string connectionString, bool keysListed)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
                await setup.DetailsAsync(fixture, [fixture.ParentRef, fixture.ChildRef]);

            Assert.Equal(fixture.ExpectedParentIndexes, Indexes(details[fixture.ParentRef].Indexes));
            Assert.Equal(fixture.ExpectedChildIndexes, Indexes(details[fixture.ChildRef].Indexes));
            if (keysListed)
            {
                CatalogKey foreignKey = Assert.Single(details[fixture.ChildRef].Keys!);
                Assert.Equal(fixture.ForeignKeyName, foreignKey.Name);
                Assert.Equal(CatalogKeyKind.ForeignKey, foreignKey.Kind);
                Assert.Empty(foreignKey.Columns);
                Assert.Null(foreignKey.Referenced);
                Assert.Empty(details[fixture.ParentRef].Keys!);
            }
            else
            {
                Assert.Null(details[fixture.ChildRef].Keys);
                Assert.Null(details[fixture.ParentRef].Keys);
            }
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertAbsentAndDuplicatesAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            var missing = new CatalogObjectRef(fixture.Schema, "dbx_missing_" + Guid.NewGuid().ToString("N"));

            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
                await setup.DetailsAsync(fixture, [fixture.ParentRef, missing, fixture.ParentRef]);

            Assert.Single(details);
            Assert.True(details.ContainsKey(fixture.ParentRef));
            Assert.Equal(fixture.ExpectedParentColumns, Columns(details[fixture.ParentRef].Columns));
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
            var loader = new CatalogLoader(setup.Opener);
            var cancelled = new CancellationToken(true);

            await Assert.ThrowsAsync<OperationCanceledException>(() => loader.ListObjectsAsync(fixture.Spec, cancelled));
            await Assert.ThrowsAsync<OperationCanceledException>(() => loader.LoadDetailsAsync(fixture.Spec, [fixture.ParentRef], cancelled));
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
            // The fixture has three objects in the default schema alone, so a cap of two is always reached.
            CatalogListing listing = await setup.ListAsync(fixture, 2);

            Assert.True(listing.Capped);
            Assert.Equal(2, listing.Objects.Count);
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static (string? Schema, string Name, CatalogObjectKind Kind) Entry(CatalogObject obj) => (obj.Ref.Schema, obj.Ref.Name, obj.Kind);

    private static (int, string, string, bool?, string?)[] Columns(IReadOnlyList<CatalogColumn>? columns) =>
        columns!.Select(c => (c.Ordinal, c.Name, c.DataType, c.Nullable, c.Default)).ToArray();

    // Sorted by name, so that the order the database lists indexes in does not matter.
    private static (string Name, string? Kind, bool? Unique, string Columns)[] Indexes(IReadOnlyList<CatalogIndex>? indexes) =>
        indexes!.OrderBy(i => i.Name, StringComparer.Ordinal)
            .Select(i => (i.Name, i.Kind, i.Unique, string.Join(", ", i.Columns.Select(c => c.Name))))
            .ToArray();

    /// <summary>The objects a test creates, their names and what the loader must report for them.</summary>
    private sealed class Fixture
    {
        private Fixture(ConnectionSpec spec, ISqlDialect dialect, bool postgres, string id)
        {
            Spec = spec;
            Dialect = dialect;
            Postgres = postgres;
            Id = id;
            Schema = postgres ? "public" : "dbo";
            Parent = "DbxCat_Parent_" + id;
            Child = "dbx_cat_child_" + id;
            View = "dbx_cat_view_" + id;
        }

        public ConnectionSpec Spec { get; }

        public ISqlDialect Dialect { get; }

        public bool Postgres { get; }

        public string Id { get; }

        public string Schema { get; }

        public string Parent { get; }

        public string Child { get; }

        public string View { get; }

        public CatalogObjectRef ParentRef => new(Schema, Parent);

        public CatalogObjectRef ChildRef => new(Schema, Child);

        public CatalogObjectRef ViewRef => new(Schema, View);

        public string ForeignKeyName => "fk_child_parent_" + Id;

        // The expected values are the ones the probe's output and the providers' documentation give for these column types.
        public (int, string, string, bool?, string?)[] ExpectedParentColumns => Postgres
            ? [(1, "id", "integer", false, null), (2, "name", "character varying(50)", false, null), (3, "note", "text", true, "'none'::text")]
            : [(1, "id", "int", false, null), (2, "name", "varchar(50)", false, null), (3, "note", "nvarchar(max)", true, "(N'none')")];

        public (int, string, string, bool?, string?)[] ExpectedChildColumns => Postgres
            ? [
                (1, "id", "integer", false, null),
                (2, "parent_id", "integer", false, null),
                (3, "a", "integer", false, null),
                (4, "b", "integer", false, null),
                (5, "label", "text", true, null),
                (6, "total", "integer", true, null),
            ]
            : [
                (1, "id", "int", false, null),
                (2, "parent_id", "int", false, null),
                (3, "a", "int", false, null),
                (4, "b", "int", false, null),
                (5, "label", "varchar(50)", true, null),
                // The provider reports a computed column as nullable; the generic catalog cannot tell it is computed (step 4 does).
                (6, "total", "int", true, null),
            ];

        public (int, string, string, bool?, string?)[] ExpectedViewColumns => Postgres
            ? [(1, "id", "integer", true, null), (2, "name", "character varying(50)", true, null)]
            : [(1, "id", "int", false, null), (2, "name", "varchar(50)", false, null)];

        // PostgreSQL lists no keys at all, so the view's keys are null; SQL Server lists them and the view has none.
        public int? ViewKeysExpectation => Postgres ? null : 0;

        public (string Name, string? Kind, bool? Unique, string Columns)[] ExpectedParentIndexes => Postgres
            ? [("pk_parent_" + Id, null, null, "id"), ("uq_parent_name_" + Id, null, null, "name")]
            : [("pk_parent_" + Id, "CLUSTERED", null, "id"), ("uq_parent_name_" + Id, "NONCLUSTERED", null, "name")];

        public (string Name, string? Kind, bool? Unique, string Columns)[] ExpectedChildIndexes => Postgres
            ? [("ix_child_a_b_" + Id, null, null, "a, b"), ("pk_child_" + Id, null, null, "id")]
            : [("ix_child_a_b_" + Id, "NONCLUSTERED", null, "a, b"), ("pk_child_" + Id, "CLUSTERED", null, "id")];

        public static Fixture Create(ProviderInfo provider, string connectionString)
        {
            bool postgres = provider.InvariantName == KnownProviders.PostgreSql.InvariantName;
            string id = Guid.NewGuid().ToString("N");
            var spec = new ConnectionSpec(TestDatabases.Database, provider.InvariantName, provider, connectionString, [], []);
            return new Fixture(spec, provider.Dialect!, postgres, id);
        }

        public string Qualified(string name) => Dialect.QuoteIdentifier(Schema) + "." + Dialect.QuoteIdentifier(name);

        public string Quoted(string name) => Dialect.QuoteIdentifier(name);

        public IReadOnlyList<string> CreateStatements()
        {
            if (Postgres)
            {
                return
                [
                    $"create table {Qualified(Parent)} (id integer not null, name varchar(50) not null, note text default 'none', "
                        + $"constraint {Quoted("pk_parent_" + Id)} primary key (id), constraint {Quoted("uq_parent_name_" + Id)} unique (name))",
                    $"create table {Qualified(Child)} (id integer not null, parent_id integer not null, a integer not null, b integer not null, "
                        + "label text, total integer generated always as (a + b) stored, "
                        + $"constraint {Quoted("pk_child_" + Id)} primary key (id), "
                        + $"constraint {Quoted(ForeignKeyName)} foreign key (parent_id) references {Qualified(Parent)} (id))",
                    $"create index {Quoted("ix_child_a_b_" + Id)} on {Qualified(Child)} (a, b desc)",
                    $"create view {Qualified(View)} as select id, name from {Qualified(Parent)}",
                ];
            }

            return
            [
                $"create table {Qualified(Parent)} (id int not null constraint {Quoted("pk_parent_" + Id)} primary key, "
                    + $"name varchar(50) not null constraint {Quoted("uq_parent_name_" + Id)} unique, "
                    + "note nvarchar(max) null constraint " + Quoted("df_parent_note_" + Id) + " default N'none')",
                $"create table {Qualified(Child)} (id int not null constraint {Quoted("pk_child_" + Id)} primary key, "
                    + $"parent_id int not null constraint {Quoted(ForeignKeyName)} foreign key references {Qualified(Parent)} (id), "
                    + "a int not null, b int not null, label varchar(50) null, total as (a + b))",
                $"create index {Quoted("ix_child_a_b_" + Id)} on {Qualified(Child)} (a, b desc)",
                $"create view {Qualified(View)} as select id, name from {Qualified(Parent)}",
            ];
        }

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop view if exists {Qualified(View)}",
            $"drop table if exists {Qualified(Child)}",
            $"drop table if exists {Qualified(Parent)}",
        ];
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

        // On PostgreSQL the loader gives the dedicated catalog, so these tests read it through the generic catalog directly.
        // Elsewhere the loader gives the generic catalog, and it is used as the product uses it.
        public async Task<CatalogListing> ListAsync(Fixture fixture, int objectCap)
        {
            if (!fixture.Postgres)
            {
                return await new CatalogLoader(Opener, objectCap).ListObjectsAsync(fixture.Spec, CancellationToken.None);
            }

            await using OpenedConnection opened = await Opener.OpenAsync(fixture.Spec, CancellationToken.None);
            return await new GenericCatalog().ListObjectsAsync(opened.Connection, objectCap, CancellationToken.None);
        }

        public async Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> DetailsAsync(
            Fixture fixture,
            IReadOnlyList<CatalogObjectRef> objects)
        {
            if (!fixture.Postgres)
            {
                return await new CatalogLoader(Opener).LoadDetailsAsync(fixture.Spec, objects, CancellationToken.None);
            }

            await using OpenedConnection opened = await Opener.OpenAsync(fixture.Spec, CancellationToken.None);
            return await new GenericCatalog().LoadDetailsAsync(opened.Connection, objects, CancellationToken.None);
        }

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
