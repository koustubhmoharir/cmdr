using Dbx.Core;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// One listing load of the fake catalog: the spec and token it was given, and a gate that the test completes with <see cref="Complete"/> or
/// <see cref="Fail"/>. The gate does not follow the token: a load that the view cancelled still completes when the test says so, and the view must
/// drop that late result.
/// </summary>
internal sealed class FakeListingLoad
{
    /// <summary>Creates the record of a load.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="token">The token of the load.</param>
    public FakeListingLoad(ConnectionSpec spec, CancellationToken token)
    {
        Spec = spec;
        Token = token;
        Gate = new TaskCompletionSource<CatalogListing>();
    }

    /// <summary>The connection the load was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The token the view cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the load's task.</summary>
    public TaskCompletionSource<CatalogListing> Gate { get; }

    /// <summary>Completes the load with the listing.</summary>
    /// <param name="listing">The listing.</param>
    public void Complete(CatalogListing listing) => Gate.TrySetResult(listing);

    /// <summary>Fails the load with a <see cref="DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new DbxException(message));

    /// <summary>Fails the load with any exception.</summary>
    /// <param name="error">The exception.</param>
    public void Fail(Exception error) => Gate.TrySetException(error);
}

/// <summary>
/// One details load of the fake catalog: the objects asked for, the token, and a gate that the test completes with <see cref="Complete"/> or
/// <see cref="Fail"/>.
/// </summary>
internal sealed class FakeDetailsLoad
{
    /// <summary>Creates the record of a load.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="objects">The objects asked for, in the order given.</param>
    /// <param name="token">The token of the load.</param>
    public FakeDetailsLoad(ConnectionSpec spec, IReadOnlyList<CatalogObjectRef> objects, CancellationToken token)
    {
        Spec = spec;
        Objects = objects;
        Token = token;
        Gate = new TaskCompletionSource<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>>();
    }

    /// <summary>The connection the load was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The objects the load was asked for.</summary>
    public IReadOnlyList<CatalogObjectRef> Objects { get; }

    /// <summary>The token the view cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the load's task.</summary>
    public TaskCompletionSource<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> Gate { get; }

    /// <summary>Completes the load with the details that were read: each object asked for that is not among them is absent.</summary>
    /// <param name="details">The details, one for each object that exists.</param>
    public void Complete(params CatalogDetails[] details) => Gate.TrySetResult(details.ToDictionary(item => item.Ref));

    /// <summary>Fails the load with a <see cref="DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new DbxException(message));
}

/// <summary>
/// One column search of the fake catalog: the text asked for and the token, and a gate that the test completes with <see cref="Complete"/> or
/// <see cref="Fail"/>. The gate does not follow the token, as the listing's does not.
/// </summary>
internal sealed class FakeSearchLoad
{
    /// <summary>Creates the record of a search.</summary>
    /// <param name="spec">The connection asked for.</param>
    /// <param name="text">The text asked for.</param>
    /// <param name="token">The token of the search.</param>
    public FakeSearchLoad(ConnectionSpec spec, string text, CancellationToken token)
    {
        Spec = spec;
        Text = text;
        Token = token;
        Gate = new TaskCompletionSource<CatalogColumnSearch>();
    }

    /// <summary>The connection the search was asked for.</summary>
    public ConnectionSpec Spec { get; }

    /// <summary>The text the search was asked for.</summary>
    public string Text { get; }

    /// <summary>The token the view cancelled or did not cancel.</summary>
    public CancellationToken Token { get; }

    /// <summary>The gate of the search's task.</summary>
    public TaskCompletionSource<CatalogColumnSearch> Gate { get; }

    /// <summary>Completes the search with the matches.</summary>
    /// <param name="matches">The matching objects, in listing order.</param>
    /// <param name="capped">Whether more objects matched than the cap.</param>
    public void Complete(IReadOnlyList<CatalogColumnMatch> matches, bool capped = false) => Gate.TrySetResult(new CatalogColumnSearch(matches, capped));

    /// <summary>Fails the search with a <see cref="DbxException"/> of the message.</summary>
    /// <param name="message">The message.</param>
    public void Fail(string message) => Gate.TrySetException(new DbxException(message));

    /// <summary>Fails the search with any exception.</summary>
    /// <param name="error">The exception.</param>
    public void Fail(Exception error) => Gate.TrySetException(error);
}

/// <summary>
/// A catalog loader whose loads end when the test says so. Each load is recorded, in order, with its spec, its objects and its token. A load
/// that the test does not complete stays pending.
/// </summary>
internal sealed class FakeCatalogLoader : ICatalogLoader
{
    /// <summary>The listing loads asked of this loader, in order.</summary>
    public List<FakeListingLoad> Listings { get; } = [];

    /// <summary>The details loads asked of this loader, in order.</summary>
    public List<FakeDetailsLoad> Details { get; } = [];

    /// <summary>The column searches asked of this loader, in order.</summary>
    public List<FakeSearchLoad> Searches { get; } = [];

    /// <summary>What the fake catalog gives beyond names, columns, indexes and keys.</summary>
    public CatalogCapabilities Capabilities { get; set; } = CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch;

    /// <inheritdoc/>
    public CatalogCapabilities CapabilitiesOf(ConnectionSpec spec) => Capabilities;

    /// <inheritdoc/>
    public Task<CatalogListing> ListObjectsAsync(ConnectionSpec spec, CancellationToken token)
    {
        var load = new FakeListingLoad(spec, token);
        Listings.Add(load);
        return load.Gate.Task;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        ConnectionSpec spec,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken token)
    {
        var load = new FakeDetailsLoad(spec, objects.ToList(), token);
        Details.Add(load);
        return load.Gate.Task;
    }

    /// <inheritdoc/>
    public Task<CatalogColumnSearch> SearchColumnsAsync(ConnectionSpec spec, string text, CancellationToken token)
    {
        var load = new FakeSearchLoad(spec, text, token);
        Searches.Add(load);
        return load.Gate.Task;
    }
}

/// <summary>Builders of the catalog records the tests use.</summary>
internal static class CatalogFixtures
{
    /// <summary>A table of the schema, with its row estimate.</summary>
    public static CatalogObject Table(string schema, string name, long? rows = null) =>
        new(new CatalogObjectRef(schema, name), CatalogObjectKind.Table, [], rows);

    /// <summary>A view of the schema.</summary>
    public static CatalogObject View(string schema, string name) =>
        new(new CatalogObjectRef(schema, name), CatalogObjectKind.View, [], null);

    /// <summary>A listing of the objects, not capped.</summary>
    public static CatalogListing Listing(params CatalogObject[] objects) => new(objects, false);

    /// <summary>The reference of an object.</summary>
    public static CatalogObjectRef Ref(string schema, string name) => new(schema, name);

    /// <summary>An object with a matching column, and the matching columns in ordinal order.</summary>
    public static CatalogColumnMatch Match(string schema, string name, params string[] columns) => new(new CatalogObjectRef(schema, name), columns);

    /// <summary>A column: its ordinal, name, type and nullability.</summary>
    public static CatalogColumn Column(int ordinal, string name, string type, bool? nullable, string? defaultText = null) =>
        new(ordinal, name, type, nullable, defaultText, null, null, []);

    /// <summary>The details of a table with the columns, and no indexes or keys.</summary>
    public static CatalogDetails Details(CatalogObjectRef obj, params CatalogColumn[] columns) => new(obj, [], columns, [], [], null);
}
