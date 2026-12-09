using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The SQL Server catalog, through <see cref="CatalogLoader"/>, on the dedicated <c>dbx_tests</c> database. Each test creates its own
/// fixture with unique names in <c>dbo</c>: a parent table (identity key, unique constraint, a collation that is not the database's, a
/// default, extended properties on the table and on two columns, one of them an int), a child (foreign key with ON DELETE CASCADE, a
/// computed and a persisted computed column, a rowversion, a check, indexes of each kind, one disabled), and a view with an extended
/// property. The objects are dropped in <c>finally</c>. The expected values are what SQL Server gives for these definitions. Visible skip
/// when the database is not configured.
/// </summary>
[Collection(CatalogTests.Name)]
public sealed class SqlServerCatalogIntegrationTests
{
    private static readonly CancellationToken NoCancel = CancellationToken.None;

    [SqlServerFact]
    public async Task The_listing_has_the_fixture_objects_with_their_kinds_metadata_and_row_estimates()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogListing listing = await new CatalogLoader(opener).ListObjectsAsync(fixture.Spec, NoCancel);

            CatalogObject[] ours = listing.Objects.Where(obj => fixture.Names.Contains(obj.Ref.Name)).ToArray();
            Assert.Equal(
                [
                    (fixture.Child, CatalogObjectKind.Table, "", 2L),
                    (fixture.Parent, CatalogObjectKind.Table, "MS_Description=Parent table; owner=sales", 3L),
                    (fixture.View, CatalogObjectKind.View, "owner=sales", (long?)null),
                ],
                ours.Select(obj => (obj.Ref.Name, obj.Kind, Metadata(obj.Metadata), obj.RowEstimate)).ToArray());
            Assert.All(ours, obj => Assert.Equal(fixture.Schema, obj.Ref.Schema));
        });
    }

    [SqlServerFact]
    public async Task The_listing_is_in_order_and_has_no_system_schemas_or_shipped_objects()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogListing listing = await new CatalogLoader(opener).ListObjectsAsync(fixture.Spec, NoCancel);

            IReadOnlyList<CatalogObjectRef> refs = listing.Objects.Select(obj => obj.Ref).ToList();
            IEnumerable<CatalogObjectRef> sorted = refs
                .OrderBy(obj => obj.Schema, StringComparer.OrdinalIgnoreCase)
                .ThenBy(obj => obj.Schema, StringComparer.Ordinal)
                .ThenBy(obj => obj.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(obj => obj.Name, StringComparer.Ordinal);
            Assert.Equal(sorted, refs);
            Assert.DoesNotContain(refs, obj => obj.Schema is "sys" or "INFORMATION_SCHEMA");
        });
    }

    [SqlServerFact]
    public async Task A_cap_keeps_the_first_objects_in_order_and_says_so()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogListing all = await new CatalogLoader(opener).ListObjectsAsync(fixture.Spec, NoCancel);
            CatalogListing capped = await new CatalogLoader(opener, 2).ListObjectsAsync(fixture.Spec, NoCancel);

            Assert.True(capped.Capped);
            Assert.Equal(all.Objects.Take(2).Select(obj => obj.Ref), capped.Objects.Select(obj => obj.Ref));
        });
    }

    [SqlServerFact]
    public async Task The_parent_table_has_its_columns_with_identity_collation_defaults_and_extended_properties()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails parent = await DetailsOfAsync(fixture, opener, fixture.ParentRef);

            Assert.Equal(
                [
                    (1, "id", "int", false, (string?)null, "identity(1,1)", (string?)null, ""),
                    (2, "code", "varchar(20)", false, null, null, null, "MS_Description=Business code"),
                    (3, "title", "nvarchar(50)", false, null, null, "Latin1_General_CS_AS", ""),
                    (4, "note", "nvarchar(max)", true, "(N'none')", null, null, ""),
                    (5, "amount", "decimal(10,2)", true, null, null, null, "scale=2"),
                ],
                parent.Columns!.Select(Column).ToArray());
            Assert.Equal(["MS_Description=Parent table", "owner=sales"], parent.Metadata.Select(Entry));

            // The indexes that back the primary key and the unique constraint are listed, flagged.
            Assert.Equal(
                [
                    ("pk_parent_" + fixture.Id, "CLUSTERED", true, true, "id", "", (string?)null, false),
                    ("uq_parent_code_" + fixture.Id, "NONCLUSTERED", true, false, "code", "", (string?)null, false),
                ],
                parent.Indexes!.OrderBy(index => index.Name, StringComparer.Ordinal).Select(Index).ToArray());
        });
    }

    [SqlServerFact]
    public async Task The_child_table_has_computed_and_rowversion_columns_and_its_indexes_come_with_order_filter_includes_and_disabled()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails child = await DetailsOfAsync(fixture, opener, fixture.ChildRef);

            Assert.Equal(
                [
                    (1, "id", "int", false, (string?)null, (string?)null, (string?)null, ""),
                    (2, "parent_id", "int", false, null, null, null, ""),
                    (3, "a", "int", false, null, null, null, ""),
                    (4, "b", "int", false, null, null, null, ""),
                    (5, "label", "varchar(50)", true, null, null, null, ""),
                    (6, "total", "int", fixture.ComputedNullable, null, "computed: ([a]+[b])", null, ""),
                    (7, "total_stored", "int", fixture.ComputedNullable, null, "computed persisted: ([a]*[b])", null, ""),
                    (8, "stamp", "rowversion", false, null, "rowversion", null, ""),
                ],
                child.Columns!.Select(Column).ToArray());

            Assert.Equal(
                [
                    (fixture.Child + "_ab", "NONCLUSTERED", false, false, "a, b desc", "", (string?)null, false),
                    (fixture.Child + "_b_filtered", "NONCLUSTERED", false, false, "b", "", "([b]>(0))", false),
                    (fixture.Child + "_disabled", "NONCLUSTERED", false, false, "label", "", (string?)null, true),
                    (fixture.Child + "_incl", "NONCLUSTERED", false, false, "a", "label", (string?)null, false),
                    ("pk_child_" + fixture.Id, "CLUSTERED", true, true, "id", "", (string?)null, false),
                ],
                child.Indexes!.OrderBy(index => index.Name, StringComparer.Ordinal).Select(Index).ToArray());
        });
    }

    [SqlServerFact]
    public async Task The_keys_come_in_both_directions_with_their_actions_and_the_check_constraint()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails parent = await DetailsOfAsync(fixture, opener, fixture.ParentRef);
            CatalogDetails child = await DetailsOfAsync(fixture, opener, fixture.ChildRef);

            Assert.Equal(
                [
                    ("pk_parent_" + fixture.Id, CatalogKeyKind.PrimaryKey, "id", (string?)null, "", (string?)null, (string?)null, (string?)null, false),
                    ("uq_parent_code_" + fixture.Id, CatalogKeyKind.Unique, "code", null, "", null, null, null, false),
                    (fixture.ForeignKey, CatalogKeyKind.ForeignKey, "parent_id", fixture.Schema + "." + fixture.Child, "id", "CASCADE", "NO ACTION", null, true),
                ],
                parent.Keys!.Select(Key).ToArray());
            Assert.Equal(
                [
                    ("pk_child_" + fixture.Id, CatalogKeyKind.PrimaryKey, "id", (string?)null, "", (string?)null, (string?)null, (string?)null, false),
                    (fixture.ForeignKey, CatalogKeyKind.ForeignKey, "parent_id", fixture.Schema + "." + fixture.Parent, "id", "CASCADE", "NO ACTION", null, false),
                    ("ck_child_a_" + fixture.Id, CatalogKeyKind.Check, "", null, "", null, null, "CHECK ([a]>(0))", false),
                ],
                child.Keys!.Select(Key).ToArray());
        });
    }

    [SqlServerFact]
    public async Task The_view_has_its_columns_its_definition_and_its_extended_property_and_no_indexes_or_keys()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails view = await DetailsOfAsync(fixture, opener, fixture.ViewRef);

            Assert.Equal(
                [(1, "id", "int", false, (string?)null, (string?)null, (string?)null, ""), (2, "code", "varchar(20)", false, null, null, null, "")],
                view.Columns!.Select(Column).ToArray());
            Assert.Equal(["owner=sales"], view.Metadata.Select(Entry));
            Assert.Equal(fixture.ViewDefinition, view.Definition);
            Assert.Empty(view.Indexes!);
            Assert.Empty(view.Keys!);
        });
    }

    [SqlServerFact]
    public async Task An_absent_object_and_a_system_object_have_no_entry_and_a_duplicate_is_read_once()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            var missing = new CatalogObjectRef(fixture.Schema, "dbx_missing_" + Guid.NewGuid().ToString("N"));
            var system = new CatalogObjectRef("sys", "objects");

            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await new CatalogLoader(opener).LoadDetailsAsync(
                fixture.Spec,
                [fixture.ParentRef, missing, system, fixture.ParentRef],
                NoCancel);

            Assert.Single(details);
            Assert.Equal(5, details[fixture.ParentRef].Columns!.Count);
        });
    }

    [SqlServerFact]
    public async Task A_cancelled_load_gives_OperationCanceledException()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            var loader = new CatalogLoader(opener);
            var cancelled = new CancellationToken(true);

            await Assert.ThrowsAsync<OperationCanceledException>(() => loader.ListObjectsAsync(fixture.Spec, cancelled));
            await Assert.ThrowsAsync<OperationCanceledException>(() => loader.LoadDetailsAsync(fixture.Spec, [fixture.ParentRef], cancelled));
        });
    }

    // Runs a test on a fresh fixture, and drops the fixture's objects afterwards whether the test passed or not.
    private static async Task WithFixtureAsync(Func<Fixture, ConnectionOpener, Task> test)
    {
        Fixture fixture = Fixture.Create();
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        try
        {
            await ExecuteAsync(opener, fixture, fixture.CreateStatements());
            await test(fixture, opener);
        }
        finally
        {
            await ExecuteAsync(opener, fixture, fixture.DropStatements());
        }
    }

    private static async Task<CatalogDetails> DetailsOfAsync(Fixture fixture, ConnectionOpener opener, CatalogObjectRef reference)
    {
        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await new CatalogLoader(opener).LoadDetailsAsync(
            fixture.Spec,
            [reference],
            NoCancel);
        return details[reference];
    }

    private static async Task ExecuteAsync(ConnectionOpener opener, Fixture fixture, IReadOnlyList<string> statements)
    {
        await using OpenedConnection opened = await opener.OpenAsync(fixture.Spec, NoCancel);
        foreach (string sql in statements)
        {
            using DbCommand command = opened.Connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static string Metadata(IReadOnlyList<MetadataEntry> entries) => string.Join("; ", entries.Select(Entry));

    private static string Entry(MetadataEntry entry) => entry.Key + "=" + entry.Value;

    private static (int, string, string, bool?, string?, string?, string?, string) Column(CatalogColumn column) =>
        (column.Ordinal, column.Name, column.DataType, column.Nullable, column.Default, column.Generation, column.Collation, Metadata(column.Metadata));

    // The columns of an index as "name" or "name desc", in key order; the included columns after them.
    private static (string Name, string Kind, bool? Unique, bool? Primary, string Columns, string Includes, string? Filter, bool? Disabled) Index(CatalogIndex index) =>
        (
            index.Name,
            index.Kind!,
            index.Unique,
            index.Primary,
            string.Join(", ", index.Columns.Select(column => column.Name + (column.Descending == true ? " desc" : ""))),
            string.Join(", ", index.Includes),
            index.Filter,
            index.Disabled);

    private static (string Name, CatalogKeyKind Kind, string Columns, string? Referenced, string ReferencedColumns, string? OnDelete, string? OnUpdate, string? Definition, bool Incoming) Key(CatalogKey key) =>
        (
            key.Name,
            key.Kind,
            string.Join(", ", key.Columns),
            key.Referenced is null ? null : key.Referenced.Schema + "." + key.Referenced.Name,
            string.Join(", ", key.ReferencedColumns),
            key.OnDelete,
            key.OnUpdate,
            key.Definition,
            key.Incoming);

    /// <summary>The objects a test creates: their names, and the statements that create and drop them.</summary>
    private sealed class Fixture
    {
        private Fixture(ConnectionSpec spec, string id)
        {
            Spec = spec;
            Id = id;
            Parent = "dbx_cat_parent_" + id;
            Child = "dbx_cat_child_" + id;
            View = "dbx_cat_view_" + id;
        }

        public ConnectionSpec Spec { get; }

        public string Id { get; }

        public string Schema => "dbo";

        public string Parent { get; }

        public string Child { get; }

        public string View { get; }

        public CatalogObjectRef ParentRef => new(Schema, Parent);

        public CatalogObjectRef ChildRef => new(Schema, Child);

        public CatalogObjectRef ViewRef => new(Schema, View);

        public string ForeignKey => "fk_child_parent_" + Id;

        public IReadOnlySet<string> Names => new HashSet<string>(StringComparer.Ordinal) { Parent, Child, View };

        // SQL Server's sys.columns reports a computed column as nullable whatever its expression, as the generic catalog's provider does.
        public bool ComputedNullable => true;

        // The view's statement, which is also the text SQL Server stores for it: the statement from its CREATE keyword on, as it was sent.
        public string ViewDefinition => $"create view {Q(Schema)}.{Q(View)} as select id, code from {Q(Schema)}.{Q(Parent)}";

        public static Fixture Create()
        {
            string id = Guid.NewGuid().ToString("N");
            var spec = new ConnectionSpec(TestDatabases.Database, KnownProviders.SqlServer.InvariantName, KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString(), [], []);
            return new Fixture(spec, id);
        }

        public IReadOnlyList<string> CreateStatements() =>
        [
            $"create table {Q(Parent)} ("
                + $"id int identity(1,1) not null constraint {Q("pk_parent_" + Id)} primary key, "
                + $"code varchar(20) not null constraint {Q("uq_parent_code_" + Id)} unique, "
                + "title nvarchar(50) collate Latin1_General_CS_AS not null, "
                + $"note nvarchar(max) null constraint {Q("df_parent_note_" + Id)} default N'none', "
                + "amount decimal(10,2) null)",
            Property("MS_Description", "N'Parent table'", "TABLE", Parent),
            Property("owner", "N'sales'", "TABLE", Parent),
            Property("MS_Description", "N'Business code'", "TABLE", Parent, "COLUMN", "code"),
            Property("scale", "2", "TABLE", Parent, "COLUMN", "amount"),
            $"insert into {Q(Parent)} (code, title) values ('a', N'x'), ('b', N'y'), ('c', N'z')",
            $"create table {Q(Child)} ("
                + $"id int not null constraint {Q("pk_child_" + Id)} primary key, "
                + "parent_id int not null, "
                + "a int not null, "
                + "b int not null, "
                + "label varchar(50) null, "
                + "total as (a + b), "
                + "total_stored as (a * b) persisted, "
                + "stamp rowversion, "
                + $"constraint {Q(ForeignKey)} foreign key (parent_id) references {Q(Parent)} (id) on delete cascade, "
                + $"constraint {Q("ck_child_a_" + Id)} check (a > 0))",
            $"create index {Q(Child + "_ab")} on {Q(Child)} (a, b desc)",
            $"create index {Q(Child + "_b_filtered")} on {Q(Child)} (b) where b > 0",
            $"create index {Q(Child + "_incl")} on {Q(Child)} (a) include (label)",
            $"create index {Q(Child + "_disabled")} on {Q(Child)} (label)",
            $"alter index {Q(Child + "_disabled")} on {Q(Child)} disable",
            $"insert into {Q(Child)} (id, parent_id, a, b, label) values (1, 1, 2, 3, 'p'), (2, 1, 4, 5, null)",
            ViewDefinition,
            Property("owner", "N'sales'", "VIEW", View),
        ];

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop view if exists {Q(View)}",
            $"drop table if exists {Q(Child)}",
            $"drop table if exists {Q(Parent)}",
        ];

        // An extended property on the object (level 2 absent) or on one of its columns. The value is an SQL literal.
        private string Property(string name, string valueSql, string objectType, string objectName, string? columnType = null, string? column = null)
        {
            string level2 = columnType is null
                ? string.Empty
                : $", @level2type = N'{columnType}', @level2name = N'{column}'";
            return $"exec sys.sp_addextendedproperty @name = N'{name}', @value = {valueSql}, "
                + $"@level0type = N'SCHEMA', @level0name = N'{Schema}', @level1type = N'{objectType}', @level1name = N'{objectName}'"
                + level2;
        }

        private static string Q(string name) => "[" + name + "]";
    }
}
