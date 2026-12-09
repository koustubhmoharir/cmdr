using System.Data;
using System.Data.Common;

namespace Dbx.Core.Catalog;

/// <summary>
/// The schema collections of one connection, read the way <see cref="GenericCatalog"/> needs them: which collections the provider
/// lists, the restriction numbers that name the schema and the table in each of them, and the rows of a collection for one object.
/// One reader serves one catalog call and is not kept.
/// </summary>
/// <remarks>
/// A collection the provider does not list is never asked for. A listed collection that the provider refuses (an
/// <see cref="ArgumentException"/> or a <see cref="NotSupportedException"/>) reads as not listed. A <see cref="DbException"/> is not
/// caught here: it is the failure of the connection, and the loader reports it.
/// </remarks>
internal sealed class GenericSchemaReader
{
    private readonly DbConnection connection;
    private readonly Dictionary<string, string> listed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Positions> restrictions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataTable?> unrestricted = new(StringComparer.OrdinalIgnoreCase);

    private GenericSchemaReader(DbConnection connection)
    {
        this.connection = connection;
    }

    /// <summary>The restriction numbers (from 1) of one collection that name the schema and the table; null where there is none.</summary>
    private sealed class Positions
    {
        public int? Schema { get; set; }

        public int? Table { get; set; }
    }

    /// <summary>
    /// Reads the collection list and the restriction table of the connection. A provider that does not list <c>Restrictions</c>
    /// has no restrictions, and every object is read by filtering the whole collection in memory.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="token">Cancels the reads.</param>
    /// <returns>The reader.</returns>
    public static async Task<GenericSchemaReader> OpenAsync(DbConnection connection, CancellationToken token)
    {
        var reader = new GenericSchemaReader(connection);
        DataTable collections = await connection.GetSchemaAsync("MetaDataCollections", token).ConfigureAwait(false);
        DataColumn? collectionName = DataRowFields.Find(collections, "CollectionName");
        foreach (DataRow row in collections.Rows)
        {
            string? name = DataRowFields.Text(row, collectionName);
            if (!string.IsNullOrEmpty(name))
            {
                reader.listed.TryAdd(name, name);
            }
        }

        DataTable? restrictionTable = await reader.ReadAsync("Restrictions", [], token).ConfigureAwait(false);
        if (restrictionTable is not null)
        {
            reader.ReadRestrictions(restrictionTable);
        }

        return reader;
    }

    /// <summary>Whether the provider lists the collection, ignoring case.</summary>
    /// <param name="collection">The collection's name, such as <c>Tables</c>.</param>
    public bool IsListed(string collection) => listed.ContainsKey(collection);

    /// <summary>
    /// The rows of a collection for one object. A collection with a table restriction is read for that table alone (with the
    /// schema restriction too, when the provider has one and the object has a schema); any other is read whole, once, and kept
    /// for the other objects of the call. The caller filters the rows to the object either way.
    /// </summary>
    /// <param name="collection">The collection's name.</param>
    /// <param name="obj">The object.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The table, or null when the provider does not list the collection or refuses it.</returns>
    public async Task<DataTable?> ReadForObjectAsync(string collection, CatalogObjectRef obj, CancellationToken token)
    {
        if (!IsListed(collection))
        {
            return null;
        }

        if (restrictions.TryGetValue(collection, out Positions? positions) && positions.Table is int tablePosition)
        {
            // The restriction array has one slot per restriction, from the first; unnamed slots stay null (no restriction).
            var values = new string?[Math.Max(tablePosition, positions.Schema ?? 0)];
            values[tablePosition - 1] = obj.Name;
            if (positions.Schema is int schemaPosition && obj.Schema is not null)
            {
                values[schemaPosition - 1] = obj.Schema;
            }

            return await ReadAsync(collection, values, token).ConfigureAwait(false);
        }

        if (!unrestricted.TryGetValue(collection, out DataTable? table))
        {
            table = await ReadAsync(collection, [], token).ConfigureAwait(false);
            unrestricted[collection] = table;
        }

        return table;
    }

    /// <summary>
    /// Reads a listed collection with the given restrictions (none when the array is empty).
    /// </summary>
    /// <param name="collection">The collection's name.</param>
    /// <param name="restrictionValues">The restriction values by position; null where there is no restriction.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The table, or null when the collection is not listed or the provider refuses it.</returns>
    public async Task<DataTable?> ReadAsync(string collection, string?[] restrictionValues, CancellationToken token)
    {
        if (!listed.TryGetValue(collection, out string? actual))
        {
            return null;
        }

        try
        {
            return restrictionValues.Length == 0
                ? await connection.GetSchemaAsync(actual, token).ConfigureAwait(false)
                : await connection.GetSchemaAsync(actual, restrictionValues, token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    // Restriction rows: collection, name, number. The schema is the restriction named like "schema" or "owner"; the table is named like
    // "table", but not "table type". The numbers come from the provider, never from a position assumed here.
    private void ReadRestrictions(DataTable table)
    {
        DataColumn? collection = DataRowFields.Find(table, "CollectionName");
        DataColumn? name = DataRowFields.Find(table, "RestrictionName");
        DataColumn? number = DataRowFields.Find(table, "RestrictionNumber");
        if (collection is null || name is null || number is null)
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            string? collectionName = DataRowFields.Text(row, collection);
            string? restrictionName = DataRowFields.Text(row, name);
            long? position = DataRowFields.Integer(row, number);
            if (string.IsNullOrEmpty(collectionName) || string.IsNullOrEmpty(restrictionName) || position is null || position < 1)
            {
                continue;
            }

            if (!restrictions.TryGetValue(collectionName, out Positions? positions))
            {
                positions = new Positions();
                restrictions[collectionName] = positions;
            }

            if (IsSchemaRestriction(restrictionName))
            {
                positions.Schema ??= (int)position.Value;
            }
            else if (IsTableRestriction(restrictionName))
            {
                positions.Table ??= (int)position.Value;
            }
        }
    }

    private static bool IsSchemaRestriction(string name) =>
        name.Contains("schema", StringComparison.OrdinalIgnoreCase) || name.Equals("owner", StringComparison.OrdinalIgnoreCase);

    private static bool IsTableRestriction(string name) =>
        name.Contains("table", StringComparison.OrdinalIgnoreCase) && !name.Contains("type", StringComparison.OrdinalIgnoreCase);
}
