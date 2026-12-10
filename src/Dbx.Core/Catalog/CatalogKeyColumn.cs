namespace Dbx.Core.Catalog;

/// <summary>
/// One column of a table's primary key, in the key's order.
/// </summary>
/// <param name="Name">The column's name, as the database spells it.</param>
/// <param name="Descending">True for a descending key column, false for an ascending one; null when the catalog does not give the direction.</param>
public sealed record CatalogKeyColumn(string Name, bool? Descending);
