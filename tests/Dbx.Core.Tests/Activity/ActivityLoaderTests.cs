using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Core.Tests.Connections;
using Microsoft.Data.SqlClient;

namespace Dbx.Core.Tests.Activity;

/// <summary>
/// The loader's rules that need no server: what each provider supports, and that an unsupported provider is refused before any
/// connection is opened. The connection strings point nowhere, so a test that opened one would fail.
/// </summary>
public sealed class ActivityLoaderTests
{
    private const string UnreachableConnectionString = "Host=unreachable.invalid;Database=none";

    private static readonly ProviderInfo Other = new("System.Data.Odbc", "ODBC", ["Pwd"], null, SqlClientFactory.Instance);

    [Fact]
    public void PostgreSQL_can_cancel_one_query_and_SQL_Server_cannot()
    {
        var loader = new ActivityLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        Assert.True(loader.Supports(Spec(KnownProviders.PostgreSql)));
        Assert.True(loader.CanCancelQuery(Spec(KnownProviders.PostgreSql)));
        Assert.True(loader.Supports(Spec(KnownProviders.SqlServer)));
        Assert.False(loader.CanCancelQuery(Spec(KnownProviders.SqlServer)));
    }

    [Fact]
    public async Task A_provider_with_no_activity_view_is_refused_before_a_connection_is_opened()
    {
        var loader = new ActivityLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));
        ConnectionSpec spec = Spec(Other);

        Assert.False(loader.Supports(spec));
        Assert.False(loader.CanCancelQuery(spec));
        await Assert.ThrowsAsync<NotSupportedException>(() => loader.LoadAsync(spec, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => loader.KillSessionAsync(spec, 5, CancellationToken.None));
        await Assert.ThrowsAsync<NotSupportedException>(() => loader.CancelQueryAsync(spec, 5, CancellationToken.None));
    }

    [Fact]
    public async Task Cancelling_one_query_on_SQL_Server_is_refused_before_a_connection_is_opened()
    {
        var loader = new ActivityLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));

        await Assert.ThrowsAsync<NotSupportedException>(() => loader.CancelQueryAsync(Spec(KnownProviders.SqlServer), 5, CancellationToken.None));
    }

    [Fact]
    public void A_null_argument_is_an_argument_error()
    {
        Assert.Throws<ArgumentNullException>(() => new ActivityLoader(null!));
        var loader = new ActivityLoader(new ConnectionOpener(ConnectionFixtures.Config(null)));
        Assert.Throws<ArgumentNullException>(() => loader.Supports(null!));
        Assert.Throws<ArgumentNullException>(() => loader.CanCancelQuery(null!));
    }

    private static ConnectionSpec Spec(ProviderInfo provider) =>
        new("unit", provider.InvariantName, provider, UnreachableConnectionString, [], []);
}
