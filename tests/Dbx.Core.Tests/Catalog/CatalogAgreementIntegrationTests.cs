using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The generic catalog and the dedicated catalog of a provider agree on what they both give: the same objects and kinds, the same columns
/// with their ordinals and nullability, the same index names with their key columns in order, and on SQL Server the same outgoing foreign
/// key names. One fixture per provider, in the dedicated <c>dbx_tests</c> database, with unique names; it is dropped in <c>finally</c>.
/// The generic catalog is read directly; the dedicated one through the loader. Visible skips when the databases are not configured.
/// </summary>
/// <remarks>
/// The fixture holds a table of each kind that both catalogs list (a parent, a child with a computed column and a composite index, and a view),
/// and on PostgreSQL a partitioned table, which the generic catalog lists as a table. The generic catalog does not list materialized views or
/// foreign tables, so the fixture has none. Type texts are compared for every column: the fixture uses only types both forms spell the same
/// (<c>int</c>, <c>varchar(20)</c>, <c>nvarchar(50)</c>, <c>nvarchar(max)</c>, <c>text</c>, <c>character varying(20)</c>). The forms differ for
/// other types (SQL Server's <c>timestamp</c> and user-defined types, PostgreSQL's array and enum types), so a fixture with one would need its
/// column left out of that comparison. The generic catalog lists no keys on PostgreSQL, so the foreign keys are compared on SQL Server only.
/// </remarks>
[Collection(CatalogTests.Name)]
public sealed class CatalogAgreementIntegrationTests
{
    [PostgresFact]
    public async Task PostgreSQL_the_generic_and_the_dedicated_catalogs_list_the_same_tables_and_views_with_the_same_kinds()
    {
        await AssertListingsAgreeAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_the_generic_and_the_dedicated_catalogs_list_the_same_tables_and_views_with_the_same_kinds()
    {
        await AssertListingsAgreeAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    [PostgresFact]
    public async Task PostgreSQL_the_generic_and_the_dedicated_catalogs_give_the_same_columns_and_indexes()
    {
        await AssertDetailsAgreeAsync(KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString());
    }

    [SqlServerFact]
    public async Task SQL_Server_the_generic_and_the_dedicated_catalogs_give_the_same_columns_indexes_and_foreign_keys()
    {
        await AssertDetailsAgreeAsync(KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString());
    }

    private static async Task AssertListingsAgreeAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            CatalogListing generic = await setup.GenericListAsync();
            CatalogListing dedicated = await new CatalogLoader(setup.Opener).ListObjectsAsync(fixture.Spec, CancellationToken.None);

            // Both list the fixture's objects in the same order; the generic catalog's kinds are checked against the fixture's own list first.
            Assert.Equal(fixture.ExpectedListing, generic.Objects.Where(obj => fixture.Names.Contains(obj.Ref.Name)).Select(Entry).ToArray());
            Assert.Equal(
                fixture.ExpectedListing,
                dedicated.Objects.Where(obj => fixture.Names.Contains(obj.Ref.Name)).Select(obj => (obj.Ref.Schema, obj.Ref.Name, AsGeneric(obj.Kind))).ToArray());
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    private static async Task AssertDetailsAgreeAsync(ProviderInfo provider, string connectionString)
    {
        Fixture fixture = Fixture.Create(provider, connectionString);
        var setup = new Setup(fixture);
        await setup.CreateAsync();
        try
        {
            IReadOnlyList<CatalogObjectRef> refs = [fixture.ParentRef, fixture.ChildRef, fixture.ViewRef];
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> generic = await setup.GenericDetailsAsync(refs);
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> dedicated = await new CatalogLoader(setup.Opener).LoadDetailsAsync(
                fixture.Spec,
                refs,
                CancellationToken.None);

            foreach (CatalogObjectRef reference in refs)
            {
                Assert.Equal(Columns(generic[reference].Columns), Columns(dedicated[reference].Columns));
                Assert.Equal(IndexKeys(generic[reference].Indexes), IndexKeys(dedicated[reference].Indexes));
            }

            // The fixture's child has its index, so the comparison is not of two empty lists.
            Assert.Contains(fixture.ChildIndex, IndexKeys(dedicated[fixture.ChildRef].Indexes).Select(index => index.Name));

            if (provider.InvariantName == KnownProviders.SqlServer.InvariantName)
            {
                // The generic catalog lists the outgoing keys of a table, by name, and no others. The dedicated catalog's incoming keys
                // are left out, as the generic catalog has no such list.
                foreach (CatalogObjectRef reference in refs)
                {
                    Assert.Equal(
                        ForeignKeyNames(generic[reference].Keys),
                        dedicated[reference].Keys!.Where(key => key.Kind == CatalogKeyKind.ForeignKey && !key.Incoming).Select(key => key.Name).ToArray());
                }

                Assert.Equal([fixture.ForeignKeyName], ForeignKeyNames(generic[fixture.ChildRef].Keys));
            }
        }
        finally
        {
            await setup.DropAsync();
        }
    }

    // The kind the generic catalog would give: it has no partitioned table.
    private static CatalogObjectKind AsGeneric(CatalogObjectKind kind) => kind == CatalogObjectKind.PartitionedTable ? CatalogObjectKind.Table : kind;

    private static (string? Schema, string Name, CatalogObjectKind Kind) Entry(CatalogObject obj) => (obj.Ref.Schema, obj.Ref.Name, obj.Kind);

    // The columns as the two forms give them: ordinal, name, type text and nullability.
    private static (int, string, string, bool?)[] Columns(IReadOnlyList<CatalogColumn>? columns) =>
        columns!.Select(c => (c.Ordinal, c.Name, c.DataType, c.Nullable)).ToArray();

    // The index names, each with its key columns in key order, sorted by name.
    private static (string Name, string Columns)[] IndexKeys(IReadOnlyList<CatalogIndex>? indexes) =>
        indexes!.OrderBy(index => index.Name, StringComparer.Ordinal)
            .Select(index => (index.Name, string.Join(", ", index.Columns.Select(column => column.Name))))
            .ToArray();

    private static string[] ForeignKeyNames(IReadOnlyList<CatalogKey>? keys) =>
        keys!.Where(key => key.Kind == CatalogKeyKind.ForeignKey).Select(key => key.Name).ToArray();

    /// <summary>The objects a test creates: their names, and the statements that create and drop them.</summary>
    private sealed class Fixture
    {
        private Fixture(ConnectionSpec spec, ISqlDialect dialect, bool postgres, string id)
        {
            Spec = spec;
            Dialect = dialect;
            Postgres = postgres;
            Id = id;
            Schema = postgres ? "public" : "dbo";
            Parent = "dbx_agree_parent_" + id;
            Child = "dbx_agree_child_" + id;
            View = "dbx_agree_view_" + id;
            Part = "dbx_agree_part_" + id;
        }

        public ConnectionSpec Spec { get; }

        public ISqlDialect Dialect { get; }

        public bool Postgres { get; }

        public string Id { get; }

        public string Schema { get; }

        public string Parent { get; }

        public string Child { get; }

        public string View { get; }

        public string Part { get; }

        public CatalogObjectRef ParentRef => new(Schema, Parent);

        public CatalogObjectRef ChildRef => new(Schema, Child);

        public CatalogObjectRef ViewRef => new(Schema, View);

        public string ForeignKeyName => "fk_agree_child_" + Id;

        public string ChildIndex => "ix_agree_child_ab_" + Id;

        public IReadOnlySet<string> Names => new HashSet<string>(StringComparer.Ordinal) { Parent, Child, View, Part };

        // The fixture's objects in listing order, with the kinds the generic catalog gives them (PostgreSQL's partitioned table is a table).
        // The partitioned table is created on PostgreSQL only.
        public (string? Schema, string Name, CatalogObjectKind Kind)[] ExpectedListing => Postgres
            ? [(Schema, Child, CatalogObjectKind.Table), (Schema, Parent, CatalogObjectKind.Table), (Schema, Part, CatalogObjectKind.Table), (Schema, View, CatalogObjectKind.View)]
            : [(Schema, Child, CatalogObjectKind.Table), (Schema, Parent, CatalogObjectKind.Table), (Schema, View, CatalogObjectKind.View)];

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
                    $"create table {Qualified(Parent)} (id integer generated always as identity, code varchar(20) not null, "
                        + $"title text not null, note text default 'none', "
                        + $"constraint {Quoted("pk_agree_parent_" + Id)} primary key (id), constraint {Quoted("uq_agree_parent_" + Id)} unique (code))",
                    $"create table {Qualified(Child)} (id integer not null, parent_id integer not null, a integer not null, b integer not null, "
                        + "label text, total integer generated always as (a + b) stored, "
                        + $"constraint {Quoted("pk_agree_child_" + Id)} primary key (id), "
                        + $"constraint {Quoted(ForeignKeyName)} foreign key (parent_id) references {Qualified(Parent)} (id))",
                    $"create index {Quoted(ChildIndex)} on {Qualified(Child)} (a, b desc)",
                    $"create view {Qualified(View)} as select id, code from {Qualified(Parent)}",
                    $"create table {Qualified(Part)} (id integer not null, v text) partition by range (id)",
                ];
            }

            return
            [
                $"create table {Qualified(Parent)} (id int identity(1,1) not null constraint {Quoted("pk_agree_parent_" + Id)} primary key, "
                    + $"code varchar(20) not null constraint {Quoted("uq_agree_parent_" + Id)} unique, "
                    + "title nvarchar(50) not null, note nvarchar(max) null constraint " + Quoted("df_agree_parent_" + Id) + " default N'none')",
                $"create table {Qualified(Child)} (id int not null constraint {Quoted("pk_agree_child_" + Id)} primary key, "
                    + $"parent_id int not null constraint {Quoted(ForeignKeyName)} foreign key references {Qualified(Parent)} (id), "
                    + "a int not null, b int not null, label varchar(50) null, total as (a + b))",
                $"create index {Quoted(ChildIndex)} on {Qualified(Child)} (a, b desc)",
                $"create view {Qualified(View)} as select id, code from {Qualified(Parent)}",
            ];
        }

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop view if exists {Qualified(View)}",
            $"drop table if exists {Qualified(Child)}",
            $"drop table if exists {Qualified(Parent)}",
            $"drop table if exists {Qualified(Part)}",
        ];
    }

    /// <summary>Creates a fixture's objects on one connection, reads them through both catalogs, and drops them again.</summary>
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

        public async Task<CatalogListing> GenericListAsync()
        {
            await using OpenedConnection opened = await Opener.OpenAsync(fixture.Spec, CancellationToken.None);
            return await new GenericCatalog().ListObjectsAsync(opened.Connection, CatalogLoader.DefaultObjectCap, CancellationToken.None);
        }

        public async Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> GenericDetailsAsync(IReadOnlyList<CatalogObjectRef> objects)
        {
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
