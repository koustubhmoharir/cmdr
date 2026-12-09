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

    [SqlServerFact]
    public async Task A_column_search_finds_the_objects_with_a_column_whose_name_matches_ignoring_case_and_lists_it_once_per_column()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            // The upper-cased text matches the lower-cased column name of the table and of the view; the table's other column does not match.
            CatalogColumnSearch result = await new CatalogLoader(opener).SearchColumnsAsync(search.Spec, "NEEDLE_" + search.Id, NoCancel);

            Assert.Equal(
                [(search.Name, "needle_" + search.Id), (search.View, "needle_" + search.Id)],
                Ours(result, search));
            Assert.False(result.Capped);
        });
    }

    [SqlServerFact]
    public async Task A_column_search_matches_an_extended_property_of_the_column_ignoring_case()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            CatalogColumnSearch result = await new CatalogLoader(opener).SearchColumnsAsync(search.Spec, "SALES TEAM " + search.Id, NoCancel);

            Assert.Equal([(search.Comment, "info")], Ours(result, search));
        });
    }

    [SqlServerFact]
    public async Task A_column_search_matches_the_wildcard_and_bracket_characters_literally()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            var loader = new CatalogLoader(opener);

            // Each text is matched as it is written: % is not any text, _ is not any character, [ and ] are not a character set, \ is a backslash.
            Assert.Equal([(search.Literal, "a%b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a%b" + search.Id, NoCancel), search));
            Assert.Equal([(search.Literal, "a_b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a_b" + search.Id, NoCancel), search));
            Assert.Equal([(search.Literal, "a[b]" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a[b]" + search.Id, NoCancel), search));
            Assert.Equal([(search.Literal, "a\\b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a\\b" + search.Id, NoCancel), search));
        });
    }

    [SqlServerFact]
    public async Task A_column_search_does_not_match_object_properties_or_system_objects_and_empty_text_is_no_search()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            var loader = new CatalogLoader(opener);

            // The table's own extended property is metadata of the object, not of a column.
            Assert.Empty(Ours(await loader.SearchColumnsAsync(search.Spec, "Object only " + search.Id, NoCancel), search));

            // The system views have columns of their own; none of the system objects may be returned.
            CatalogColumnSearch system = await loader.SearchColumnsAsync(search.Spec, "is_ms_shipped", NoCancel);
            Assert.DoesNotContain(system.Matches, match => match.Ref.Schema is "sys" or "INFORMATION_SCHEMA");

            CatalogColumnSearch empty = await loader.SearchColumnsAsync(search.Spec, string.Empty, NoCancel);
            Assert.Empty(empty.Matches);
            Assert.False(empty.Capped);
        });
    }

    [SqlServerFact]
    public async Task A_column_search_keeps_the_first_objects_in_listing_order_and_says_so()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            CatalogColumnSearch capped = await new CatalogLoader(opener, 1).SearchColumnsAsync(search.Spec, "NEEDLE_" + search.Id, NoCancel);

            Assert.True(capped.Capped);
            Assert.Equal([search.Name], capped.Matches.Select(match => match.Ref.Name));
        });
    }

    // The matching objects of the fixture, as (name, its matching columns joined by ", "), in the result's order.
    private static (string Name, string Columns)[] Ours(CatalogColumnSearch result, SearchFixture search) =>
        result.Matches
            .Where(match => search.Names.Contains(match.Ref.Name))
            .Select(match => (match.Ref.Name, string.Join(", ", match.Columns)))
            .ToArray();

    // Runs a test on a fresh search fixture, and drops its objects afterwards whether the test passed or not.
    private static async Task WithSearchFixtureAsync(Func<SearchFixture, ConnectionOpener, Task> test)
    {
        SearchFixture fixture = SearchFixture.Create();
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));
        try
        {
            await ExecuteAsync(opener, fixture.Spec, fixture.CreateStatements());
            await test(fixture, opener);
        }
        finally
        {
            await ExecuteAsync(opener, fixture.Spec, fixture.DropStatements());
        }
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

    private static Task ExecuteAsync(ConnectionOpener opener, Fixture fixture, IReadOnlyList<string> statements) =>
        ExecuteAsync(opener, fixture.Spec, statements);

    private static async Task ExecuteAsync(ConnectionOpener opener, ConnectionSpec spec, IReadOnlyList<string> statements)
    {
        await using OpenedConnection opened = await opener.OpenAsync(spec, NoCancel);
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

    /// <summary>
    /// The objects of the column search tests, with names unique to the test: a table with a column named after the id and an object
    /// property that must not match, a table whose column has an extended property, a table whose column names hold the wildcard and
    /// bracket characters, and a view with a column named after the id.
    /// </summary>
    private sealed class SearchFixture
    {
        private SearchFixture(ConnectionSpec spec, string id)
        {
            Spec = spec;
            Id = id;
            Name = "dbx_cat_name_" + id;
            Comment = "dbx_cat_prop_" + id;
            Literal = "dbx_cat_lit_" + id;
            View = "dbx_cat_view_" + id;
        }

        public ConnectionSpec Spec { get; }

        public string Id { get; }

        public string Name { get; }

        public string Comment { get; }

        public string Literal { get; }

        public string View { get; }

        public IReadOnlySet<string> Names => new HashSet<string>(StringComparer.Ordinal) { Name, Comment, Literal, View };

        public static SearchFixture Create()
        {
            string id = Guid.NewGuid().ToString("N");
            var spec = new ConnectionSpec(TestDatabases.Database, KnownProviders.SqlServer.InvariantName, KnownProviders.SqlServer, TestDatabases.SqlServerConnectionString(), [], []);
            return new SearchFixture(spec, id);
        }

        public IReadOnlyList<string> CreateStatements() =>
        [
            $"create table {Q(Name)} ({Q("needle_" + Id)} int null, x int null)",
            Property("owner", "N'Object only " + Id + "'", "TABLE", Name),
            $"create table {Q(Comment)} (info int null, plain int null)",
            Property("MS_Description", "N'Sales Team " + Id + "'", "TABLE", Comment, "COLUMN", "info"),
            $"create table {Q(Literal)} ({Q("a%b" + Id)} int null, {Q("axb" + Id)} int null, {Q("a_b" + Id)} int null, "
                + $"{Q("a\\b" + Id)} int null, {Q("a[b]" + Id)} int null, {Q("ab" + Id)} int null)",
            $"create view {Q(View)} as select 1 as {Q("needle_" + Id)}",
        ];

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop view if exists {Q(View)}",
            $"drop table if exists {Q(Literal)}",
            $"drop table if exists {Q(Comment)}",
            $"drop table if exists {Q(Name)}",
        ];

        // An extended property on the table (level 2 absent) or on one of its columns. The value is an SQL literal.
        private string Property(string name, string valueSql, string objectType, string objectName, string? columnType = null, string? column = null)
        {
            string level2 = columnType is null
                ? string.Empty
                : $", @level2type = N'{columnType}', @level2name = N'{column}'";
            return $"exec sys.sp_addextendedproperty @name = N'{name}', @value = {valueSql}, "
                + $"@level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'{objectType}', @level1name = N'{objectName}'"
                + level2;
        }

        // A bracketed name, with its closing bracket doubled inside (the column of the literal test has brackets in its name).
        private static string Q(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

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
