using Dbx.Core.Providers;

namespace Dbx.Core.Catalog;

/// <summary>Chooses the object catalog of a provider.</summary>
public static class ObjectCatalogs
{
    // One instance serves every connection: a catalog holds no state.
    private static readonly GenericCatalog Generic = new();
    private static readonly PostgresCatalog PostgreSql = new();

    /// <summary>
    /// The catalog for a provider: the PostgreSQL catalog for PostgreSQL, and the generic catalog for every other provider until
    /// SQL Server gets its own.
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

        return Generic;
    }
}
