using System.Data.Common;
using Dbx.Core.Config;
using Dbx.Core.Connections;

namespace Dbx.Core.Catalog;

/// <summary>
/// Loads the objects of a connection's database, and the details of given objects, through the catalog of its provider
/// (<see cref="ObjectCatalogs.For"/>). Each load opens its own connection through the shared <see cref="ConnectionOpener"/> and
/// closes it when done, as <see cref="Schema.SchemaLoader"/> does.
/// </summary>
/// <remarks>
/// Errors: cancellation is <see cref="OperationCanceledException"/>; a provider error while the catalog is read is a
/// <see cref="DbxException"/> naming the connection, never its connection string. A connection that cannot be opened is the
/// opener's <see cref="DbxException"/>.
/// </remarks>
public sealed class CatalogLoader
{
    /// <summary>The most objects listed for one connection, when the caller does not give a cap.</summary>
    public const int DefaultObjectCap = 50_000;

    private readonly ConnectionOpener opener;
    private readonly int objectCap;

    /// <summary>Creates a loader.</summary>
    /// <param name="opener">Opens the connections; shared with the query sessions of the configuration.</param>
    /// <param name="objectCap">The most objects listed by <see cref="ListObjectsAsync"/>; the default is 50 000.</param>
    /// <exception cref="ArgumentNullException"><paramref name="opener"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="objectCap"/> is negative.</exception>
    public CatalogLoader(ConnectionOpener opener, int objectCap = DefaultObjectCap)
    {
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        this.opener = opener;
        this.objectCap = objectCap;
    }

    /// <summary>What the catalog of the connection's provider can give beyond names, columns, indexes and keys. Opens no connection.</summary>
    /// <param name="spec">The connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is null.</exception>
    public CatalogCapabilities CapabilitiesOf(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return ObjectCatalogs.For(spec.ProviderInfo).Capabilities;
    }

    /// <summary>Lists the tables and views of the connection's database, keeping at most the object cap.</summary>
    /// <param name="spec">The connection to list.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The listing.</returns>
    /// <exception cref="DbxException">The connection could not be opened, or the database failed while the objects were read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<CatalogListing> ListObjectsAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        IObjectCatalog catalog = ObjectCatalogs.For(spec.ProviderInfo);
        await using OpenedConnection opened = await opener.OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        try
        {
            return await catalog.ListObjectsAsync(opened.Connection, objectCap, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, "could not read the catalog: " + ex.Message), ex);
        }
    }

    /// <summary>
    /// Reads the details of the given objects. With no objects the result is empty and no connection is opened.
    /// </summary>
    /// <param name="spec">The connection the objects belong to.</param>
    /// <param name="objects">The objects; duplicates are read once. An object the database does not have has no entry.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The details by object.</returns>
    /// <exception cref="DbxException">The connection could not be opened, or the database failed while the details were read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        ConnectionSpec spec,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(objects);
        if (objects.Count == 0)
        {
            return new Dictionary<CatalogObjectRef, CatalogDetails>();
        }

        IObjectCatalog catalog = ObjectCatalogs.For(spec.ProviderInfo);
        await using OpenedConnection opened = await opener.OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        try
        {
            return await catalog.LoadDetailsAsync(opened.Connection, objects, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, "could not read the catalog: " + ex.Message), ex);
        }
    }

    /// <summary>
    /// Finds the tables and views with a column whose name or metadata contains the text, ignoring case. Empty text is no search: the
    /// result is empty and no connection is opened.
    /// </summary>
    /// <param name="spec">The connection to search.</param>
    /// <param name="text">The text to find.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    /// <returns>The objects with a matching column, in listing order, at most the object cap.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="NotSupportedException">The provider's catalog has no column search; the UI checks <see cref="CatalogCapabilities.ColumnSearch"/> first.</exception>
    /// <exception cref="DbxException">The connection could not be opened, or the database failed while the search ran.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<CatalogColumnSearch> SearchColumnsAsync(ConnectionSpec spec, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return new CatalogColumnSearch([], false);
        }

        IObjectCatalog catalog = ObjectCatalogs.For(spec.ProviderInfo);
        await using OpenedConnection opened = await opener.OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        try
        {
            return await catalog.SearchColumnsAsync(opened.Connection, text, objectCap, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, "could not read the catalog: " + ex.Message), ex);
        }
    }

    private static string Message(ConnectionSpec spec, string detail) => $"connection '{spec.Name}': {detail}";
}
