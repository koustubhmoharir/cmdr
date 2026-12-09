using Dbx.Core.Providers;

namespace Dbx.Core.Catalog;

/// <summary>Chooses the object catalog of a provider.</summary>
public static class ObjectCatalogs
{
    // One instance serves every connection: a catalog holds no state.
    private static readonly GenericCatalog Generic = new();

    /// <summary>
    /// The catalog for a provider. Every provider uses the generic catalog for now; a provider with a dedicated catalog is chosen here.
    /// </summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <returns>The catalog to read the connection with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.</exception>
    public static IObjectCatalog For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return Generic;
    }
}
