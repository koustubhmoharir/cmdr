using System.Data.Common;
using Dbx.Core.Catalog;
using Dbx.Core.Providers;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The generic catalog over fake connections that serve schema collections the test builds. The expected values are written out by
/// hand from the probe of SqlClient and Npgsql (and the ODBC documentation), not computed from the code under test.
/// </summary>
public sealed class GenericCatalogTests
{
    private static readonly GenericCatalog Catalog = new();

    [Fact]
    public async Task SqlClient_like_listing_keeps_base_tables_and_views_in_order_and_skips_system_objects()
    {
        FakeSchemaConnection fake = SqlClientSample();

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        Assert.Equal(
            new (string?, string, CatalogObjectKind)[]
            {
                ("dbo", "child", CatalogObjectKind.Table),
                ("dbo", "parent", CatalogObjectKind.Table),
                ("dbo", "v_parent", CatalogObjectKind.View),
                ("sales", "orders", CatalogObjectKind.Table),
            },
            Names(listing));
        Assert.False(listing.Capped);
    }

    [Fact]
    public async Task Npgsql_like_lower_case_columns_merge_views_from_Views_and_skip_system_schemas()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Views"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(
                ["table_catalog", "table_schema", "table_name", "table_type"],
                ["db", "public", "users", "BASE TABLE"],
                ["db", "public", "v_users", "VIEW"],
                ["db", "pg_catalog", "pg_class", "BASE TABLE"],
                ["db", "information_schema", "tables", "VIEW"],
                ["db", "pg_toast", "pg_toast_2619", "BASE TABLE"],
                ["db", "pg_temp_3", "scratch", "BASE TABLE"],
                ["db", "pgx", "kept", "BASE TABLE"]),
            "table_catalog", "table_schema", "table_name", "table_type");
        fake.Serve(
            "Views",
            SchemaTables.Create(
                ["table_catalog", "table_schema", "table_name", "check_option"],
                ["db", "public", "v_users", "NONE"],
                ["db", "public", "v_other", "NONE"]),
            "table_catalog", "table_schema", "table_name");

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        Assert.Equal(
            new (string?, string, CatalogObjectKind)[]
            {
                ("pgx", "kept", CatalogObjectKind.Table),
                ("public", "users", CatalogObjectKind.Table),
                ("public", "v_other", CatalogObjectKind.View),
                ("public", "v_users", CatalogObjectKind.View),
            },
            Names(listing));
    }

    [Fact]
    public async Task ODBC_like_listing_reads_TABLE_SCHEM_and_the_plain_TABLE_type()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(
                ["TABLE_CAT", "TABLE_SCHEM", "TABLE_NAME", "TABLE_TYPE"],
                ["db", "app", "orders", "TABLE"],
                ["db", "app", "order_view", "VIEW"],
                ["db", "app", "log", "SYSTEM TABLE"]),
            "TABLE_CAT", "TABLE_SCHEM", "TABLE_NAME", "TABLE_TYPE");

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        // Ordinal ignoring case: "S" sorts before "_" (the case-folded 'S' is 83, '_' is 95), so orders comes first.
        Assert.Equal(
            new (string?, string, CatalogObjectKind)[]
            {
                ("app", "orders", CatalogObjectKind.Table),
                ("app", "order_view", CatalogObjectKind.View),
            },
            Names(listing));
    }

    [Fact]
    public async Task Names_with_spaces_quotes_and_unicode_are_kept_exactly_and_sorted_ignoring_case_first()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"],
                ["my schema", "Order Lines", "BASE TABLE"],
                ["my schema", "it's", "BASE TABLE"],
                ["my schema", "naïve ü 表", "BASE TABLE"]),
            "TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE");

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        Assert.Equal(
            new (string?, string, CatalogObjectKind)[]
            {
                ("my schema", "it's", CatalogObjectKind.Table),
                ("my schema", "naïve ü 表", CatalogObjectKind.Table),
                ("my schema", "Order Lines", CatalogObjectKind.Table),
            },
            Names(listing));
    }

    [Theory]
    [InlineData(0, new string[0], true)]
    [InlineData(2, new[] { "child", "parent" }, true)]
    [InlineData(4, new[] { "child", "parent", "v_parent", "orders" }, false)]
    [InlineData(10, new[] { "child", "parent", "v_parent", "orders" }, false)]
    public async Task The_object_cap_keeps_the_first_objects_in_order_and_says_when_there_are_more(int cap, string[] expectedNames, bool capped)
    {
        FakeSchemaConnection fake = SqlClientSample();

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, cap, CancellationToken.None);

        Assert.Equal(expectedNames, listing.Objects.Select(obj => obj.Ref.Name));
        Assert.Equal(capped, listing.Capped);
    }

    [Theory]
    [InlineData(typeof(NotSupportedException))]
    [InlineData(typeof(ArgumentException))]
    public async Task A_listed_collection_the_provider_refuses_is_read_as_not_listed(Type refusal)
    {
        FakeSchemaConnection fake = SqlClientSample();
        fake.Refuse("Views", (Exception)Activator.CreateInstance(refusal, "refused")!);

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        // v_parent is still listed: the Tables collection has it as a VIEW row.
        Assert.Equal(
            new (string?, string, CatalogObjectKind)[]
            {
                ("dbo", "child", CatalogObjectKind.Table),
                ("dbo", "parent", CatalogObjectKind.Table),
                ("dbo", "v_parent", CatalogObjectKind.View),
                ("sales", "orders", CatalogObjectKind.Table),
            },
            Names(listing));
    }

    [Fact]
    public async Task An_unlisted_collection_is_never_asked_for()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "parent", "BASE TABLE"]),
            "TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE");
        fake.Serve("Views", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME"], ["dbo", "v"]));

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None);

        Assert.Equal(["MetaDataCollections", "Tables"], fake.Asked.Select(request => request.Collection));
        Assert.Equal(["dbo.parent"], listing.Objects.Select(obj => obj.Ref.Schema + "." + obj.Ref.Name));
    }

    [Fact]
    public async Task Details_of_a_table_read_the_columns_indexes_and_foreign_keys_of_that_table_with_its_restriction_numbers()
    {
        FakeSchemaConnection fake = SqlClientSample();
        var parent = new CatalogObjectRef("dbo", "parent");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
            await Catalog.LoadDetailsAsync(fake, [parent], CancellationToken.None);

        Assert.Equal(
            new[]
            {
                "Tables: [-, dbo, parent]",
                "Views: [-, dbo, parent]",
                "Columns: [-, dbo, parent]",
                "Indexes: [-, dbo, parent]",
                "IndexColumns: [-, dbo, parent]",
                "ForeignKeys: [-, dbo, parent]",
            },
            fake.Asked.Where(request => request.Collection != "MetaDataCollections" && request.Collection != "Restrictions").Select(Describe));
        Assert.Equal(
            new (int, string, string, bool?, string?, string?, string?)[]
            {
                (1, "id", "int", false, null, null, null),
                (2, "name", "varchar(50)", false, null, null, null),
                (3, "note", "nvarchar(max)", true, "(N'none')", null, null),
            },
            Columns(details[parent].Columns));
        Assert.Equal(
            new (string, string?, string)[] { ("pk_parent", "CLUSTERED", "id"), ("uq_parent_name", "NONCLUSTERED", "name") },
            Indexes(details[parent].Indexes));
        Assert.Empty(details[parent].Keys!);
        Assert.Empty(details[parent].Metadata);
        Assert.Null(details[parent].Definition);
    }

    [Fact]
    public async Task Columns_are_in_ordinal_order_even_when_the_rows_are_not_and_indexes_keep_key_order()
    {
        FakeSchemaConnection fake = SqlClientSample();
        var child = new CatalogObjectRef("dbo", "child");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [child], CancellationToken.None);

        Assert.Equal(
            new (int, string, string, bool?, string?, string?, string?)[]
            {
                (1, "id", "int", false, null, null, null),
                (2, "parent_id", "int", false, null, null, null),
                (3, "amount", "decimal(10,2)", true, null, null, null),
            },
            Columns(details[child].Columns));
        Assert.Equal(
            new (string, string?, string)[] { ("ix_child_amount", "NONCLUSTERED", "amount, parent_id") },
            Indexes(details[child].Indexes));
    }

    [Fact]
    public async Task Foreign_keys_are_listed_by_name_and_kind_with_no_columns_or_references_in_the_generic_catalog()
    {
        FakeSchemaConnection fake = SqlClientSample();
        var child = new CatalogObjectRef("dbo", "child");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [child], CancellationToken.None);

        CatalogKey key = Assert.Single(details[child].Keys!);
        Assert.Equal("fk_child_parent", key.Name);
        Assert.Equal(CatalogKeyKind.ForeignKey, key.Kind);
        Assert.Empty(key.Columns);
        Assert.Null(key.Referenced);
        Assert.Empty(key.ReferencedColumns);
        Assert.False(key.Incoming);
    }

    [Fact]
    public async Task A_view_and_a_table_without_indexes_have_empty_sections_and_an_absent_object_has_no_entry()
    {
        FakeSchemaConnection fake = SqlClientSample();
        var view = new CatalogObjectRef("dbo", "v_parent");
        var orders = new CatalogObjectRef("sales", "orders");
        var missing = new CatalogObjectRef("dbo", "missing");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
            await Catalog.LoadDetailsAsync(fake, [view, orders, missing], CancellationToken.None);

        Assert.Equal(2, details.Count);
        Assert.False(details.ContainsKey(missing));
        Assert.Empty(details[view].Indexes!);
        Assert.Empty(details[view].Keys!);
        Assert.Empty(details[orders].Indexes!);
        Assert.Equal(new (int, string, string, bool?, string?, string?, string?)[] { (1, "id", "int", false, null, null, null) }, Columns(details[orders].Columns));
    }

    [Fact]
    public async Task Duplicate_objects_are_read_once_and_restricted_once_each()
    {
        FakeSchemaConnection fake = SqlClientSample();
        var parent = new CatalogObjectRef("dbo", "parent");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
            await Catalog.LoadDetailsAsync(fake, [parent, parent], CancellationToken.None);

        Assert.Single(details);
        Assert.Equal(1, fake.Asked.Count(request => request.Collection == "Columns"));
    }

    [Fact]
    public async Task Restriction_numbers_come_from_the_provider_and_not_from_position_two()
    {
        // The schema is restriction 1 and the table restriction 4 here: a catalog that assumed position 2 or 3 would fail to find them.
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Restrictions", "Tables", "Columns"));
        fake.Serve(
            "Restrictions",
            SchemaTables.Restrictions(
                ("Tables", "Schema", 1),
                ("Tables", "Catalog", 2),
                ("Tables", "Table", 4),
                ("Columns", "TableName", 1),
                ("Columns", "Schema", 3)));
        fake.Serve(
            "Tables",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_CATALOG", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "db", "parent", "BASE TABLE"]),
            "TABLE_SCHEMA", "TABLE_CATALOG", null, "TABLE_NAME");
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "IS_NULLABLE", "TYPE_NAME"],
                ["dbo", "parent", "id", 1, "NO", "int"],
                ["dbo", "other", "x", 1, "NO", "int"]),
            "TABLE_NAME", null, "TABLE_SCHEMA");
        var parent = new CatalogObjectRef("dbo", "parent");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [parent], CancellationToken.None);

        Assert.Equal(
            new[] { "Tables: [dbo, -, -, parent]", "Columns: [parent, -, dbo]" },
            fake.Asked.Where(request => request.Collection is "Tables" or "Columns").Select(Describe));
        Assert.Equal(
            new (int, string, string, bool?)[] { (1, "id", "int", false) },
            details[parent].Columns!.Select(c => (c.Ordinal, c.Name, c.DataType, c.Nullable)));
    }

    [Fact]
    public async Task Without_restrictions_a_collection_is_read_once_whole_and_filtered_in_memory()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "parent", "BASE TABLE"], ["dbo", "child", "BASE TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "DATA_TYPE"],
                ["dbo", "parent", "id", 1, "int"],
                ["dbo", "child", "id", 1, "int"],
                ["dbo", "child", "note", 2, "text"]));
        var parent = new CatalogObjectRef("dbo", "parent");
        var child = new CatalogObjectRef("dbo", "child");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details =
            await Catalog.LoadDetailsAsync(fake, [parent, child], CancellationToken.None);

        Assert.Equal(["Tables: []", "Columns: []"], fake.Asked.Where(r => r.Collection != "MetaDataCollections").Select(Describe).Take(2));
        Assert.Equal(1, fake.Asked.Count(request => request.Collection == "Columns"));
        Assert.Equal(["id"], details[parent].Columns!.Select(c => c.Name));
        Assert.Equal(["id", "note"], details[child].Columns!.Select(c => c.Name));
    }

    [Fact]
    public async Task With_only_a_table_restriction_the_table_alone_is_sent()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Restrictions", "Columns"));
        fake.Serve("Restrictions", SchemaTables.Restrictions(("Columns", "Table", 1)));
        fake.Serve("Columns", SchemaTables.Create(["TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION"], ["parent", "id", 1]), "TABLE_NAME");
        var parent = new CatalogObjectRef("dbo", "parent");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [parent], CancellationToken.None);

        Assert.Equal(["Columns: [parent]"], fake.Asked.Where(r => r.Collection == "Columns").Select(Describe));
        Assert.Equal(["id"], details[parent].Columns!.Select(c => c.Name));
    }

    [Theory]
    [InlineData("varchar", 50, null, null, "varchar(50)")]
    [InlineData("nvarchar", -1, null, null, "nvarchar(max)")]
    [InlineData("varbinary", -1, null, null, "varbinary(max)")]
    [InlineData("nchar", 10, null, null, "nchar(10)")]
    [InlineData("varchar", 0, null, null, "varchar")]
    [InlineData("character varying", 50, null, null, "character varying(50)")]
    [InlineData("numeric", null, 10, 2, "numeric(10,2)")]
    [InlineData("numeric", null, 10, null, "numeric(10,0)")]
    [InlineData("numeric", null, null, null, "numeric")]
    [InlineData("decimal", null, 18, 0, "decimal(18,0)")]
    [InlineData("int", null, 32, 0, "int")]
    [InlineData("money", null, 19, 4, "money")]
    [InlineData("text", 2147483647, null, null, "text")]
    public async Task The_data_type_text_adds_the_length_or_precision_only_where_it_applies(
        string typeName,
        object? length,
        object? precision,
        object? scale,
        string expected)
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "BASE TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "TYPE_NAME", "CHARACTER_MAXIMUM_LENGTH", "NUMERIC_PRECISION", "NUMERIC_SCALE"],
                ["dbo", "t", "c", 1, typeName, length, precision, scale]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        Assert.Equal(expected, Assert.Single(details[obj].Columns!).DataType);
    }

    [Fact]
    public async Task ODBC_like_columns_use_TYPE_NAME_COLUMN_SIZE_DECIMAL_DIGITS_and_the_NULLABLE_integers()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEM", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEM", "TABLE_NAME", "COLUMN_NAME", "DATA_TYPE", "TYPE_NAME", "COLUMN_SIZE", "DECIMAL_DIGITS", "NULLABLE", "COLUMN_DEF", "ORDINAL_POSITION"],
                ["dbo", "t", "id", 4, "int", 10, 0, 0, null, 1],
                ["dbo", "t", "label", 12, "varchar", 50, null, 1, "('x')", 2],
                ["dbo", "t", "qty", 4, "int", 10, 0, 2, null, 3],
                ["dbo", "t", "amount", 3, "decimal", 12, 3, 1, null, 4]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        // NULLABLE 2 means unknown. ODBC gives a decimal's precision in COLUMN_SIZE and its scale in DECIMAL_DIGITS.
        Assert.Equal(
            new (int, string, string, bool?, string?, string?, string?)[]
            {
                (1, "id", "int", false, null, null, null),
                (2, "label", "varchar(50)", true, "('x')", null, null),
                (3, "qty", "int", null, null, null, null),
                (4, "amount", "decimal(12,3)", true, null, null, null),
            },
            Columns(details[obj].Columns));
    }

    [Fact]
    public async Task A_Tables_collection_without_a_type_field_lists_tables()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME"], ["main", "orders"], ["main", "lines"]));

        CatalogListing listing = await Catalog.ListObjectsAsync(fake, 10, CancellationToken.None);

        Assert.Equal(
            new (string?, string, CatalogObjectKind)[] { ("main", "lines", CatalogObjectKind.Table), ("main", "orders", CatalogObjectKind.Table) },
            listing.Objects.Select(obj => (obj.Ref.Schema, obj.Ref.Name, obj.Kind)));
    }

    [Fact]
    public async Task Without_TYPE_NAME_an_ODBC_text_DATA_TYPE_is_the_type_name()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEM", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEM", "TABLE_NAME", "COLUMN_NAME", "DATA_TYPE", "COLUMN_SIZE", "ORDINAL_POSITION"],
                ["dbo", "t", "label", "varchar", 20, 1]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        Assert.Equal("varchar(20)", Assert.Single(details[obj].Columns!).DataType);
    }

    [Fact]
    public async Task ODBC_like_indexes_are_one_per_name_with_NON_UNIQUE_and_ASC_OR_DESC()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Indexes", "IndexColumns"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEM", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "TABLE"]));
        fake.Serve(
            "Indexes",
            SchemaTables.Create(
                ["TABLE_SCHEM", "TABLE_NAME", "INDEX_NAME", "NON_UNIQUE", "TYPE_DESC"],
                ["dbo", "t", "ix_a", 0, string.Empty],
                ["dbo", "t", "ix_a", 0, string.Empty],
                ["dbo", "t", "ix_b", 1, string.Empty]));
        fake.Serve(
            "IndexColumns",
            SchemaTables.Create(
                ["TABLE_SCHEM", "TABLE_NAME", "INDEX_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "ASC_OR_DESC"],
                ["dbo", "t", "ix_a", "b", 2, "A"],
                ["dbo", "t", "ix_a", "a", 1, "D"],
                ["dbo", "t", "ix_b", "c", 1, "X"]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        Assert.Equal(
            new[]
            {
                ("ix_a", (string?)null, (bool?)true, "a DESC, b ASC"),
                ("ix_b", (string?)null, (bool?)false, "c"),
            },
            details[obj].Indexes!.Select(i => (i.Name, i.Kind, i.Unique, string.Join(", ", i.Columns.Select(c => c.Name + (c.Descending == true ? " DESC" : c.Descending == false ? " ASC" : ""))))));
        Assert.All(details[obj].Indexes!, i => Assert.Null(i.Primary));
    }

    [Fact]
    public async Task Constraints_map_their_types_to_kinds_and_foreign_key_rows_default_to_foreign_keys()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "ForeignKeys", "Constraints"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "BASE TABLE"]));
        fake.Serve("ForeignKeys", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "CONSTRAINT_NAME"], ["dbo", "t", "fk_t"]));
        fake.Serve(
            "Constraints",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "CONSTRAINT_NAME", "CONSTRAINT_TYPE"],
                ["dbo", "t", "pk_t", "PRIMARY KEY"],
                ["dbo", "t", "uq_t", "UNIQUE KEY"],
                ["dbo", "t", "ck_t", "CHECK"],
                ["dbo", "t", "ex_t", "EXCLUDE"],
                ["dbo", "t", "nokind_t", null],
                ["dbo", "other", "pk_other", "PRIMARY KEY"]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        Assert.Equal(
            new[]
            {
                ("fk_t", CatalogKeyKind.ForeignKey),
                ("pk_t", CatalogKeyKind.PrimaryKey),
                ("uq_t", CatalogKeyKind.Unique),
                ("ck_t", CatalogKeyKind.Check),
                ("ex_t", CatalogKeyKind.Other),
                ("nokind_t", CatalogKeyKind.Other),
            },
            details[obj].Keys!.Select(k => (k.Name, k.Kind)));
    }

    [Fact]
    public async Task A_section_the_provider_does_not_list_is_null_and_a_listed_one_it_refuses_is_null()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "BASE TABLE"]));
        fake.Refuse("Columns", new NotSupportedException("no columns"));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        Assert.Null(details[obj].Columns);
        Assert.Null(details[obj].Indexes);
        Assert.Null(details[obj].Keys);
        Assert.Null(details[obj].Definition);
    }

    [Fact]
    public async Task A_table_row_makes_an_object_present_with_no_columns_and_an_index_row_alone_does_not()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns", "Indexes"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "empty", "BASE TABLE"]),
            "TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE");
        fake.Serve("Columns", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION"]), "TABLE_SCHEMA", "TABLE_NAME");
        fake.Serve(
            "Indexes",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "INDEX_NAME"], ["dbo", "ghost", "ix_ghost"]),
            "TABLE_SCHEMA", "TABLE_NAME");
        var empty = new CatalogObjectRef("dbo", "empty");
        var ghost = new CatalogObjectRef("dbo", "ghost");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [empty, ghost], CancellationToken.None);

        Assert.Single(details);
        Assert.Empty(details[empty].Columns!);
        Assert.Empty(details[empty].Indexes!);
        Assert.Null(details[empty].Keys);
    }

    [Fact]
    public async Task Null_database_values_are_null_fields_and_an_empty_index_type_is_unknown()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns", "Indexes"));
        fake.Serve("Tables", SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["dbo", "t", "BASE TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "IS_NULLABLE", "COLUMN_DEFAULT", "TYPE_NAME", "COLLATION_NAME"],
                ["dbo", "t", "c", null, null, null, "int", null]));
        fake.Serve(
            "Indexes",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "INDEX_NAME", "TYPE_DESC"], ["dbo", "t", "ix", string.Empty]));
        var obj = new CatalogObjectRef("dbo", "t");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [obj], CancellationToken.None);

        CatalogColumn column = Assert.Single(details[obj].Columns!);
        Assert.Equal(1, column.Ordinal);
        Assert.Null(column.Nullable);
        Assert.Null(column.Default);
        Assert.Null(column.Collation);
        Assert.Null(details[obj].Indexes!.Single().Kind);
    }

    [Fact]
    public async Task A_database_error_while_listing_or_reading_details_is_not_caught_by_the_catalog()
    {
        FakeSchemaConnection fake = SqlClientSample();
        fake.Refuse("Tables", new FakeDbException("the database failed"));

        await Assert.ThrowsAsync<FakeDbException>(() => Catalog.ListObjectsAsync(fake, 1000, CancellationToken.None));
        await Assert.ThrowsAsync<FakeDbException>(() =>
            Catalog.LoadDetailsAsync(fake, [new CatalogObjectRef("dbo", "parent")], CancellationToken.None));
    }

    [Fact]
    public async Task Names_with_quotes_and_spaces_are_matched_exactly_in_details()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve("MetaDataCollections", SchemaTables.Collections("Tables", "Columns"));
        fake.Serve(
            "Tables",
            SchemaTables.Create(["TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"], ["my schema", "O'Brien", "BASE TABLE"], ["my schema", "obrien", "BASE TABLE"]));
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION"],
                ["my schema", "O'Brien", "quoted \"col\"", 1],
                ["my schema", "obrien", "plain", 1]));
        var quoted = new CatalogObjectRef("my schema", "O'Brien");

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await Catalog.LoadDetailsAsync(fake, [quoted], CancellationToken.None);

        Assert.Equal(["quoted \"col\""], details[quoted].Columns!.Select(c => c.Name));
    }

    [Fact]
    public void A_catalog_reports_no_optional_capabilities()
    {
        Assert.Equal(CatalogCapabilities.None, Catalog.Capabilities);
    }

    [Fact]
    public async Task Negative_caps_and_null_arguments_are_refused()
    {
        FakeSchemaConnection fake = SqlClientSample();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Catalog.ListObjectsAsync(fake, -1, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Catalog.ListObjectsAsync(null!, 10, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Catalog.LoadDetailsAsync(fake, null!, CancellationToken.None));
    }

    [Fact]
    public void The_provider_selects_the_generic_catalog_for_a_provider_without_a_dedicated_one_and_one_instance_serves_it()
    {
        IObjectCatalog postgres = ObjectCatalogs.For(KnownProviders.PostgreSql);
        IObjectCatalog sqlServer = ObjectCatalogs.For(KnownProviders.SqlServer);
        IObjectCatalog other = ObjectCatalogs.For(KnownProviders.SqlServer with { InvariantName = "Some.Other.Provider" });

        // PostgreSQL and SQL Server have their own catalogs; any other provider uses the generic one.
        Assert.IsType<PostgresCatalog>(postgres);
        Assert.IsType<SqlServerCatalog>(sqlServer);
        Assert.IsType<GenericCatalog>(other);
        Assert.Same(other, ObjectCatalogs.For(KnownProviders.SqlServer with { InvariantName = "Some.Other.Provider" }));
        Assert.Same(sqlServer, ObjectCatalogs.For(KnownProviders.SqlServer));
        Assert.Throws<ArgumentNullException>(() => ObjectCatalogs.For(null!));
    }

    private static FakeSchemaConnection SqlClientSample()
    {
        var fake = new FakeSchemaConnection();
        fake.Serve(
            "MetaDataCollections",
            SchemaTables.Collections("MetaDataCollections", "Restrictions", "Tables", "Views", "Columns", "Indexes", "IndexColumns", "ForeignKeys"));
        fake.Serve(
            "Restrictions",
            SchemaTables.Restrictions(
                ("Tables", "Catalog", 1),
                ("Tables", "Owner", 2),
                ("Tables", "Table", 3),
                ("Tables", "TableType", 4),
                ("Views", "Catalog", 1),
                ("Views", "Owner", 2),
                ("Views", "Table", 3),
                ("Columns", "Catalog", 1),
                ("Columns", "Owner", 2),
                ("Columns", "Table", 3),
                ("Columns", "Column", 4),
                ("Indexes", "Catalog", 1),
                ("Indexes", "Owner", 2),
                ("Indexes", "Table", 3),
                ("Indexes", "Name", 4),
                ("IndexColumns", "Catalog", 1),
                ("IndexColumns", "Owner", 2),
                ("IndexColumns", "Table", 3),
                ("IndexColumns", "ConstraintName", 4),
                ("IndexColumns", "Column", 5),
                ("ForeignKeys", "Catalog", 1),
                ("ForeignKeys", "Owner", 2),
                ("ForeignKeys", "Table", 3),
                ("ForeignKeys", "Name", 4)));
        fake.Serve(
            "Tables",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE"],
                ["db", "dbo", "parent", "BASE TABLE"],
                ["db", "dbo", "child", "BASE TABLE"],
                ["db", "dbo", "v_parent", "VIEW"],
                ["db", "dbo", "sys_thing", "SYSTEM TABLE"],
                ["db", "sales", "orders", "BASE TABLE"],
                ["db", "sys", "objects", "VIEW"],
                ["db", "INFORMATION_SCHEMA", "TABLES", "VIEW"]),
            "TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "TABLE_TYPE");
        fake.Serve(
            "Views",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "CHECK_OPTION"],
                ["db", "dbo", "v_parent", "NONE"]),
            "TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME");
        fake.Serve(
            "Columns",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME", "ORDINAL_POSITION", "COLUMN_DEFAULT", "IS_NULLABLE", "DATA_TYPE", "CHARACTER_MAXIMUM_LENGTH", "NUMERIC_PRECISION", "NUMERIC_SCALE"],
                ["db", "dbo", "parent", "id", 1, null, "NO", "int", null, 10, 0],
                ["db", "dbo", "parent", "name", 2, null, "NO", "varchar", 50, null, null],
                ["db", "dbo", "parent", "note", 3, "(N'none')", "YES", "nvarchar", -1, null, null],
                ["db", "dbo", "child", "amount", 3, null, "YES", "decimal", null, 10, 2],
                ["db", "dbo", "child", "id", 1, null, "NO", "int", null, 10, 0],
                ["db", "dbo", "child", "parent_id", 2, null, "NO", "int", null, 10, 0],
                ["db", "dbo", "v_parent", "name", 2, null, "NO", "varchar", 50, null, null],
                ["db", "dbo", "v_parent", "id", 1, null, "NO", "int", null, 10, 0],
                ["db", "sales", "orders", "id", 1, null, "NO", "int", null, 10, 0]),
            "TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "COLUMN_NAME");
        fake.Serve(
            "Indexes",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "INDEX_NAME", "TYPE_DESC"],
                ["db", "dbo", "parent", "pk_parent", "CLUSTERED"],
                ["db", "dbo", "parent", "uq_parent_name", "NONCLUSTERED"],
                ["db", "dbo", "child", "ix_child_amount", "NONCLUSTERED"]),
            "TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "INDEX_NAME");
        fake.Serve(
            "IndexColumns",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "CONSTRAINT_NAME", "INDEX_NAME", "COLUMN_NAME", "ORDINAL_POSITION"],
                ["db", "dbo", "parent", "pk_parent", "pk_parent", "id", 1],
                ["db", "dbo", "parent", "uq_parent_name", "uq_parent_name", "name", 1],
                ["db", "dbo", "child", "ix_child_amount", "ix_child_amount", "parent_id", 2],
                ["db", "dbo", "child", "ix_child_amount", "ix_child_amount", "amount", 1]),
            "TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "CONSTRAINT_NAME", "COLUMN_NAME");
        fake.Serve(
            "ForeignKeys",
            SchemaTables.Create(
                ["TABLE_CATALOG", "TABLE_SCHEMA", "TABLE_NAME", "CONSTRAINT_SCHEMA", "CONSTRAINT_NAME", "CONSTRAINT_TYPE"],
                ["db", "dbo", "child", "dbo", "fk_child_parent", "FOREIGN KEY"]),
            "TABLE_CATALOG", "CONSTRAINT_SCHEMA", "TABLE_NAME", "CONSTRAINT_NAME");
        return fake;
    }

    private static (string?, string, CatalogObjectKind)[] Names(CatalogListing listing) =>
        listing.Objects.Select(obj => (obj.Ref.Schema, obj.Ref.Name, obj.Kind)).ToArray();

    private static (int, string, string, bool?, string?, string?, string?)[] Columns(IReadOnlyList<CatalogColumn>? columns) =>
        columns!.Select(c => (c.Ordinal, c.Name, c.DataType, c.Nullable, c.Default, c.Generation, c.Collation)).ToArray();

    private static (string, string?, string)[] Indexes(IReadOnlyList<CatalogIndex>? indexes) =>
        indexes!.Select(i => (i.Name, i.Kind, string.Join(", ", i.Columns.Select(c => c.Name)))).ToArray();

    private static string Describe(FakeSchemaConnection.Request request) =>
        request.Collection + ": [" + string.Join(", ", request.Restrictions.Select(value => value ?? "-")) + "]";

    /// <summary>A database error of the fake connection, which the catalog must let through.</summary>
    private sealed class FakeDbException(string message) : DbException(message);
}
