using Dbx.Core.Schema;

namespace Dbx.Core.Tests.Language;

/// <summary>
/// The schema that the completion tests share, built by hand: two schemas (<c>dbo</c>, the search path, and <c>sales</c>), a view, a
/// routine, and the columns of two tables loaded while the view and the table in <c>sales</c> are not.
/// </summary>
internal static class CompletionSchemas
{
    /// <summary><c>dbo.orders</c>: a table whose columns are loaded (<c>customer_id</c>, <c>id</c>, <c>total</c>).</summary>
    public static readonly SchemaObject Orders = new("dbo", "orders", SchemaObjectKind.Table);

    /// <summary><c>dbo.customers</c>: a table whose columns are loaded (<c>id</c>, <c>name</c>).</summary>
    public static readonly SchemaObject Customers = new("dbo", "customers", SchemaObjectKind.Table);

    /// <summary><c>dbo.v_totals</c>: a view whose columns are not loaded.</summary>
    public static readonly SchemaObject Totals = new("dbo", "v_totals", SchemaObjectKind.View);

    /// <summary><c>sales.invoices</c>: a table outside the search path whose columns are not loaded.</summary>
    public static readonly SchemaObject Invoices = new("sales", "invoices", SchemaObjectKind.Table);

    /// <summary><c>dbo.get_total</c>: a function.</summary>
    public static readonly SchemaRoutine GetTotal = new("dbo", "get_total", SchemaRoutineKind.Function);

    /// <summary>The schema: names, the search path <c>dbo</c>, and the loaded columns.</summary>
    /// <returns>The schema information.</returns>
    public static SchemaInfo Sample()
    {
        var names = new DbSchema(["dbo", "sales"], [Orders, Customers, Totals, Invoices], [GetTotal], ["dbo"], false);
        var columns = new SchemaColumns();
        columns.Request([Orders, Customers]);
        columns.Loaded(
            [Orders, Customers],
            new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>>
            {
                [Orders] = [new SchemaColumn("id", "integer", 1), new SchemaColumn("customer_id", "integer", 2), new SchemaColumn("total", "numeric", 3)],
                [Customers] = [new SchemaColumn("id", "integer", 1), new SchemaColumn("name", "varchar(50)", 2)],
            });
        return new SchemaInfo(names, columns);
    }
}
