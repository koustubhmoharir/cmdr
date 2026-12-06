using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Schema;
using Dbx.Core.Tests.Connections;
using Npgsql;

namespace Dbx.Core.Tests.Schema;

/// <summary>
/// The schema loader without a database: a provider without a dialect opens nothing, an empty object list opens nothing, a server
/// that refuses the connection gives a <see cref="DbxException"/> naming the connection, and cancellation is cancellation.
/// </summary>
public sealed class SchemaLoaderTests
{
    private static readonly ProviderInfo NoDialect = new("Fake.Provider", "Fake", [], null, NpgsqlFactory.Instance);

    [Fact]
    public async Task A_provider_without_a_dialect_lists_nothing_and_opens_nothing()
    {
        // The connection string points nowhere: opening it would fail, so an empty result proves nothing was opened.
        var spec = ConnectionFixtures.Spec("fake", NoDialect, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        var loader = new SchemaLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        DbSchema schema = await loader.LoadObjectsAsync(spec, CancellationToken.None);

        Assert.Same(DbSchema.Empty, schema);
    }

    [Fact]
    public async Task A_provider_without_a_dialect_loads_no_columns_and_opens_nothing()
    {
        var spec = ConnectionFixtures.Spec("fake", NoDialect, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        var loader = new SchemaLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));
        var objects = new[] { new SchemaObject("public", "users", SchemaObjectKind.Table) };

        var columns = await loader.LoadColumnsAsync(spec, objects, CancellationToken.None);

        Assert.Empty(columns);
    }

    [Fact]
    public async Task Loading_no_objects_opens_nothing()
    {
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        var loader = new SchemaLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        var columns = await loader.LoadColumnsAsync(spec, [], CancellationToken.None);

        Assert.Empty(columns);
    }

    [Fact]
    public async Task A_refused_connection_is_a_DbxException_naming_the_connection()
    {
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        var loader = new SchemaLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        var ex = await Assert.ThrowsAsync<DbxException>(() => loader.LoadObjectsAsync(spec, CancellationToken.None));

        Assert.StartsWith("connection 'pg': ", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Username=none", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cancelled_token_gives_OperationCanceledException_for_both_loads()
    {
        var spec = ConnectionFixtures.Spec("pg", KnownProviders.PostgreSql, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2");
        var loader = new SchemaLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));
        var cancelled = new CancellationToken(true);
        var objects = new[] { new SchemaObject("public", "users", SchemaObjectKind.Table) };

        await Assert.ThrowsAsync<OperationCanceledException>(() => loader.LoadObjectsAsync(spec, cancelled));
        await Assert.ThrowsAsync<OperationCanceledException>(() => loader.LoadColumnsAsync(spec, objects, cancelled));
    }

    [Fact]
    public void A_negative_object_cap_is_refused()
    {
        var opener = new ConnectionOpener(ConnectionFixtures.Config(null));

        Assert.Throws<ArgumentOutOfRangeException>(() => new SchemaLoader(opener, -1));
    }
}
