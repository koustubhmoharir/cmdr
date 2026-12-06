using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Schema;

/// <summary>
/// The lookups of <see cref="DbSchema"/>: case rules, the exact-case preference, the search path and the unique-name fallback, and
/// ambiguity giving no result. The expected values are written out by hand.
/// </summary>
public sealed class DbSchemaTests
{
    private static readonly SchemaObject PublicUsersTable = new("public", "Users", SchemaObjectKind.Table);
    private static readonly SchemaObject PublicUsersView = new("public", "users", SchemaObjectKind.View);
    private static readonly SchemaObject PublicOrdersTable = new("public", "orders", SchemaObjectKind.Table);
    private static readonly SchemaObject AppOrdersView = new("app", "orders", SchemaObjectKind.View);
    private static readonly SchemaObject SalesInvoicesTable = new("Sales", "Invoices", SchemaObjectKind.Table);
    private static readonly SchemaObject SalesBoxTable = new("Sales", "Box", SchemaObjectKind.Table);
    private static readonly SchemaObject OtherBoxTable = new("other", "Box", SchemaObjectKind.Table);
    private static readonly SchemaRoutine PublicCalcTotal = new("public", "calc_total", SchemaRoutineKind.Function);
    private static readonly SchemaRoutine AppReset = new("app", "reset", SchemaRoutineKind.Procedure);

    private static DbSchema Sample() => new(
        ["public", "Sales", "app", "other"],
        [PublicUsersTable, PublicUsersView, PublicOrdersTable, AppOrdersView, SalesInvoicesTable, SalesBoxTable, OtherBoxTable],
        [PublicCalcTotal, AppReset],
        ["app", "public"],
        false);

    [Fact]
    public void Schema_names_match_ignoring_case_and_return_the_database_spelling()
    {
        DbSchema schema = Sample();

        Assert.Equal("public", schema.SchemaNamed("PUBLIC"));
        Assert.Equal("Sales", schema.SchemaNamed("sales"));
        Assert.Null(schema.SchemaNamed("missing"));
    }

    [Fact]
    public void An_ambiguous_schema_name_gives_no_schema_unless_one_is_exact()
    {
        var schema = new DbSchema(["Sales", "sales"], [], [], [], false);

        Assert.Equal("Sales", schema.SchemaNamed("Sales"));
        Assert.Equal("sales", schema.SchemaNamed("sales"));
        Assert.Null(schema.SchemaNamed("SALES"));
    }

    [Fact]
    public void Objects_of_a_schema_are_found_by_any_case_of_the_schema_name()
    {
        DbSchema schema = Sample();

        Assert.Equal([SalesInvoicesTable, SalesBoxTable], schema.ObjectsIn("sales"));
        Assert.Equal([AppOrdersView], schema.ObjectsIn("APP"));
        Assert.Empty(schema.ObjectsIn("missing"));
    }

    [Fact]
    public void An_object_is_found_by_schema_and_name_with_the_exact_case_preferred()
    {
        DbSchema schema = Sample();

        Assert.Equal(PublicUsersTable, schema.FindObject("public", "Users"));
        Assert.Equal(PublicUsersView, schema.FindObject("public", "users"));
    }

    [Fact]
    public void Two_objects_matching_ignoring_case_with_no_exact_match_give_no_object()
    {
        DbSchema schema = Sample();

        Assert.Null(schema.FindObject("PUBLIC", "users"));
    }

    [Fact]
    public void A_single_object_matching_ignoring_case_is_found_by_any_case()
    {
        DbSchema schema = Sample();

        Assert.Equal(PublicOrdersTable, schema.FindObject("PUBLIC", "ORDERS"));
        Assert.Equal(SalesInvoicesTable, schema.FindObject("sales", "invoices"));
        Assert.Null(schema.FindObject("public", "invoices"));
    }

    [Fact]
    public void A_bare_name_is_resolved_through_the_search_path_in_path_order()
    {
        DbSchema schema = Sample();

        Assert.Equal(AppOrdersView, schema.ResolveObject("orders"));

        var reversed = new DbSchema(schema.Schemas, schema.Objects, schema.Routines, ["public", "app"], false);
        Assert.Equal(PublicOrdersTable, reversed.ResolveObject("orders"));
    }

    [Fact]
    public void A_bare_name_outside_the_search_path_is_found_where_it_is_unique()
    {
        DbSchema schema = Sample();

        Assert.Equal(SalesInvoicesTable, schema.ResolveObject("Invoices"));
        Assert.Equal(SalesInvoicesTable, schema.ResolveObject("invoices"));
    }

    [Fact]
    public void A_bare_name_prefers_the_exact_case_on_the_search_path()
    {
        DbSchema schema = Sample();

        Assert.Equal(PublicUsersTable, schema.ResolveObject("Users"));
        Assert.Equal(PublicUsersView, schema.ResolveObject("users"));
    }

    [Fact]
    public void A_bare_name_in_two_schemas_outside_the_search_path_gives_no_object()
    {
        DbSchema schema = Sample();

        Assert.Null(schema.ResolveObject("Box"));
    }

    [Fact]
    public void A_bare_name_matching_ignoring_case_in_two_schemas_with_no_exact_match_gives_no_object()
    {
        DbSchema schema = Sample();

        Assert.Null(schema.ResolveObject("box"));
    }

    [Fact]
    public void Routines_are_found_by_schema_and_name_and_resolved_like_objects()
    {
        DbSchema schema = Sample();

        Assert.Equal(PublicCalcTotal, schema.FindRoutine("PUBLIC", "CALC_TOTAL"));
        Assert.Equal([AppReset], schema.RoutinesIn("app"));
        Assert.Equal(AppReset, schema.ResolveRoutine("reset"));
        Assert.Equal(PublicCalcTotal, schema.ResolveRoutine("Calc_Total"));
        Assert.Null(schema.ResolveRoutine("missing"));
    }

    [Fact]
    public void Names_outside_the_search_path_are_found_by_uniqueness_for_routines_too()
    {
        DbSchema schema = new(["other"], [], [new SchemaRoutine("other", "only_here", SchemaRoutineKind.Function)], ["public"], false);

        Assert.Equal(new SchemaRoutine("other", "only_here", SchemaRoutineKind.Function), schema.ResolveRoutine("only_here"));
    }

    [Fact]
    public void Duplicates_in_the_listed_schemas_are_kept_once_in_order()
    {
        var schema = new DbSchema(["public", "app", "public"], [], [], ["public", "public"], false);

        Assert.Equal(["public", "app"], schema.Schemas);
        Assert.Equal(["public"], schema.SearchPath);
    }

    [Fact]
    public void The_cap_flag_is_kept_as_given()
    {
        Assert.True(new DbSchema([], [], [], [], true).ObjectCapReached);
        Assert.False(Sample().ObjectCapReached);
    }

    [Fact]
    public void The_empty_listing_has_nothing_in_it()
    {
        DbSchema empty = DbSchema.Empty;

        Assert.Empty(empty.Schemas);
        Assert.Empty(empty.SearchPath);
        Assert.Empty(empty.Objects);
        Assert.Empty(empty.Routines);
        Assert.False(empty.ObjectCapReached);
        Assert.Null(empty.ResolveObject("anything"));
        Assert.Null(empty.SchemaNamed("public"));
    }
}
