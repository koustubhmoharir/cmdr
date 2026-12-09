using Dbx.Core;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;

namespace Dbx.Core.Tests.Catalog;

/// <summary>
/// The catalog loader without a database: an empty object list opens nothing, a server that refuses the connection gives a
/// <see cref="DbxException"/> naming the connection, cancellation is cancellation, and the capabilities need no connection.
/// </summary>
public sealed class CatalogLoaderTests
{
    private static readonly ConnectionSpec Unreachable = ConnectionFixtures.Spec(
        "pg",
        KnownProviders.PostgreSql,
        "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");

    [Fact]
    public void Capabilities_come_from_the_provider_catalog_and_open_no_connection()
    {
        var loader = new CatalogLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        Assert.Equal(
            CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch,
            loader.CapabilitiesOf(Unreachable));
    }

    [Fact]
    public async Task Loading_no_objects_opens_nothing_and_gives_an_empty_result()
    {
        var loader = new CatalogLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        IReadOnlyDictionary<CatalogObjectRef, CatalogDetails> details = await loader.LoadDetailsAsync(Unreachable, [], CancellationToken.None);

        Assert.Empty(details);
    }

    [Fact]
    public async Task A_refused_connection_is_a_DbxException_naming_the_connection()
    {
        var loader = new CatalogLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        var listed = await Assert.ThrowsAsync<DbxException>(() => loader.ListObjectsAsync(Unreachable, CancellationToken.None));
        var detailed = await Assert.ThrowsAsync<DbxException>(() =>
            loader.LoadDetailsAsync(Unreachable, [new CatalogObjectRef("public", "users")], CancellationToken.None));

        Assert.StartsWith("connection 'pg': ", listed.Message, StringComparison.Ordinal);
        Assert.StartsWith("connection 'pg': ", detailed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Username=none", listed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Username=none", detailed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_token_gives_OperationCanceledException_for_both_loads()
    {
        var loader = new CatalogLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));
        var cancelled = new CancellationToken(true);

        await Assert.ThrowsAsync<OperationCanceledException>(() => loader.ListObjectsAsync(Unreachable, cancelled));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            loader.LoadDetailsAsync(Unreachable, [new CatalogObjectRef("public", "users")], cancelled));
    }

    [Fact]
    public void A_negative_object_cap_is_refused()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));

        Assert.Throws<ArgumentOutOfRangeException>(() => new CatalogLoader(opener, -1));
    }
}
