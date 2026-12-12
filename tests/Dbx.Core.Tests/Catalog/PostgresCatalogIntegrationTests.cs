using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The PostgreSQL catalog, through <see cref="CatalogLoader"/>, on the dedicated <c>dbx_tests</c> database. Each test creates its own
/// fixture with unique names in <c>public</c>: a parent table (identity key, unique constraint, a collation, a default, a column comment
/// that is a JSON object), a child (foreign key with ON DELETE CASCADE, a stored generated column, a serial, a check, indexes of each
/// kind), a view and a materialized view with JSON comments, and a partitioned table with two analysed partitions. The objects are
/// dropped in <c>finally</c>. The expected values are what PostgreSQL 16 gives for these definitions. Visible skip when the database is
/// not configured.
/// </summary>
[Collection(CatalogTests.Name)]
public sealed class PostgresCatalogIntegrationTests
{
    private static readonly CancellationToken NoCancel = CancellationToken.None;

    [PostgresFact]
    public async Task The_listing_has_the_fixture_objects_with_their_kinds_metadata_and_row_estimates()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogListing listing = await new CatalogLoader(opener).ListObjectsAsync(fixture.Spec, NoCancel);

            CatalogObject[] ours = listing.Objects.Where(obj => fixture.Names.Contains(obj.Ref.Name)).ToArray();
            Assert.Equal(
                [
                    (fixture.Child, CatalogObjectKind.Table, "", (long?)null),
                    (fixture.Mat, CatalogObjectKind.MaterializedView, "", 5L),
                    (fixture.Parent, CatalogObjectKind.Table, "comment=Parent table", 5L),
                    (fixture.Part, CatalogObjectKind.PartitionedTable, "", 7L),
                    (fixture.Part1, CatalogObjectKind.Table, "", 3L),
                    (fixture.Part2, CatalogObjectKind.Table, "", 4L),
                    (fixture.View, CatalogObjectKind.View, "owner=sales; rank=2", (long?)null),
                ],
                ours.Select(obj => (obj.Ref.Name, obj.Kind, Metadata(obj.Metadata), obj.RowEstimate)).ToArray());
            Assert.All(ours, obj => Assert.Equal(fixture.Schema, obj.Ref.Schema));
        });
    }

    [PostgresFact]
    public async Task The_listing_is_in_order_and_has_no_system_schemas()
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
            Assert.DoesNotContain(refs, obj => obj.Schema is "pg_catalog" or "information_schema" || obj.Schema!.StartsWith("pg_toast", StringComparison.Ordinal));
        });
    }

    [PostgresFact]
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

    [PostgresFact]
    public async Task The_parent_table_has_its_columns_with_identity_collation_defaults_and_comment_metadata()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails parent = await DetailsOfAsync(fixture, opener, fixture.ParentRef);

            Assert.Equal(
                [
                    (1, "id", "integer", false, (string?)null, "identity always", (string?)null, ""),
                    (2, "code", "character varying(20)", false, null, null, null, ""),
                    (3, "title", "text", false, null, null, "C", ""),
                    (4, "note", "text", true, "'none'::text", null, null, "label=Note; weight=1.50; opts={\"a\":[1,2]}"),
                ],
                parent.Columns!.Select(Column).ToArray());
            Assert.Equal(new[] { "comment=Parent table" }, parent.Metadata.Select(Entry));
            Assert.Equal("PRIMARY KEY (id)", Assert.Single(parent.Keys!, key => key.Kind == CatalogKeyKind.PrimaryKey).ConstraintSql);
            Assert.Equal("UNIQUE (code)", Assert.Single(parent.Keys!, key => key.Kind == CatalogKeyKind.Unique).ConstraintSql);
            Assert.All(parent.Indexes!, index => Assert.True(index.ConstraintBacked));

            // The indexes that back the primary key and the unique constraint are listed, flagged.
            Assert.Equal(
                [
                    ("pk_parent_" + fixture.Id, "btree", true, true, "id", "", (string?)null, false),
                    ("uq_parent_code_" + fixture.Id, "btree", true, false, "code", "", (string?)null, false),
                ],
                parent.Indexes!.OrderBy(index => index.Name, StringComparer.Ordinal).Select(Index).ToArray());
        });
    }

    [PostgresFact]
    public async Task The_child_table_has_generated_and_serial_columns_and_its_indexes_come_with_order_filter_expression_and_includes()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails child = await DetailsOfAsync(fixture, opener, fixture.ChildRef);

            Assert.Equal(
                [
                    (1, "id", "integer", false, (string?)null, (string?)null, (string?)null, ""),
                    (2, "parent_id", "integer", false, null, null, null, ""),
                    (3, "a", "integer", false, null, null, null, ""),
                    (4, "b", "integer", false, null, null, null, ""),
                    (5, "label", "text", true, null, null, null, ""),
                    (6, "total", "integer", true, null, "generated: (a + b)", null, ""),
                    (7, "n", "integer", false, "nextval('" + fixture.Child + "_n_seq'::regclass)", null, null, ""),
                ],
                child.Columns!.Select(Column).ToArray());

            CatalogIndex partial = Assert.Single(child.Indexes!, index => index.Name == fixture.Child + "_b_partial");
            Assert.Contains("WHERE (b > 0)", partial.CreateSql);
            CatalogIndex expression = Assert.Single(child.Indexes!, index => index.Name == fixture.Child + "_lower");
            Assert.Contains("lower(label)", expression.CreateSql);
            CatalogIndex included = Assert.Single(child.Indexes!, index => index.Name == fixture.Child + "_incl");
            Assert.Contains("INCLUDE (b)", included.CreateSql);
            Assert.False(Assert.Single(child.Indexes!, index => index.Name == fixture.Child + "_uq_b").ConstraintBacked);
            Assert.True(Assert.Single(child.Indexes!, index => index.Primary == true).ConstraintBacked);
            Assert.All(child.Indexes!, index => Assert.StartsWith("CREATE ", index.CreateSql));

            Assert.Equal(
                [
                    (fixture.Child + "_ab", "btree", false, false, "a, b desc", "", (string?)null, false),
                    (fixture.Child + "_b_partial", "btree", false, false, "b", "", "(b > 0)", false),
                    (fixture.Child + "_incl", "btree", false, false, "a", "b", (string?)null, false),
                    (fixture.Child + "_lower", "btree", false, false, "lower(label)", "", (string?)null, false),
                    (fixture.Child + "_uq_b", "btree", true, false, "b", "", (string?)null, false),
                    ("pk_child_" + fixture.Id, "btree", true, true, "id", "", (string?)null, false),
                ],
                child.Indexes!.OrderBy(index => index.Name, StringComparer.Ordinal).Select(Index).ToArray());
        });
    }

    [PostgresFact]
    public async Task A_foreign_key_reference_does_not_make_a_standalone_unique_index_constraint_backed()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            await ExecuteAsync(opener, fixture, [$"alter table \"{fixture.Child}\" add foreign key (b) references \"{fixture.Child}\" (b)"]);
            await ExecuteAsync(opener, fixture, [$"alter table \"{fixture.Child}\" add constraint \"ex_{fixture.Id}\" exclude using gist (int4range(a, b) with &&)"]);
            CatalogDetails child = await DetailsOfAsync(fixture, opener, fixture.ChildRef);
            Assert.False(Assert.Single(child.Indexes!, index => index.Name == fixture.Child + "_uq_b").ConstraintBacked);
            Assert.True(Assert.Single(child.Indexes!, index => index.Name == "ex_" + fixture.Id).ConstraintBacked);
        });
    }

    [PostgresFact]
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
                    ("ck_child_a_" + fixture.Id, CatalogKeyKind.Check, "", null, "", null, null, "CHECK ((a > 0))", false),
                ],
                child.Keys!.Select(Key).ToArray());
        });
    }

    [PostgresFact]
    public async Task The_view_and_the_materialized_view_have_their_columns_and_definitions_and_the_view_has_its_comment_metadata()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            CatalogDetails view = await DetailsOfAsync(fixture, opener, fixture.ViewRef);
            CatalogDetails mat = await DetailsOfAsync(fixture, opener, fixture.MatRef);

            Assert.Equal(
                [(1, "id", "integer", true, (string?)null, (string?)null, (string?)null, ""), (2, "code", "character varying(20)", true, null, null, null, "")],
                view.Columns!.Select(Column).ToArray());
            Assert.Equal(new[] { "owner=sales", "rank=2" }, view.Metadata.Select(Entry));
            Assert.Equal(fixture.ViewDefinition, view.Definition);
            Assert.Equal(
                [(1, "id", "integer", true, (string?)null, (string?)null, (string?)null, "")],
                mat.Columns!.Select(Column).ToArray());
            Assert.Equal(fixture.MatDefinition, mat.Definition);
            Assert.Empty(mat.Keys!);
        });
    }

    [PostgresFact]
    public async Task The_partitioned_table_and_its_partitions_are_listed_and_have_their_columns()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await new CatalogLoader(opener).LoadDetailsAsync(
                fixture.Spec,
                [fixture.PartRef, fixture.Part1Ref, fixture.Part2Ref],
                NoCancel);

            foreach (CatalogObjectRef partition in new[] { fixture.PartRef, fixture.Part1Ref, fixture.Part2Ref })
            {
                Assert.Equal(
                    [(1, "id", "integer", false, (string?)null, (string?)null, (string?)null, ""), (2, "v", "text", true, null, null, null, "")],
                    details[partition].Columns!.Select(Column).ToArray());
                Assert.Empty(details[partition].Keys!);
            }
        });
    }

    [PostgresFact]
    public async Task An_absent_object_has_no_entry_and_a_duplicate_is_read_once()
    {
        await WithFixtureAsync(async (fixture, opener) =>
        {
            var missing = new CatalogObjectRef(fixture.Schema, "dbx_missing_" + Guid.NewGuid().ToString("N"));

            IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await new CatalogLoader(opener).LoadDetailsAsync(
                fixture.Spec,
                [fixture.ParentRef, missing, fixture.ParentRef],
                NoCancel);

            Assert.Single(details);
            Assert.Equal(4, details[fixture.ParentRef].Columns!.Count);
        });
    }

    [PostgresFact]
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

    [PostgresFact]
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

    [PostgresFact]
    public async Task A_column_search_matches_the_column_comment_as_stored_ignoring_case()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            CatalogColumnSearch result = await new CatalogLoader(opener).SearchColumnsAsync(search.Spec, "SALES TEAM " + search.Id, NoCancel);

            Assert.Equal([(search.Comment, "info")], Ours(result, search));
        });
    }

    [PostgresFact]
    public async Task A_column_search_matches_the_wildcard_characters_literally()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            var loader = new CatalogLoader(opener);

            // Each text is matched as it is written: % is not any text, _ is not any character, \ is a backslash.
            Assert.Equal([(search.Literal, "a%b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a%b" + search.Id, NoCancel), search));
            Assert.Equal([(search.Literal, "a_b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a_b" + search.Id, NoCancel), search));
            Assert.Equal([(search.Literal, "a\\b" + search.Id)], Ours(await loader.SearchColumnsAsync(search.Spec, "a\\b" + search.Id, NoCancel), search));
        });
    }

    [PostgresFact]
    public async Task A_column_search_does_not_match_object_comments_or_system_objects_and_empty_text_is_no_search()
    {
        await WithSearchFixtureAsync(async (search, opener) =>
        {
            var loader = new CatalogLoader(opener);

            // The table's own comment is metadata of the object, not of a column.
            Assert.Empty(Ours(await loader.SearchColumnsAsync(search.Spec, "Object only " + search.Id, NoCancel), search));

            // The catalog's own tables have columns with this name; none of the system objects may be returned.
            CatalogColumnSearch system = await loader.SearchColumnsAsync(search.Spec, "relname", NoCancel);
            Assert.DoesNotContain(system.Matches, match => match.Ref.Schema is "pg_catalog" or "information_schema");

            CatalogColumnSearch empty = await loader.SearchColumnsAsync(search.Spec, string.Empty, NoCancel);
            Assert.Empty(empty.Matches);
            Assert.False(empty.Capped);
        });
    }

    [PostgresFact]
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

    // The columns of an index as "name" or "name desc", in key order.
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
    /// The objects of the column search tests, with names unique to the test: a table with a column named after the id (and an
    /// object comment that must not match), a table whose column has a comment, a table whose column names hold the wildcard characters,
    /// and a view with a column named after the id.
    /// </summary>
    private sealed class SearchFixture
    {
        private SearchFixture(ConnectionSpec spec, string id)
        {
            Spec = spec;
            Id = id;
            Name = "dbx_cat_name_" + id;
            Comment = "dbx_cat_comment_" + id;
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
            var spec = new ConnectionSpec(TestDatabases.Database, KnownProviders.PostgreSql.InvariantName, KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString(), [], []);
            return new SearchFixture(spec, id);
        }

        public IReadOnlyList<string> CreateStatements() =>
        [
            $"create table {Q(Name)} ({Q("needle_" + Id)} integer, x integer)",
            $"comment on table {Q(Name)} is 'Object only {Id}'",
            $"create table {Q(Comment)} (info integer, plain integer)",
            $"comment on column {Q(Comment)}.info is 'Sales Team {Id}'",
            $"create table {Q(Literal)} ({Q("a%b" + Id)} integer, {Q("axb" + Id)} integer, {Q("a_b" + Id)} integer, {Q("a\\b" + Id)} integer)",
            $"create view {Q(View)} as select 1 as {Q("needle_" + Id)}",
        ];

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop view if exists {Q(View)}",
            $"drop table if exists {Q(Literal)}",
            $"drop table if exists {Q(Comment)}",
            $"drop table if exists {Q(Name)}",
        ];

        private static string Q(string name) => "\"" + name + "\"";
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
            Mat = "dbx_cat_mat_" + id;
            Part = "dbx_cat_part_" + id;
            Part1 = Part + "_p1";
            Part2 = Part + "_p2";
        }

        public ConnectionSpec Spec { get; }

        public string Id { get; }

        public string Schema => "public";

        public string Parent { get; }

        public string Child { get; }

        public string View { get; }

        public string Mat { get; }

        public string Part { get; }

        public string Part1 { get; }

        public string Part2 { get; }

        public CatalogObjectRef ParentRef => new(Schema, Parent);

        public CatalogObjectRef ChildRef => new(Schema, Child);

        public CatalogObjectRef ViewRef => new(Schema, View);

        public CatalogObjectRef MatRef => new(Schema, Mat);

        public CatalogObjectRef PartRef => new(Schema, Part);

        public CatalogObjectRef Part1Ref => new(Schema, Part1);

        public CatalogObjectRef Part2Ref => new(Schema, Part2);

        public string ForeignKey => "fk_child_parent_" + Id;

        public IReadOnlySet<string> Names => new HashSet<string>(StringComparer.Ordinal) { Parent, Child, View, Mat, Part, Part1, Part2 };

        // The definitions as PostgreSQL 16 gives them with pg_get_viewdef(oid, true): pretty-printed, with a leading space, and the
        // columns unqualified because the view has one source.
        public string ViewDefinition => " SELECT id,\n    code\n   FROM " + Parent + ";";

        public string MatDefinition => " SELECT id\n   FROM " + Parent + ";";

        public static Fixture Create()
        {
            string id = Guid.NewGuid().ToString("N");
            var spec = new ConnectionSpec(TestDatabases.Database, KnownProviders.PostgreSql.InvariantName, KnownProviders.PostgreSql, TestDatabases.PostgresConnectionString(), [], []);
            return new Fixture(spec, id);
        }

        public IReadOnlyList<string> CreateStatements() =>
        [
            $"create table {Q(Parent)} (id integer generated always as identity, code varchar(20) not null, "
                + $"title text collate \"C\" not null, note text default 'none', "
                + $"constraint {Q("pk_parent_" + Id)} primary key (id), constraint {Q("uq_parent_code_" + Id)} unique (code))",
            $"comment on table {Q(Parent)} is 'Parent table'",
            $"comment on column {Q(Parent)}.note is '{{\"label\":\"Note\",\"weight\":1.50,\"opts\":{{\"a\":[1,2]}}}}'",
            $"insert into {Q(Parent)} (code, title) values ('a', 'x'), ('b', 'y'), ('c', 'z'), ('d', 'w'), ('e', 'v')",
            $"create table {Q(Child)} (id integer not null, parent_id integer not null, a integer not null, b integer not null, label text, "
                + "total integer generated always as (a + b) stored, n serial, "
                + $"constraint {Q("pk_child_" + Id)} primary key (id), "
                + $"constraint {Q(ForeignKey)} foreign key (parent_id) references {Q(Parent)} (id) on delete cascade, "
                + $"constraint {Q("ck_child_a_" + Id)} check (a > 0))",
            $"create index {Q(Child + "_ab")} on {Q(Child)} (a, b desc)",
            $"create index {Q(Child + "_b_partial")} on {Q(Child)} (b) where b > 0",
            $"create index {Q(Child + "_lower")} on {Q(Child)} (lower(label))",
            $"create index {Q(Child + "_incl")} on {Q(Child)} (a) include (b)",
            $"create unique index {Q(Child + "_uq_b")} on {Q(Child)} (b)",
            $"create view {Q(View)} as select id, code from {Q(Parent)}",
            $"comment on view {Q(View)} is '{{\"owner\":\"sales\",\"rank\":2}}'",
            $"create materialized view {Q(Mat)} as select id from {Q(Parent)}",
            $"create table {Q(Part)} (id integer not null, v text) partition by range (id)",
            $"create table {Q(Part1)} partition of {Q(Part)} for values from (1) to (6)",
            $"create table {Q(Part2)} partition of {Q(Part)} for values from (6) to (11)",
            $"insert into {Q(Part1)} select g, 'p' from generate_series(1, 3) g",
            $"insert into {Q(Part2)} select g, 'q' from generate_series(6, 9) g",
            $"analyze {Q(Parent)}",
            $"analyze {Q(Mat)}",
            $"analyze {Q(Part1)}",
            $"analyze {Q(Part2)}",
        ];

        public IReadOnlyList<string> DropStatements() =>
        [
            $"drop materialized view if exists {Q(Mat)}",
            $"drop view if exists {Q(View)}",
            $"drop table if exists {Q(Child)}",
            $"drop table if exists {Q(Parent)}",
            $"drop table if exists {Q(Part)} cascade",
        ];

        private static string Q(string name) => "\"" + name + "\"";
    }
}
