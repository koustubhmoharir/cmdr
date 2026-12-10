using Dbx.Core.Providers;

namespace Dbx.Core.Activity;

/// <summary>Chooses the activity monitor of a provider. A provider with none has no activity view.</summary>
public static class ActivityMonitors
{
    // One instance serves every connection: a monitor holds no state.
    private static readonly IActivityMonitor PostgreSql = new PostgresActivity();
    private static readonly IActivityMonitor SqlServer = new SqlServerActivity();

    /// <summary>
    /// The monitor for a provider: PostgreSQL for <c>Npgsql</c>, SQL Server for <c>Microsoft.Data.SqlClient</c>, and null for every other provider.
    /// </summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <returns>The monitor, or null when the provider has no activity view.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
    internal static IActivityMonitor? For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (string.Equals(provider.InvariantName, KnownProviders.PostgreSql.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return PostgreSql;
        }

        if (string.Equals(provider.InvariantName, KnownProviders.SqlServer.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return SqlServer;
        }

        return null;
    }

    /// <summary>True when the provider has an activity view.</summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
    public static bool Supports(ProviderInfo provider) => For(provider) is not null;
}
