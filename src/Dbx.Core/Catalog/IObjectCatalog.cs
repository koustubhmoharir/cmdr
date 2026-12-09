using System.Data.Common;

namespace Dbx.Core.Catalog;

/// <summary>
/// Reads the objects of a database and their details over an open connection. A catalog holds no state between calls and is
/// shared; the caller owns the connection and the loader (<see cref="CatalogLoader"/>) opens it.
/// </summary>
public interface IObjectCatalog
{
    /// <summary>What the catalog can give beyond names, columns, indexes and keys.</summary>
    CatalogCapabilities Capabilities { get; }

    /// <summary>
    /// Lists the tables and views of the database, without system schemas, in order.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="objectCap">The most objects to keep; the listing says so when there are more.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The listing.</returns>
    Task<CatalogListing> ListObjectsAsync(DbConnection connection, int objectCap, CancellationToken token);

    /// <summary>
    /// Reads the details of the given tables and views. An object the database does not have has no entry in the result.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="objects">The objects; duplicates are read once.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The details by object.</returns>
    Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        DbConnection connection,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken token);

    /// <summary>
    /// Finds the tables and views with a column whose name, or whose metadata, contains the text, ignoring case. The text is matched
    /// literally: its wildcard characters are not wildcards. Only a catalog with <see cref="CatalogCapabilities.ColumnSearch"/> searches.
    /// </summary>
    /// <param name="connection">An open connection.</param>
    /// <param name="text">The text to find. Empty text is no search: the result is empty.</param>
    /// <param name="objectCap">The most objects to keep; the result says so when there are more.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>The objects with a matching column, in listing order.</returns>
    /// <exception cref="NotSupportedException">The catalog has no column search.</exception>
    Task<CatalogColumnSearch> SearchColumnsAsync(DbConnection connection, string text, int objectCap, CancellationToken token);
}
