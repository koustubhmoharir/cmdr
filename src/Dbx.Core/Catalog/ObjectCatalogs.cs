using Dbx.Core.Providers;

namespace Dbx.Core.Catalog;

/// <summary>Chooses the object catalog of a provider.</summary>
public static class ObjectCatalogs
{
    // One instance serves every connection: a catalog holds no state.
    private static readonly GenericCatalog Generic = new();
    private static readonly PostgresCatalog PostgreSql = new();
    private static readonly SqlServerCatalog SqlServer = new();

    /// <summary>
    /// The catalog for a provider: the PostgreSQL catalog for PostgreSQL, the SQL Server catalog for SQL Server, and the generic catalog for
    /// every other provider.
    /// </summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <returns>The catalog to read the connection with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
    public static IObjectCatalog For(ProviderInfo provider)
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

        return Generic;
    }
}
