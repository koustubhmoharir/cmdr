using System.Data;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// Builds the schema collections the fake connection serves. Every column is untyped, so a value is stored as the test wrote it; a null
/// is a database null.
/// </summary>
internal static class SchemaTables
{
    /// <summary>A table with the given columns and rows.</summary>
    /// <param name="columns">The column names.</param>
    /// <param name="rows">The rows, each with one value per column; null is a database null.</param>
    public static DataTable Create(string[] columns, params object?[][] rows)
    {
        var table = new DataTable();
        foreach (string column in columns)
        {
            table.Columns.Add(column, typeof(object));
        }

        foreach (object?[] row in rows)
        {
            table.Rows.Add(row.Select(value => value ?? DBNull.Value).ToArray());
        }

        return table;
    }

    /// <summary>The <c>MetaDataCollections</c> table that lists the given collections.</summary>
    /// <param name="names">The collections the provider lists.</param>
    public static DataTable Collections(params string[] names) =>
        Create(["CollectionName"], names.Select(name => new object?[] { name }).ToArray());

    /// <summary>The <c>Restrictions</c> table: the collection, the restriction's name and its number (from 1).</summary>
    /// <param name="restrictions">The restriction rows.</param>
    public static DataTable Restrictions(params (string Collection, string Name, int Number)[] restrictions) =>
        Create(
            ["CollectionName", "RestrictionName", "RestrictionNumber"],
            restrictions.Select(r => new object?[] { r.Collection, r.Name, r.Number }).ToArray());
}
