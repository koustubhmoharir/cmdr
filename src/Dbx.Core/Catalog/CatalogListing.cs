namespace Dbx.Core.Catalog;

/// <summary>
/// The objects of a database as one listing. The objects are in order by schema and then by name: ordinal ignoring case, then
/// ordinal. A null schema sorts first.
/// </summary>
/// <param name="Objects">The objects, in that order. At most the object cap of the catalog's load.</param>
/// <param name="Capped">True when the database has more objects than the cap; the listing then keeps the first ones in that order.</param>
public sealed record CatalogListing(IReadOnlyList<CatalogObject> Objects, bool Capped);
