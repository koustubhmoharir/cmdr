using System.Globalization;
using Dbx.Core.Catalog;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The lines of the Tables and views tab, from its state and without views: the collapsed listing with its estimates, the expansion of an
/// object with its metadata and sections, the tables and their widths, the definition, the loading states, the filter, and the caching.
/// The expected text is written by hand.
/// </summary>
public sealed class CatalogOutlineTests
{
    private const string Open = "▾";
    private const string Closed = "▸";

    [Fact]
    public void The_listing_is_loading_until_it_is_set_and_a_failure_is_shown_as_an_error()
    {
        var outline = new CatalogOutline(CatalogCapabilities.None);

        Assert.Equal(ListingState.NotLoaded, outline.ListingState);
        Assert.Equal(new[] { "loading…" }, Texts(outline.Lines(40)));
        Assert.Equal(OutlineRole.Message, outline.Lines(40)[0].Spans[0].Role);

        outline.SetListingFailed("connection refused");

        Assert.Equal(new[] { "connection refused" }, Texts(outline.Lines(40)));
        Assert.Equal(OutlineRole.Error, outline.Lines(40)[0].Spans[0].Role);
        Assert.Equal(string.Empty, outline.CountText);
    }

    [Fact]
    public void Collapsed_objects_show_their_kind_symbol_and_the_row_estimate_right_aligned()
    {
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table, 12004),
            Obj("sales", "v_open_orders", CatalogObjectKind.View, null));

        // "▸ ⊞ sales.customers" is 19 columns and "~12 004 rows" is 12, so 9 spaces lead the estimate to column 40.
        Assert.Equal(
            new[] { "▸ ⊞ sales.customers" + Spaces(9) + "~12 004 rows", "▸ ◫ sales.v_open_orders" },
            Texts(outline.Lines(40)));
    }

    [Fact]
    public void The_estimate_is_dropped_when_it_does_not_fit_with_two_spaces_after_the_name()
    {
        CatalogOutline outline = Loaded(Obj("sales", "customers", CatalogObjectKind.Table, 12004));

        Assert.Equal(new[] { "▸ ⊞ sales.customers" + Spaces(2) + "~12 004 rows" }, Texts(outline.Lines(33)));
        Assert.Equal(new[] { "▸ ⊞ sales.customers" }, Texts(outline.Lines(32)));
    }

    [Fact]
    public void A_null_schema_shows_the_name_alone_and_one_and_zero_rows_are_singular_and_plural()
    {
        CatalogOutline outline = Loaded(
            Obj(null, "a", CatalogObjectKind.Table, 1),
            Obj(null, "b", CatalogObjectKind.Table, 0));

        Assert.Equal(
            new[] { "▸ ⊞ a" + Spaces(29) + "~1 row", "▸ ⊞ b" + Spaces(28) + "~0 rows" },
            Texts(outline.Lines(40)));
    }

    [Fact]
    public void Each_kind_has_its_completion_symbol_table_or_view()
    {
        CatalogOutline outline = Loaded(
            Obj(null, "t1", CatalogObjectKind.Table),
            Obj(null, "p", CatalogObjectKind.PartitionedTable),
            Obj(null, "f", CatalogObjectKind.ForeignTable),
            Obj(null, "v", CatalogObjectKind.View),
            Obj(null, "m", CatalogObjectKind.MaterializedView));

        // Width 0: no estimate fits, so each line is the glyph, the symbol and the name.
        Assert.Equal(
            new[] { "▸ ⊞ t1", "▸ ⊞ p", "▸ ⊞ f", "▸ ◫ v", "▸ ◫ m" },
            Texts(outline.Lines(0)));
    }

    [Fact]
    public void An_expanded_object_shows_its_metadata_aligned_and_then_its_sections_with_columns_open()
    {
        CatalogOutline outline = Loaded(Obj("sales", "orders", CatalogObjectKind.Table, null));
        var orders = Ref("sales", "orders");
        outline.SetDetails(new CatalogDetails(
            orders,
            [new MetadataEntry("MS_Description", "One row per customer order"), new MetadataEntry("owner_team", "billing")],
            [
                new CatalogColumn(1, "id", "bigint", false, null, "identity", null, []),
                new CatalogColumn(2, "customer_id", "bigint", false, null, null, null, [new MetadataEntry("MS_Description", "FK to customer")]),
            ],
            [new CatalogIndex("pk_orders", "CLUSTERED", true, true, [new CatalogIndexColumn("id", false)], [], null, false)],
            null,
            null));

        outline.Expand(orders);

        // The key column is as wide as the longest key (14). The Columns table drops the collation column, which is empty for every row,
        // and keeps the null and default columns. The pk column shows the position of id in the primary index, ascending; customer_id is
        // not in the key, so its cell is empty. Indexes is closed by default, and Keys is not available from this provider.
        Assert.Equal(
            new[]
            {
                "▾ ⊞ sales.orders",
                "    MS_Description  One row per customer order",
                "    owner_team" + Spaces(6) + "billing",
                "  ▾ Columns (2)",
                "      pk  name" + Spaces(9) + "type" + Spaces(4) + "null" + Spaces(6) + "default" + Spaces(2) + "generation" + Spaces(2) + "metadata",
                "      1↑  id" + Spaces(11) + "bigint  not null" + Spaces(11) + "identity",
                "          customer_id  bigint  not null" + Spaces(23) + "MS_Description=FK to customer",
                "  ▸ Indexes (1)",
                "    Keys — not available from this provider",
            },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void A_line_is_not_cut_to_the_width_so_the_view_can_scroll_it()
    {
        CatalogOutline outline = Loaded(Obj("sales", "orders", CatalogObjectKind.Table, null));
        var orders = Ref("sales", "orders");
        outline.SetDetails(Details(orders, metadata: [new MetadataEntry("MS_Description", "One row per customer order")]));
        outline.Expand(orders);

        IReadOnlyList<OutlineLine> lines = outline.Lines(10);

        Assert.Equal("    MS_Description  One row per customer order", Text(lines[1]));
        Assert.Equal("    MS_Description  One row per customer order".Length, lines[1].Width);
    }

    [Fact]
    public void A_metadata_value_of_several_lines_shows_its_first_line_and_an_ellipsis()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(Details(t, metadata: [new MetadataEntry("note", "first line\r\nsecond line")]));

        outline.Expand(t);

        Assert.Equal("    note  first line…", Texts(outline.Lines(80))[1]);
    }

    [Fact]
    public void Loading_failed_and_absent_details_are_shown_under_the_object()
    {
        CatalogOutline outline = Loaded(Obj("sales", "orders", CatalogObjectKind.Table, null));
        var orders = Ref("sales", "orders");

        outline.Expand(orders);
        Assert.Equal(new[] { "▾ ⊞ sales.orders", "    loading…" }, Texts(outline.Lines(80)));
        Assert.Equal(OutlineRole.Message, outline.Lines(80)[1].Spans[^1].Role);

        outline.SetDetailsFailed(orders, "connection lost");
        Assert.Equal(new[] { "▾ ⊞ sales.orders", "    connection lost" }, Texts(outline.Lines(80)));
        Assert.Equal(OutlineRole.Error, outline.Lines(80)[1].Spans[^1].Role);

        outline.SetDetailsAbsent(orders);
        Assert.Equal(new[] { "▾ ⊞ sales.orders", "    not found (dropped?)" }, Texts(outline.Lines(80)));
    }

    [Fact]
    public void Details_that_are_wanted_are_those_of_open_objects_not_loaded_and_a_failed_object_retries_when_opened_again()
    {
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table, null),
            Obj("sales", "orders", CatalogObjectKind.Table, null));
        var customers = Ref("sales", "customers");
        var orders = Ref("sales", "orders");

        outline.Expand(customers);
        outline.Expand(orders);
        Assert.Equal(new[] { customers, orders }, outline.WantedDetails);

        outline.SetDetailsLoading(customers);
        Assert.Equal(new[] { orders }, outline.WantedDetails);

        outline.SetDetails(Details(customers));
        Assert.Equal(new[] { orders }, outline.WantedDetails);

        outline.SetDetailsFailed(orders, "timeout");
        Assert.Empty(outline.WantedDetails);

        outline.Expand(orders);
        Assert.Equal(new[] { orders }, outline.WantedDetails);
        Assert.Equal(DetailsState.NotLoaded, outline.DetailsOf(orders).State);

        // An object that is not in the database is not asked for again by opening it.
        outline.SetDetailsAbsent(orders);
        outline.Expand(orders);
        Assert.Empty(outline.WantedDetails);

        outline.Collapse(customers);
        Assert.Empty(outline.WantedDetails);
    }

    [Fact]
    public void An_absent_column_list_shows_not_available_and_an_empty_list_shows_zero_and_cannot_fold()
    {
        CatalogOutline outline = Loaded(Obj("sales", "orders", CatalogObjectKind.Table, null));
        var orders = Ref("sales", "orders");
        outline.SetDetails(new CatalogDetails(orders, [], null, [], null, null));

        outline.Expand(orders);

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);
        Assert.Equal(
            new[]
            {
                "▾ ⊞ sales.orders",
                "    Columns — not available from this provider",
                "    Indexes (0)",
                "    Keys — not available from this provider",
            },
            Texts(lines));
        Assert.False(lines[2].CanFold);
        Assert.False(lines[1].CanFold);
    }

    [Fact]
    public void The_pk_column_gives_each_primary_key_column_its_position_and_arrow_from_the_primary_index_and_leaves_the_others_empty()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [
                new CatalogColumn(1, "a", "int", false, null, null, null, []),
                new CatalogColumn(2, "b", "int", false, null, null, null, []),
                new CatalogColumn(3, "c", "int", false, null, null, null, []),
            ],
            [new CatalogIndex("pk_t", "BTREE", true, true, [new CatalogIndexColumn("b", true), new CatalogIndexColumn("a", false)], [], null, false)],
            [],
            null));

        outline.Expand(t);

        // The key is (b desc, a asc): b is the first column, a the second. The table keeps the column order by ordinal, and c has no cell.
        Assert.Equal(
            new[]
            {
                "▾ ⊞ t",
                "  ▾ Columns (3)",
                "      pk  name  type  null      default",
                "      2↑  a     int   not null",
                "      1↓  b     int   not null",
                "          c     int   not null",
                "  ▸ Indexes (1)",
                "    Keys (0)",
            },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void Without_a_primary_index_the_primary_key_gives_the_positions_without_arrows()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", false, null, null, null, []), new CatalogColumn(2, "b", "int", false, null, null, null, [])],
            [],
            [new CatalogKey("pk_t", CatalogKeyKind.PrimaryKey, ["b", "a"], null, [], null, null, null, false)],
            null));

        outline.Expand(t);

        Assert.Equal(
            new[]
            {
                "▾ ⊞ t",
                "  ▾ Columns (2)",
                "      pk  name  type  null      default",
                "      2   a     int   not null",
                "      1   b     int   not null",
                "    Indexes (0)",
                "  ▸ Keys (1)",
            },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void A_table_with_no_primary_key_has_no_pk_column()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", false, null, null, null, [])],
            [new CatalogIndex("ix_a", "BTREE", false, false, [new CatalogIndexColumn("a", false)], [], null, false)],
            [new CatalogKey("uq_a", CatalogKeyKind.Unique, ["a"], null, [], null, null, null, false)],
            null));

        outline.Expand(t);

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);
        Assert.Equal("      name  type  null      default", Texts(lines)[2]);
        Assert.Equal("      a     int   not null", Texts(lines)[3]);
    }

    [Fact]
    public void A_primary_index_column_without_a_direction_gives_its_position_without_an_arrow()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", false, null, null, null, [])],
            [new CatalogIndex("pk_t", null, null, true, [new CatalogIndexColumn("a", null)], [], null, null)],
            [],
            null));

        outline.Expand(t);

        Assert.Equal("      pk  name  type  null      default", Texts(outline.Lines(80))[2]);
        Assert.Equal("      1   a     int   not null", Texts(outline.Lines(80))[3]);
    }

    [Fact]
    public void The_search_rows_of_the_columns_carry_the_same_pk_cells_as_the_table()
    {
        var details = new CatalogDetails(
            Ref(null, "t"),
            [],
            [new CatalogColumn(1, "a", "int", false, null, null, null, []), new CatalogColumn(2, "b", "int", false, null, null, null, [])],
            [new CatalogIndex("pk_t", "BTREE", true, true, [new CatalogIndexColumn("b", false)], [], null, false)],
            [],
            null);

        IReadOnlyList<string[]> rows = OutlineLines.SectionRows(details, CatalogSection.Columns);

        Assert.Equal(new[] { string.Empty, "1↑" }, rows.Select(row => row[0]));
        Assert.Equal(new[] { "a", "b" }, rows.Select(row => row[1]));
    }

    [Fact]
    public void A_table_cell_is_cut_at_forty_columns_with_an_ellipsis_and_the_row_keeps_its_full_value()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        string longDefault = string.Concat(Enumerable.Repeat("abcdefghij", 5));
        outline.SetDetails(new CatalogDetails(t, [], [new CatalogColumn(1, "a", "int", false, longDefault, null, null, [])], [], [], null));

        outline.Expand(t);

        // The default is 50 columns: the first 39 and an ellipsis. It is the last column, so it is not padded.
        string cut = "abcdefghijabcdefghijabcdefghijabcdefghi…";
        Assert.Equal(
            new[]
            {
                "▾ ⊞ s.t",
                "  ▾ Columns (1)",
                "      name  type  null      default",
                "      a" + Spaces(5) + "int" + Spaces(3) + "not null" + Spaces(2) + cut,
                "    Indexes (0)",
                "    Keys (0)",
            },
            Texts(outline.Lines(80)));

        OutlineLine row = outline.Lines(80)[3];
        Assert.Equal(("default", longDefault), row.Cells![3]);
    }

    [Fact]
    public void A_not_null_column_shows_not_null()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        outline.SetDetails(new CatalogDetails(t, [], [new CatalogColumn(1, "a", "int", false, null, null, null, [])], [], [], null));

        outline.Expand(t);

        OutlineLine row = outline.Lines(80)[3];
        Assert.Equal(("null", "not null"), row.Cells![2]);
        Assert.Equal("      a     int   not null", Texts(outline.Lines(80))[3]);
    }

    [Fact]
    public void A_table_whose_columns_have_no_default_still_has_the_default_header()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        outline.SetDetails(new CatalogDetails(t, [], [new CatalogColumn(1, "a", "int", true, null, null, null, [])], [], [], null));

        outline.Expand(t);

        Assert.Equal(
            new[]
            {
                "▾ ⊞ s.t",
                "  ▾ Columns (1)",
                "      name  type  null  default",
                "      a     int   null",
                "    Indexes (0)",
                "    Keys (0)",
            },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void A_table_whose_columns_are_all_of_unknown_nullability_shows_a_question_mark_for_each()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", null, null, null, null, []), new CatalogColumn(2, "b", "int", null, null, null, null, [])],
            [],
            [],
            null));

        outline.Expand(t);

        IReadOnlyList<OutlineLine> rows = outline.Lines(80).Where(line => line.Kind == OutlineLineKind.TableRow).ToList();
        Assert.Equal(("null", "?"), rows[0].Cells![2]);
        Assert.Equal(("null", "?"), rows[1].Cells![2]);
    }

    [Fact]
    public void Wide_characters_are_aligned_by_their_display_width()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [],
            [new CatalogIndex("顧客", null, null, null, [new CatalogIndexColumn("id", null)], [], null, null),
             new CatalogIndex("ab", null, null, null, [new CatalogIndexColumn("id", null)], [], null, null)],
            [],
            null));

        outline.Expand(t);
        outline.Expand(t, CatalogSection.Indexes);

        // 顧客 is four columns wide, the same as the column header "name" padded to four, so the rows line up at column 14.
        IReadOnlyList<OutlineLine> lines = outline.Lines(80);
        Assert.Equal(
            new[]
            {
                "▾ ⊞ s.t",
                "    Columns (0)",
                "  ▾ Indexes (2)",
                "      name  columns",
                "      顧客  id",
                "      ab    id",
                "    Keys (0)",
            },
            Texts(lines));
        Assert.Equal(14, lines[4].Width);
        Assert.Equal(14, lines[5].Width);
    }

    [Fact]
    public void Control_characters_in_names_and_values_are_shown_as_spaces()
    {
        CatalogOutline outline = Loaded(Obj(null, "a\u0007b", CatalogObjectKind.Table, null));
        var t = Ref(null, "a\u0007b");
        outline.SetDetails(new CatalogDetails(t, [], [new CatalogColumn(1, "x\ty", "int", false, null, null, null, [])], [], [], null));

        outline.Expand(t);

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);
        Assert.Equal("▾ ⊞ a b", Text(lines[0]));
        Assert.Equal("      name  type  null      default", Text(lines[2]));
        Assert.Equal("      x y   int   not null", Text(lines[3]));

        // The cell keeps the value as the database gives it.
        Assert.Equal(("name", "x\ty"), lines[3].Cells![0]);
    }

    [Fact]
    public void A_null_nullable_is_shown_as_null_and_an_unknown_one_as_a_question_mark()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", true, null, null, null, []), new CatalogColumn(2, "b", "int", null, null, null, null, [])],
            [],
            [],
            null));

        outline.Expand(t);

        IReadOnlyList<OutlineLine> rows = outline.Lines(80).Where(line => line.Kind == OutlineLineKind.TableRow).ToList();
        Assert.Equal(("null", "null"), rows[0].Cells![2]);
        Assert.Equal(("null", "?"), rows[1].Cells![2]);
    }

    [Fact]
    public void Index_columns_show_descending_keys_includes_and_the_flags_only_when_set()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [],
            [new CatalogIndex("ix", "NONCLUSTERED", true, false, [new CatalogIndexColumn("a", true), new CatalogIndexColumn("b", false)], ["c"], "a > 0", true)],
            [],
            null));

        outline.Expand(t);
        outline.Expand(t, CatalogSection.Indexes);

        IReadOnlyList<OutlineLine> rows = outline.Lines(120).Where(line => line.Kind == OutlineLineKind.TableRow).ToList();
        Assert.Equal(
            new[]
            {
                ("name", "ix"),
                ("kind", "NONCLUSTERED"),
                ("unique", "unique"),
                ("columns", "a desc, b"),
                ("include", "c"),
                ("filter", "a > 0"),
                ("disabled", "disabled"),
            },
            rows[0].Cells!);
    }

    [Fact]
    public void Keys_show_their_kind_and_an_incoming_foreign_key_as_a_reference_from_another_table()
    {
        CatalogOutline outline = Loaded(Obj("s", "t", CatalogObjectKind.Table, null));
        var t = Ref("s", "t");
        var customers = Ref("sales", "customers");
        var items = Ref("sales", "order_items");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [],
            [],
            [
                new CatalogKey("pk_t", CatalogKeyKind.PrimaryKey, ["id"], null, [], null, null, null, false),
                new CatalogKey("uq_code", CatalogKeyKind.Unique, ["code"], null, [], null, null, null, false),
                new CatalogKey("fk_customer", CatalogKeyKind.ForeignKey, ["customer_id"], customers, ["id"], "CASCADE", "NO ACTION", null, false),
                new CatalogKey("fk_item", CatalogKeyKind.ForeignKey, ["t_id"], items, ["id"], null, null, null, true),
                new CatalogKey("ck_total", CatalogKeyKind.Check, [], null, [], null, null, "total >= 0", false),
                new CatalogKey("x", CatalogKeyKind.Other, [], null, [], null, null, null, false),
            ],
            null));

        outline.Expand(t);
        outline.Expand(t, CatalogSection.Keys);

        IReadOnlyList<OutlineLine> rows = outline.Lines(120).Where(line => line.Kind == OutlineLineKind.TableRow).ToList();
        Assert.Equal(
            new[] { "PK", "UNIQUE", "FK", "← FK", "CHECK", "OTHER" },
            rows.Select(row => row.Cells![0].Value));
        Assert.Equal(("references", "sales.customers (id)"), rows[2].Cells![3]);
        Assert.Equal(("columns", "id"), rows[3].Cells![2]);
        Assert.Equal(("references", "sales.order_items (t_id)"), rows[3].Cells![3]);
        Assert.Equal(("on delete", "CASCADE"), rows[2].Cells![4]);
        Assert.Equal(("definition", "total >= 0"), rows[4].Cells![6]);
    }

    [Fact]
    public void An_incoming_foreign_key_row_is_laid_out_in_its_table()
    {
        CatalogOutline outline = Loaded(Obj("sales", "customers", CatalogObjectKind.Table, null));
        var customers = Ref("sales", "customers");
        outline.SetDetails(new CatalogDetails(
            customers,
            [],
            [],
            [],
            [new CatalogKey("fk_items_order", CatalogKeyKind.ForeignKey, ["order_id"], Ref("sales", "order_items"), ["id"], null, null, null, true)],
            null));

        outline.Expand(customers);
        outline.Expand(customers, CatalogSection.Keys);

        // The kind is "← FK" (4 columns), the name is 14 wide. Only the kind, name, columns and references are non-empty.
        Assert.Equal(
            new[]
            {
                "▾ ⊞ sales.customers",
                "    Columns (0)",
                "    Indexes (0)",
                "  ▾ Keys (1)",
                "      kind  name" + Spaces(12) + "columns  references",
                "      ← FK  fk_items_order  id" + Spaces(7) + "sales.order_items (order_id)",
            },
            Texts(outline.Lines(120)));
    }

    [Fact]
    public void A_view_shows_its_definition_as_text_lines_with_tabs_expanded_and_a_table_does_not()
    {
        CatalogOutline outline = Loaded(Obj("s", "v", CatalogObjectKind.View, null), Obj("s", "t", CatalogObjectKind.Table, null));
        var v = Ref("s", "v");
        var t = Ref("s", "t");
        outline.SetDetails(new CatalogDetails(v, [], [], [], null, "select 1\r\n\tfrom t\n"));
        outline.SetDetails(new CatalogDetails(t, [], [], [], null, "select 2"));

        outline.Expand(v);
        outline.Expand(t);
        IReadOnlyList<OutlineLine> closed = outline.Lines(80);
        Assert.Equal(
            new[]
            {
                "▾ ◫ s.v",
                "    Columns (0)",
                "    Indexes (0)",
                "    Keys — not available from this provider",
                "  ▸ Definition",
                "▾ ⊞ s.t",
                "    Columns (0)",
                "    Indexes (0)",
                "    Keys — not available from this provider",
            },
            Texts(closed));

        outline.Expand(v, CatalogSection.Definition);
        IReadOnlyList<OutlineLine> open = outline.Lines(80);
        Assert.Equal(
            new[]
            {
                "  ▾ Definition",
                "      select 1",
                "          from t",
                "",
            },
            Texts(open).Skip(4).Take(4));
    }

    [Fact]
    public void A_view_without_a_definition_says_so_and_a_materialized_view_has_a_definition_section()
    {
        CatalogOutline outline = Loaded(Obj("s", "m", CatalogObjectKind.MaterializedView, null));
        var m = Ref("s", "m");
        outline.SetDetails(new CatalogDetails(m, [], [], [], [], null));

        outline.Expand(m);

        Assert.Equal("    Definition — not available", Texts(outline.Lines(80)).Last());
        Assert.False(outline.Lines(80)[^1].CanFold);
    }

    [Fact]
    public void Collapsing_a_section_hides_its_rows_and_the_section_keeps_its_count()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(t, [], [], [new CatalogIndex("ix", null, null, null, [new CatalogIndexColumn("id", null)], [], null, null)], [], null));
        outline.Expand(t);
        outline.Expand(t, CatalogSection.Indexes);
        Assert.Contains("      ix    id", Texts(outline.Lines(80)));

        outline.Collapse(t, CatalogSection.Indexes);

        Assert.Equal(
            new[] { "▾ ⊞ t", "    Columns (0)", "  ▸ Indexes (1)", "    Keys (0)" },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void Opening_an_object_opens_only_columns_and_its_sections_are_kept_when_it_is_closed_and_opened_again()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");

        outline.Expand(t);
        Assert.True(outline.IsSectionExpanded(t, CatalogSection.Columns));
        Assert.False(outline.IsSectionExpanded(t, CatalogSection.Indexes));
        Assert.False(outline.IsSectionExpanded(t, CatalogSection.Keys));
        Assert.False(outline.IsSectionExpanded(t, CatalogSection.Definition));

        outline.Expand(t, CatalogSection.Keys);
        outline.Collapse(t);
        Assert.False(outline.IsExpanded(t));

        outline.Expand(t);
        Assert.True(outline.IsSectionExpanded(t, CatalogSection.Keys));
    }

    [Fact]
    public void ExpandAll_opens_the_object_and_each_of_its_sections()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, null));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "a", "int", false, null, null, null, [])],
            [new CatalogIndex("ix", null, null, null, [new CatalogIndexColumn("id", null)], [], null, null)],
            [],
            null));

        outline.ExpandAll(t);

        Assert.True(outline.IsExpanded(t));
        foreach (CatalogSection section in Enum.GetValues<CatalogSection>())
        {
            Assert.True(outline.IsSectionExpanded(t, section));
        }

        Assert.Equal(
            new[]
            {
                "▾ ⊞ t",
                "  ▾ Columns (1)",
                "      name  type  null      default",
                "      a     int   not null",
                "  ▾ Indexes (1)",
                "      name  columns",
                "      ix    id",
                "    Keys (0)",
            },
            Texts(outline.Lines(80)));
    }

    [Fact]
    public void Filter_words_must_all_match_and_a_schema_name_matches_the_qualified_name_ignoring_case()
    {
        CatalogOutline outline = Loaded(Listing4());

        outline.SetFilter("   ");
        Assert.Equal("4", outline.CountText);

        outline.SetFilter("sales");
        Assert.Equal("3 of 4", outline.CountText);
        Assert.Equal(new[] { "▸ ⊞ sales.customers", "▸ ⊞ sales.orders", "▸ ◫ sales.v_open_orders" }, Texts(outline.Lines(0)));

        outline.SetFilter("SALES ORDERS");
        Assert.Equal("2 of 4", outline.CountText);
        Assert.Equal(new[] { "▸ ⊞ sales.orders", "▸ ◫ sales.v_open_orders" }, Texts(outline.Lines(0)));

        outline.SetFilter("sales.orders");
        Assert.Equal("1 of 4", outline.CountText);
        Assert.Equal(new[] { "▸ ⊞ sales.orders" }, Texts(outline.Lines(0)));

        outline.SetFilter("orders");
        Assert.Equal("3 of 4", outline.CountText);
        Assert.Equal(new[] { "▸ ⊞ sales.orders", "▸ ◫ sales.v_open_orders", "▸ ⊞ dbo.Orders" }, Texts(outline.Lines(0)));
    }

    [Fact]
    public void A_word_matched_only_by_metadata_replaces_the_estimate_with_a_snippet_cut_to_the_space_left()
    {
        CatalogOutline outline = Loaded(Listing4());

        outline.SetFilter("billing");
        Assert.Equal(new[] { "▸ ⊞ sales.customers  owner_team: \"billing\"" }, Texts(outline.Lines(60)));

        // "one" is in the metadata of sales.orders only: sales.customers has it in neither its name nor its metadata.
        outline.SetFilter("one");
        Assert.Equal(new[] { "▸ ⊞ sales.orders  MS_Description: \"One row per customer order\"" }, Texts(outline.Lines(80)));

        // The name takes 19 columns. At width 21 two spaces and the snippet do not fit, so the snippet is left out and the estimate with it.
        outline.SetFilter("billing");
        Assert.Equal(new[] { "▸ ⊞ sales.customers" }, Texts(outline.Lines(21)));
    }

    [Fact]
    public void The_snippet_starts_a_few_columns_before_the_match_and_is_cut_at_the_space_left()
    {
        CatalogOutline outline = Loaded(Obj("sales", "e", CatalogObjectKind.Table, null, new MetadataEntry("note", "abcdefghijklmnopqrstuvwxyz customer tail")));

        outline.SetFilter("customer");
        Assert.Equal(
            new[] { "▸ ⊞ sales.e  note: \"…pqrstuvwxyz customer tail\"" },
            Texts(outline.Lines(80)));

        // The snippet has 17 columns of room at width 30: 16 columns of it and an ellipsis.
        Assert.Equal(new[] { "▸ ⊞ sales.e  note: \"…pqrstuvw…" }, Texts(outline.Lines(30)));
        Assert.Equal(30, outline.Lines(30)[0].Width);

        // No room after the name: no snippet and no estimate.
        Assert.Equal(new[] { "▸ ⊞ sales.e" }, Texts(outline.Lines(12)));
    }

    [Fact]
    public void The_count_and_the_capped_note_follow_the_listing_and_the_filter()
    {
        CatalogOutline outline = Loaded(Listing4());

        Assert.Equal("4", outline.CountText);
        Assert.Null(outline.CappedText);
        Assert.Equal(4, outline.TotalCount);

        outline.SetFilter("billing");
        Assert.Equal(1, outline.VisibleCount);
        Assert.Equal("1 of 4", outline.CountText);

        var capped = new CatalogOutline(CatalogCapabilities.None);
        capped.SetListing(new CatalogListing(Listing4().Objects, Capped: true));
        Assert.Equal("only the first 50 000 objects were loaded", capped.CappedText);
    }

    [Fact]
    public void A_column_search_shows_only_the_objects_with_a_match_in_listing_order_with_their_columns_and_the_count()
    {
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table, 12004),
            Obj("sales", "orders", CatalogObjectKind.Table, 1204331),
            Obj("sales", "v_open", CatalogObjectKind.View, null));

        // The name filter does not apply while the column search is in effect: "zzz" matches no name.
        outline.SetFilter("zzz");
        outline.SetColumnSearch([
            new CatalogColumnMatch(Ref("sales", "orders"), ["id", "customer_id"]),
            new CatalogColumnMatch(Ref("sales", "v_open"), ["customer_id"]),
        ]);

        // The snippet of the columns replaces the estimate; "▸ ⊞ sales.orders" is 16 columns, so two spaces and the snippet follow it.
        Assert.Equal(
            new[] { "▸ ⊞ sales.orders  columns: id, customer_id", "▸ ◫ sales.v_open  columns: customer_id" },
            Texts(outline.Lines(80)));
        Assert.Equal(2, outline.VisibleCount);
        Assert.Equal("2 of 3", outline.CountText);

        // At width 30 the snippet is cut to the space left: 12 columns, 11 of text and an ellipsis.
        Assert.Equal("▸ ⊞ sales.orders  columns: id…", Texts(outline.Lines(30))[0]);
    }

    [Fact]
    public void A_capped_column_search_says_how_many_it_shows_and_searching_replaces_the_count_while_it_runs()
    {
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table, 12004),
            Obj("sales", "orders", CatalogObjectKind.Table, 1204331),
            Obj("sales", "v_open", CatalogObjectKind.View, null));

        outline.SetColumnSearch([new CatalogColumnMatch(Ref("sales", "orders"), ["id"]), new CatalogColumnMatch(Ref("sales", "v_open"), ["id"])], capped: true);
        Assert.Equal("2 of 3 (first 2)", outline.CountText);

        outline.SetColumnSearching(true);
        Assert.Equal("searching…", outline.CountText);

        outline.SetColumnSearching(false);
        Assert.Equal("2 of 3 (first 2)", outline.CountText);
    }

    [Fact]
    public void Clearing_the_column_search_restores_the_name_filter_and_the_estimates()
    {
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table, 12004),
            Obj("sales", "orders", CatalogObjectKind.Table, 1204331),
            Obj("sales", "v_open", CatalogObjectKind.View, null));

        outline.SetFilter("orders");
        outline.SetColumnSearch([new CatalogColumnMatch(Ref("sales", "customers"), ["id"]), new CatalogColumnMatch(Ref("sales", "v_open"), ["id"])]);
        Assert.Equal(new[] { "▸ ⊞ sales.customers  columns: id", "▸ ◫ sales.v_open  columns: id" }, Texts(outline.Lines(80)));

        // Back to the name filter: only sales.orders matches "orders", and its estimate is right-aligned again (16 + 49 + 15 = 80 columns).
        outline.SetColumnSearch(null);
        Assert.Equal(new[] { "▸ ⊞ sales.orders" + Spaces(49) + "~1 204 331 rows" }, Texts(outline.Lines(80)));
        Assert.Equal("1 of 3", outline.CountText);
        Assert.Equal(1, outline.VisibleCount);
    }

    [Fact]
    public void Reset_loads_the_listing_again_and_asks_for_the_details_of_the_open_objects_again_keeping_them_open()
    {
        CatalogOutline outline = Loaded(Obj("sales", "customers", CatalogObjectKind.Table, null));
        var customers = Ref("sales", "customers");
        outline.SetDetails(Details(customers, columns: [new CatalogColumn(1, "id", "int", false, null, null, null, [])]));
        outline.Expand(customers);
        outline.Expand(customers, CatalogSection.Indexes);

        outline.Reset();

        Assert.Equal(ListingState.Loading, outline.ListingState);
        Assert.Equal(new[] { "loading…" }, Texts(outline.Lines(80)));
        Assert.Equal(new[] { customers }, outline.WantedDetails);
        Assert.True(outline.IsExpanded(customers));
        Assert.True(outline.IsSectionExpanded(customers, CatalogSection.Indexes));
        Assert.Equal(DetailsState.NotLoaded, outline.DetailsOf(customers).State);

        outline.SetListing(new CatalogListing([Obj("sales", "customers", CatalogObjectKind.Table, null)], false));
        Assert.Equal(new[] { "▾ ⊞ sales.customers", "    loading…" }, Texts(outline.Lines(80)));
    }

    [Fact]
    public void Lines_are_cached_for_the_same_state_and_width_and_recomputed_after_a_change()
    {
        CatalogOutline outline = Loaded(Obj("sales", "customers", CatalogObjectKind.Table, 12004));
        var customers = Ref("sales", "customers");

        IReadOnlyList<OutlineLine> first = outline.Lines(40);
        Assert.Same(first, outline.Lines(40));

        // The same filter text is not a change.
        outline.SetFilter(string.Empty);
        Assert.Same(first, outline.Lines(40));

        IReadOnlyList<OutlineLine> otherWidth = outline.Lines(41);
        Assert.NotSame(first, otherWidth);

        outline.Expand(customers);
        IReadOnlyList<OutlineLine> expanded = outline.Lines(41);
        Assert.NotSame(otherWidth, expanded);
        Assert.Same(expanded, outline.Lines(41));
        Assert.StartsWith("▾ ⊞ sales.customers", Text(expanded[0]));
        Assert.Equal("    loading…", Text(expanded[1]));
    }

    [Fact]
    public void Index_and_incoming_key_column_parts_keep_names_and_separators_distinct_when_clipped()
    {
        var t = Ref("sales", "t");
        var details = new CatalogDetails(t, [], [],
            [new CatalogIndex("ix", null, null, null,
                [new CatalogIndexColumn("a, b", true), new CatalogIndexColumn("literal desc", false), new CatalogIndexColumn(new string('x', 50), false)],
                ["included, name"], null, null)],
            [new CatalogKey("fk", CatalogKeyKind.ForeignKey, ["other"], t, ["local, desc", "next"], null, null, null, true)], null);
        var lines = OutlineLines.Details(t, CatalogObjectKind.Table, details, new HashSet<CatalogSection> { CatalogSection.Indexes, CatalogSection.Keys });
        var index = lines.Single(line => line.Kind == OutlineLineKind.TableRow && line.Section == CatalogSection.Indexes);
        Assert.Contains(index.Spans, span => span.Text.Trim() == "ix" && span.Role == OutlineRole.Name);
        Assert.Contains(index.Spans, span => span.Text == "a, b" && span.Role == OutlineRole.ColumnName);
        Assert.Contains(index.Spans, span => span.Text == " desc" && span.Role == OutlineRole.Value);
        Assert.Contains(index.Spans, span => span.Text == "literal desc" && span.Role == OutlineRole.ColumnName);
        Assert.Contains(index.Spans, span => span.Text.Contains('…') && span.Role == OutlineRole.Value);
        Assert.Contains(index.Spans, span => span.Text == "included, name" && span.Role == OutlineRole.ColumnName);
        var key = lines.Single(line => line.Kind == OutlineLineKind.TableRow && line.Section == CatalogSection.Keys);
        Assert.Contains(key.Spans, span => span.Text.Trim() == "fk" && span.Role == OutlineRole.Name);
        Assert.Contains(key.Spans, span => span.Text == "local, desc" && span.Role == OutlineRole.ColumnName);
        Assert.Contains(key.Spans, span => span.Text == "next" && span.Role == OutlineRole.ColumnName);
    }

    [Fact]
    public void Lines_have_the_roles_the_view_colours_them_by()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, 5));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(t, [new MetadataEntry("k", "v")], [new CatalogColumn(1, "a", "int", false, null, null, null, [])], [], [], null));
        outline.Expand(t);

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);

        Assert.Equal(
            new[] { OutlineRole.Fold, OutlineRole.Dim, OutlineRole.KindSymbol, OutlineRole.Dim, OutlineRole.Name },
            lines[0].Spans.Select(span => span.Role).Take(5));
        Assert.Equal(OutlineLineKind.Object, lines[0].Kind);
        Assert.True(lines[0].CanFold);
        Assert.True(lines[0].Expanded);
        // A metadata line is its indent (dim), its key with the padding (dim) and its value.
        Assert.Equal(OutlineRole.Dim, lines[1].Spans[0].Role);
        Assert.Equal(OutlineRole.Dim, lines[1].Spans[1].Role);
        Assert.Equal(OutlineRole.Value, lines[1].Spans[^1].Role);
        Assert.Equal(OutlineRole.TableHeader, lines[3].Spans.Last().Role);
        Assert.Equal(OutlineRole.Value, lines[4].Spans[^1].Role);
        Assert.True(lines[2].CanFold);
        Assert.Equal(CatalogSection.Columns, lines[2].Section);
        Assert.Equal(OutlineRole.SectionName, lines[2].Spans[^1].Role);
    }

    [Fact]
    public void A_columns_row_has_its_pk_position_in_the_value_role_its_name_and_type_in_their_roles_and_its_other_cells_as_values()
    {
        CatalogOutline outline = Loaded(Obj(null, "t", CatalogObjectKind.Table, 5));
        var t = Ref(null, "t");
        outline.SetDetails(new CatalogDetails(
            t,
            [],
            [new CatalogColumn(1, "id", "bigint", false, null, null, null, [])],
            [new CatalogIndex("pk_t", "BTREE", true, true, [new CatalogIndexColumn("id", false)], [], null, false)],
            [],
            null));
        outline.Expand(t);

        // The object, its Columns section, the table header, then the row.
        OutlineLine row = outline.Lines(80)[3];

        Assert.Equal(OutlineLineKind.TableRow, row.Kind);
        // The indent, then the pk position (a value, like the other cells), the name, the type, and the null column, whose trailing spaces
        // are not spans.
        Assert.Equal(
            new[] { OutlineRole.Dim, OutlineRole.Value, OutlineRole.ColumnName, OutlineRole.ColumnType, OutlineRole.Value },
            row.Spans.Select(span => span.Role));
        Assert.Equal("1↑", row.Spans[1].Text.TrimEnd(' '));
        Assert.Equal("id", row.Spans[2].Text.TrimEnd(' '));
        Assert.Equal("bigint", row.Spans[3].Text.TrimEnd(' '));
        Assert.Equal("not null", row.Spans[4].Text);
    }

    [Fact]
    public void A_negative_width_is_refused()
    {
        var outline = new CatalogOutline(CatalogCapabilities.None);

        Assert.Throws<ArgumentOutOfRangeException>(() => outline.Lines(-1));
    }

    [Fact]
    public void The_capabilities_are_those_the_outline_was_made_with()
    {
        var outline = new CatalogOutline(CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates);

        Assert.Equal(CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates, outline.Capabilities);
    }

    [Fact]
    public void Lines_index_several_open_objects_at_the_start_the_middle_and_the_end()
    {
        CatalogOutline outline = Loaded(
            Obj(null, "a", CatalogObjectKind.Table),
            Obj(null, "b", CatalogObjectKind.Table),
            Obj(null, "c", CatalogObjectKind.Table),
            Obj(null, "d", CatalogObjectKind.Table),
            Obj(null, "e", CatalogObjectKind.Table),
            Obj(null, "f", CatalogObjectKind.Table));

        // a and f (at the start and the end) have one column, c (in the middle) two: a block is its Columns section (1 line), its header
        // (1), one row per column, Indexes (0) and Keys (0). a's block is 5 lines, c's 6, f's 5.
        outline.SetDetails(Details(Ref(null, "a"), columns: [Column(1)]));
        outline.SetDetails(Details(Ref(null, "c"), columns: [Column(1), Column(2)]));
        outline.SetDetails(Details(Ref(null, "f"), columns: [Column(1)]));
        outline.Expand(Ref(null, "a"));
        outline.Expand(Ref(null, "c"));
        outline.Expand(Ref(null, "f"));

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);

        Assert.Equal(22, lines.Count);
        Assert.Equal("▾ ⊞ a", Text(lines[0]));
        Assert.Equal("  ▾ Columns (1)", Text(lines[1]));
        Assert.Equal("    Keys (0)", Text(lines[5]));
        Assert.Equal("▸ ⊞ b", Text(lines[6]));
        Assert.Equal("▾ ⊞ c", Text(lines[7]));
        Assert.Equal("  ▾ Columns (2)", Text(lines[8]));
        Assert.Equal("    Keys (0)", Text(lines[13]));
        Assert.Equal("▸ ⊞ d", Text(lines[14]));
        Assert.Equal("▸ ⊞ e", Text(lines[15]));
        Assert.Equal("▾ ⊞ f", Text(lines[16]));
        Assert.Equal("  ▾ Columns (1)", Text(lines[17]));
        Assert.Equal("    Keys (0)", Text(lines[21]));
        Assert.Equal(lines[16].Object, Ref(null, "f"));
        Assert.Equal(lines[17].Object, Ref(null, "f"));
    }

    [Fact]
    public void LineOf_gives_the_line_of_each_visible_object_and_minus_one_for_the_others()
    {
        CatalogOutline outline = Loaded(
            Obj(null, "a", CatalogObjectKind.Table),
            Obj(null, "b", CatalogObjectKind.Table),
            Obj(null, "c", CatalogObjectKind.Table),
            Obj(null, "d", CatalogObjectKind.Table),
            Obj(null, "e", CatalogObjectKind.Table),
            Obj(null, "f", CatalogObjectKind.Table));
        outline.SetDetails(Details(Ref(null, "a"), columns: [Column(1)]));
        outline.SetDetails(Details(Ref(null, "c"), columns: [Column(1), Column(2)]));
        outline.SetDetails(Details(Ref(null, "f"), columns: [Column(1)]));
        outline.Expand(Ref(null, "a"));
        outline.Expand(Ref(null, "c"));
        outline.Expand(Ref(null, "f"));

        Assert.Equal(0, outline.LineOf(Ref(null, "a")));
        Assert.Equal(6, outline.LineOf(Ref(null, "b")));
        Assert.Equal(7, outline.LineOf(Ref(null, "c")));
        Assert.Equal(14, outline.LineOf(Ref(null, "d")));
        Assert.Equal(15, outline.LineOf(Ref(null, "e")));
        Assert.Equal(16, outline.LineOf(Ref(null, "f")));
        Assert.Equal(-1, outline.LineOf(Ref(null, "zz")));

        // Filtered out: c's block goes with it, and a is not visible even though it is open.
        outline.SetFilter("c");
        Assert.Equal(7, outline.Lines(80).Count);
        Assert.Equal(0, outline.LineOf(Ref(null, "c")));
        Assert.Equal(-1, outline.LineOf(Ref(null, "a")));
        Assert.Equal("  ▾ Columns (2)", Text(outline.Lines(80)[1]));
    }

    [Fact]
    public void Only_the_object_lines_that_are_read_are_built_even_for_fifty_thousand_objects()
    {
        var objects = new CatalogObject[50_000];
        for (int i = 0; i < objects.Length; i++)
        {
            // The even ones contain "a" and the odd ones "b", so the filter "a" shows 25 000 objects.
            string name = (i % 2 == 0 ? "a" : "b") + i.ToString(CultureInfo.InvariantCulture);
            objects[i] = Obj("s", name, CatalogObjectKind.Table);
        }

        CatalogOutline outline = Loaded(new CatalogListing(objects, Capped: false));
        outline.SetFilter("a");
        var middle = Ref("s", "a25000");
        outline.SetDetails(Details(middle, columns: [Column(1), Column(2)]));
        outline.Expand(middle);

        IReadOnlyList<OutlineLine> lines = outline.Lines(80);

        // 25 000 objects and the 6 detail lines of the open one.
        Assert.Equal(25_006, lines.Count);
        Assert.Equal(0, outline.ObjectLinesBuilt);

        Assert.Equal("▾ ⊞ s.a25000", Text(lines[12_500]));
        Assert.Equal("  ▾ Columns (2)", Text(lines[12_501]));
        Assert.Equal("▸ ⊞ s.a25002", Text(lines[12_507]));
        Assert.Equal("▸ ⊞ s.a49998", Text(lines[25_005]));
        Assert.Equal(3, outline.ObjectLinesBuilt);

        // Reading a line again keeps it, and the lookup of a line does not build one.
        Assert.Same(lines[12_500], lines[12_500]);
        Assert.Equal(12_500, outline.LineOf(middle));
        Assert.Equal(12_507, outline.LineOf(Ref("s", "a25002")));
        Assert.Equal(-1, outline.LineOf(Ref("s", "b1")));
        Assert.Equal(3, outline.ObjectLinesBuilt);
    }

    [Fact]
    public void A_loaded_listing_with_no_objects_says_so_in_one_line()
    {
        CatalogOutline outline = new(CatalogCapabilities.None);
        outline.SetListing(new CatalogListing([], false));

        IReadOnlyList<OutlineLine> lines = outline.Lines(40);

        Assert.Equal(new[] { "no tables or views" }, Texts(lines));
        Assert.Equal(OutlineRole.Message, lines[0].Spans[0].Role);
        Assert.Single(lines);
        Assert.Equal(-1, outline.LineOf(Ref(null, "t")));
        Assert.Equal("0", outline.CountText);
    }

    [Fact]
    public void A_filter_that_matches_nothing_says_so_in_one_line()
    {
        CatalogOutline outline = Loaded(Listing4());

        outline.SetFilter("zzz");

        IReadOnlyList<OutlineLine> lines = outline.Lines(40);
        Assert.Equal(new[] { "no objects match the filter" }, Texts(lines));
        Assert.Equal(OutlineRole.Message, lines[0].Spans[0].Role);
        Assert.Single(lines);
        Assert.Equal(-1, outline.LineOf(Ref("sales", "orders")));
        Assert.Equal("0 of 4", outline.CountText);

        outline.SetFilter(string.Empty);
        Assert.Equal(4, outline.Lines(40).Count);
    }

    [Fact]
    public void Search_targets_are_in_outline_order_and_hold_the_loaded_text_of_collapsed_objects()
    {
        CatalogOutline outline = Searched();

        // The collapsed objects contribute their loaded metadata, rows and definition lines; orders' details are not loaded, so it is its name alone.
        Assert.Equal(
            new[]
            {
                "sales.customers Name 0: sales.customers",
                "sales.customers Metadata 0: MS_Description|One row",
                "sales.customers Metadata 1: owner_team|billing",
                "sales.customers TableRow 0: |id|bigint|not null||||",
                "sales.orders Name 0: sales.orders",
                "sales.v_open_orders Name 0: sales.v_open_orders",
                "sales.v_open_orders DefinitionLine 0: select 1",
                "sales.v_open_orders DefinitionLine 1:     from t",
            },
            outline.Targets().Select(Describe).ToList());
        Assert.Equal(0, outline.ObjectLinesBuilt);
    }

    [Fact]
    public void A_filter_limits_the_search_targets_to_the_objects_it_shows()
    {
        CatalogOutline outline = Searched();

        // "customers" matches the object's name only; the view and the table, whose names do not hold it, are not searched.
        outline.SetFilter("customers");

        Assert.Equal(
            new[]
            {
                "sales.customers Name 0: sales.customers",
                "sales.customers Metadata 0: MS_Description|One row",
                "sales.customers Metadata 1: owner_team|billing",
                "sales.customers TableRow 0: |id|bigint|not null||||",
            },
            outline.Targets().Select(Describe).ToList());
    }

    [Fact]
    public void FindTarget_goes_to_the_next_or_previous_target_after_the_cursor_and_wraps_at_the_ends()
    {
        CatalogOutline outline = Searched();

        // "bill" is in one target only: the metadata entry owner_team = billing of customers, which is the object of line 0.
        static bool Bill(OutlineTarget target) => target.Texts.Any(text => text.Contains("bill", StringComparison.OrdinalIgnoreCase));

        OutlineTarget? found = outline.FindTarget(outline.PositionOfLine(0, 80), next: true, Bill, out bool wrapped);
        Assert.Equal((OutlinePart.Metadata, 1, false), (found!.Part, found.Index, wrapped));

        found = outline.FindTarget(outline.PositionOfLine(1, 80), next: true, Bill, out wrapped);
        Assert.Equal((OutlinePart.Metadata, 1, true), (found!.Part, found.Index, wrapped));

        found = outline.FindTarget(outline.PositionOfLine(1, 80), next: false, Bill, out wrapped);
        Assert.Equal((OutlinePart.Metadata, 1, false), (found!.Part, found.Index, wrapped));

        found = outline.FindTarget(outline.PositionOfLine(0, 80), next: false, Bill, out wrapped);
        Assert.Equal((OutlinePart.Metadata, 1, true), (found!.Part, found.Index, wrapped));

        Assert.Null(outline.FindTarget(outline.PositionOfLine(0, 80), next: true, target => target.Texts.Any(text => text == "zzz"), out wrapped));
        Assert.False(wrapped);
    }

    [Fact]
    public void Reveal_opens_the_section_that_hides_a_row_and_the_object_that_hides_a_metadata_entry()
    {
        var customers = Ref("sales", "customers");
        CatalogOutline outline = Loaded(Obj("sales", "customers", CatalogObjectKind.Table));
        outline.SetDetails(Details(
            customers,
            columns: [new CatalogColumn(1, "id", "bigint", false, null, null, null, [])],
            indexes: [new CatalogIndex("ix_zebra", "BTREE", false, false, [new CatalogIndexColumn("id", false)], [], null, false)],
            metadata: [new MetadataEntry("owner_team", "billing")]));

        // The Indexes section is closed: its row is found, and revealing it opens the object and the section and gives the row's line.
        OutlineTarget row = outline.Targets().Single(target => target.Part == OutlinePart.TableRow && target.Section == CatalogSection.Indexes);
        Assert.False(outline.IsExpanded(customers));

        int line = outline.Reveal(row, 80);

        Assert.True(outline.IsExpanded(customers));
        Assert.True(outline.IsSectionExpanded(customers, CatalogSection.Indexes));
        Assert.Contains("ix_zebra", Text(outline.Lines(80)[line]), StringComparison.Ordinal);

        // A metadata entry of a closed object: the object opens, and the entry's line is the first one under the object's line.
        CatalogOutline closed = Loaded(Obj("sales", "customers", CatalogObjectKind.Table));
        closed.SetDetails(Details(customers, metadata: [new MetadataEntry("owner_team", "billing")]));
        OutlineTarget metadata = closed.Targets().Single(target => target.Part == OutlinePart.Metadata);

        int metadataLine = closed.Reveal(metadata, 80);

        Assert.True(closed.IsExpanded(customers));
        Assert.Equal(closed.LineOf(customers) + 1, metadataLine);
        Assert.Equal("    owner_team  billing", Text(closed.Lines(80)[metadataLine]));

        // An object's name opens nothing.
        CatalogOutline named = Loaded(Obj("sales", "customers", CatalogObjectKind.Table));
        Assert.Equal(0, named.Reveal(named.Targets().Single(), 80));
        Assert.False(named.IsExpanded(customers));
    }

    [Fact]
    public void A_search_over_fifty_thousand_collapsed_objects_builds_no_line_and_reads_no_details_it_does_not_have()
    {
        var objects = new CatalogObject[50_000];
        for (int i = 0; i < objects.Length; i++)
        {
            objects[i] = Obj("s", "t" + i.ToString(CultureInfo.InvariantCulture), CatalogObjectKind.Table);
        }

        CatalogOutline outline = Loaded(new CatalogListing(objects, Capped: false));
        var needle = Ref("s", "t42000");
        outline.SetDetails(Details(needle, columns: [new CatalogColumn(1, "needle_col", "int", false, null, null, null, [])]));

        OutlineTarget? found = outline.FindTarget(new OutlinePosition(-1, 0, 0), next: true, target => target.Texts.Any(text => text.Contains("needle")), out bool wrapped);

        Assert.Equal(needle, found!.Object);
        Assert.Equal(OutlinePart.TableRow, found.Part);
        Assert.False(wrapped);
        Assert.Equal(0, outline.ObjectLinesBuilt);
    }

    // The outline of the search tests: three objects, with the loaded details of customers (its metadata and one column) and of a view with a
    // two-line definition. Orders' details are not loaded. Nothing is open.
    private static CatalogOutline Searched()
    {
        var customers = Ref("sales", "customers");
        var view = Ref("sales", "v_open_orders");
        CatalogOutline outline = Loaded(
            Obj("sales", "customers", CatalogObjectKind.Table),
            Obj("sales", "orders", CatalogObjectKind.Table),
            Obj("sales", "v_open_orders", CatalogObjectKind.View));
        outline.SetDetails(Details(
            customers,
            columns: [new CatalogColumn(1, "id", "bigint", false, null, null, null, [])],
            metadata: [new MetadataEntry("MS_Description", "One row"), new MetadataEntry("owner_team", "billing")]));
        outline.SetDetails(Details(view, definition: "select 1\n\tfrom t"));
        return outline;
    }

    private static string Describe(OutlineTarget target) =>
        $"{OutlineFilter.Qualified(target.Object)} {target.Part} {target.Index}: {string.Join("|", target.Texts)}";

    private static CatalogObjectRef Ref(string? schema, string name) => new(schema, name);

    private static CatalogColumn Column(int ordinal) =>
        new(ordinal, "c" + ordinal.ToString(CultureInfo.InvariantCulture), "int", false, null, null, null, []);

    private static CatalogObject Obj(string? schema, string name, CatalogObjectKind kind, long? rows = null, params MetadataEntry[] metadata) =>
        new(Ref(schema, name), kind, metadata, rows);

    private static CatalogListing Listing4() => new(
        [
            Obj("sales", "customers", CatalogObjectKind.Table, 12004, new MetadataEntry("owner_team", "billing")),
            Obj("sales", "orders", CatalogObjectKind.Table, 1204331, new MetadataEntry("MS_Description", "One row per customer order")),
            Obj("sales", "v_open_orders", CatalogObjectKind.View, null, new MetadataEntry("MS_Description", "all open orders")),
            Obj("dbo", "Orders", CatalogObjectKind.Table, null),
        ],
        false);

    private static CatalogOutline Loaded(params CatalogObject[] objects) => Loaded(new CatalogListing(objects, false));

    private static CatalogOutline Loaded(CatalogListing listing)
    {
        var outline = new CatalogOutline(CatalogCapabilities.None);
        outline.SetListing(listing);
        return outline;
    }

    private static CatalogDetails Details(
        CatalogObjectRef obj,
        IReadOnlyList<CatalogColumn>? columns = null,
        IReadOnlyList<CatalogIndex>? indexes = null,
        IReadOnlyList<CatalogKey>? keys = null,
        string? definition = null,
        IReadOnlyList<MetadataEntry>? metadata = null) =>
        new(obj, metadata ?? [], columns ?? [], indexes ?? [], keys ?? [], definition);

    private static string Spaces(int count) => new(' ', count);

    private static string Text(OutlineLine line) => string.Concat(line.Spans.Select(span => span.Text));

    private static List<string> Texts(IEnumerable<OutlineLine> lines) => lines.Select(Text).ToList();
}
