using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;

namespace Dbx.Tui;

/// <summary>
/// Reads the objects of a connection's database for the Tables and views tab: the listing, and the details of given objects. The window holds
/// one per configuration, made with the configuration's opener so that it shares it with the query tabs. Tests substitute fakes, driven by gates.
/// </summary>
internal interface ICatalogLoader
{
    /// <summary>What the catalog of the connection's provider can give beyond names, columns, indexes and keys. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    CatalogCapabilities CapabilitiesOf(ConnectionSpec spec);

    /// <summary>Lists the tables and views of the connection's database, keeping at most the object cap.</summary>
    /// <param name="spec">The connection to list.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The listing. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<CatalogListing> ListObjectsAsync(ConnectionSpec spec, CancellationToken token);

    /// <summary>Reads the details of the given objects.</summary>
    /// <param name="spec">The connection the objects belong to.</param>
    /// <param name="objects">The objects whose details are wanted. An object the database does not have has no entry in the result.</param>
    /// <param name="token">Cancels the load.</param>
    /// <returns>The details by object. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        ConnectionSpec spec,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken token);

    /// <summary>Finds the tables and views with a column whose name or metadata contains the text. Only for a catalog with column search.</summary>
    /// <param name="spec">The connection to search.</param>
    /// <param name="text">The text to find; empty text is no search.</param>
    /// <param name="token">Cancels the search.</param>
    /// <returns>The matching objects. Errors are a <see cref="Dbx.Core.DbxException"/> in the task; cancellation cancels the task.</returns>
    Task<CatalogColumnSearch> SearchColumnsAsync(ConnectionSpec spec, string text, CancellationToken token);
}

/// <summary>The loader of the application: a <see cref="CatalogLoader"/> of the configuration, which opens its connections through the shared opener.</summary>
internal sealed class CoreCatalogLoader : ICatalogLoader
{
    private readonly CatalogLoader _loader;

    /// <summary>Wraps a loader.</summary>
    /// <param name="loader">The core loader of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is <c>null</c>.</exception>
    public CoreCatalogLoader(CatalogLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        _loader = loader;
    }

    /// <inheritdoc/>
    public CatalogCapabilities CapabilitiesOf(ConnectionSpec spec) => _loader.CapabilitiesOf(spec);

    /// <inheritdoc/>
    public Task<CatalogListing> ListObjectsAsync(ConnectionSpec spec, CancellationToken token) => _loader.ListObjectsAsync(spec, token);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        ConnectionSpec spec,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken token) => _loader.LoadDetailsAsync(spec, objects, token);

    /// <inheritdoc/>
    public Task<CatalogColumnSearch> SearchColumnsAsync(ConnectionSpec spec, string text, CancellationToken token) =>
        _loader.SearchColumnsAsync(spec, text, token);
}
