using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Schema;

/// <summary>
/// The state transitions of <see cref="SchemaColumns"/>, and the <see cref="SchemaInfo"/> that combines it with a listing.
/// </summary>
public sealed class SchemaColumnsTests
{
    private static readonly SchemaObject Users = new("public", "users", SchemaObjectKind.Table);
    private static readonly SchemaObject Orders = new("public", "orders", SchemaObjectKind.View);
    private static readonly SchemaObject Gone = new("public", "gone", SchemaObjectKind.Table);
    private static readonly SchemaColumn Id = new("id", "integer", 1);
    private static readonly SchemaColumn Label = new("label", "character varying(50)", 2);

    [Fact]
    public void A_request_returns_every_object_that_is_not_loaded_and_marks_it_loading()
    {
        var cache = new SchemaColumns();

        IReadOnlyList<SchemaObject> needed = cache.Request([Users, Orders]);

        Assert.Equal([Users, Orders], needed);
        Assert.Equal(ColumnState.Loading, cache.StateOf(Users));
        Assert.Equal(ColumnState.Loading, cache.StateOf(Orders));
        Assert.Null(cache.ColumnsOf(Users));
    }

    [Fact]
    public void A_loading_object_is_not_requested_again()
    {
        var cache = new SchemaColumns();
        cache.Request([Users]);

        Assert.Empty(cache.Request([Users]));
        Assert.Equal(ColumnState.Loading, cache.StateOf(Users));
    }

    [Fact]
    public void A_loaded_object_is_not_requested_and_its_columns_are_returned()
    {
        var cache = new SchemaColumns();
        cache.Request([Users]);

        cache.Loaded([Users], new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> { [Users] = [Id, Label] });

        Assert.Equal(ColumnState.Loaded, cache.StateOf(Users));
        Assert.Equal([Id, Label], cache.ColumnsOf(Users));
        Assert.Empty(cache.Request([Users]));
    }

    [Fact]
    public void An_object_missing_from_the_loaded_columns_is_loaded_with_no_columns()
    {
        var cache = new SchemaColumns();
        cache.Request([Users, Gone]);

        cache.Loaded([Users, Gone], new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> { [Users] = [Id] });

        Assert.Equal(ColumnState.Loaded, cache.StateOf(Gone));
        Assert.Equal([], cache.ColumnsOf(Gone));
    }

    [Fact]
    public void A_failed_object_is_not_requested_again_until_cleared()
    {
        var cache = new SchemaColumns();
        cache.Request([Users]);

        cache.Failed([Users]);

        Assert.Equal(ColumnState.Failed, cache.StateOf(Users));
        Assert.Null(cache.ColumnsOf(Users));
        Assert.Empty(cache.Request([Users]));

        cache.Clear();

        Assert.Equal(ColumnState.NotLoaded, cache.StateOf(Users));
        Assert.Equal([Users], cache.Request([Users]));
    }

    [Fact]
    public void Clear_forgets_loaded_columns()
    {
        var cache = new SchemaColumns();
        cache.Request([Users]);
        cache.Loaded([Users], new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> { [Users] = [Id] });

        cache.Clear();

        Assert.Null(cache.ColumnsOf(Users));
        Assert.Equal(ColumnState.NotLoaded, cache.StateOf(Users));
    }

    [Fact]
    public void A_duplicate_in_one_request_is_returned_once()
    {
        var cache = new SchemaColumns();

        Assert.Equal([Users], cache.Request([Users, Users]));
    }

    [Fact]
    public void Objects_that_differ_only_in_case_have_separate_states()
    {
        var cache = new SchemaColumns();
        var upper = new SchemaObject("public", "Users", SchemaObjectKind.Table);

        cache.Request([Users]);

        Assert.Equal(ColumnState.NotLoaded, cache.StateOf(upper));
        Assert.Equal([upper], cache.Request([upper]));
    }

    [Fact]
    public void Columns_of_an_object_that_was_never_requested_are_null()
    {
        Assert.Null(new SchemaColumns().ColumnsOf(Users));
    }

    [Fact]
    public void SchemaInfo_answers_the_names_from_the_listing_and_the_columns_from_the_cache()
    {
        var listing = new DbSchema(["public"], [Users, Orders], [], ["public"], true);
        var cache = new SchemaColumns();
        cache.Request([Users]);
        cache.Loaded([Users], new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>> { [Users] = [Id, Label] });
        ISchemaInfo info = new SchemaInfo(listing, cache);

        Assert.Equal(["public"], info.Schemas);
        Assert.Equal(["public"], info.SearchPath);
        Assert.True(info.ObjectCapReached);
        Assert.Equal(Users, info.ResolveObject("USERS"));
        Assert.Equal([Users, Orders], info.Objects);
        Assert.Equal([Id, Label], info.ColumnsOf(Users));
        Assert.Null(info.ColumnsOf(Orders));
    }
}
