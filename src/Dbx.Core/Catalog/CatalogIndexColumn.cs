namespace Dbx.Core.Catalog;

/// <summary>One key column of an index.</summary>
/// <param name="Name">The column's name.</param>
/// <param name="Descending">True for a descending key, false for an ascending one; null when the catalog does not give the order.</param>
public sealed record CatalogIndexColumn(string Name, bool? Descending);
