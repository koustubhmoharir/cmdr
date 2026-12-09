namespace Dbx.Core.Catalog;

/// <summary>
/// The result of a column search: the objects with a matching column, in listing order, and whether there were more objects than the
/// cap allowed.
/// </summary>
/// <param name="Matches">The matching objects in listing order, at most the object cap of the search.</param>
/// <param name="Capped">True when more objects matched than the cap; the result then keeps the first ones in listing order.</param>
public sealed record CatalogColumnSearch(IReadOnlyList<CatalogColumnMatch> Matches, bool Capped)
{
    /// <summary>
    /// Orders the matched columns of each object as a result: objects in listing order, the first <paramref name="objectCap"/> of them.
    /// </summary>
    /// <param name="columnsByObject">The matching column names of each object, in ordinal order. An object with no column is left out.</param>
    /// <param name="objectCap">The most objects to keep.</param>
    internal static CatalogColumnSearch Of(IReadOnlyDictionary<CatalogObjectRef, List<string>> columnsByObject, int objectCap)
    {
        List<CatalogObjectRef> ordered = columnsByObject.Keys.OrderBy(obj => obj, CatalogOrder.Refs).ToList();
        List<CatalogColumnMatch> matches = ordered
            .Take(objectCap)
            .Select(obj => new CatalogColumnMatch(obj, columnsByObject[obj]))
            .ToList();
        return new CatalogColumnSearch(matches, ordered.Count > objectCap);
    }
}
