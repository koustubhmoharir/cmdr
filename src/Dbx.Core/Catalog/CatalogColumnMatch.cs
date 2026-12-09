namespace Dbx.Core.Catalog;

/// <summary>
/// A table or view with the columns that matched a column search: the columns whose name or metadata contains the searched text.
/// </summary>
/// <param name="Ref">The object's identity.</param>
/// <param name="Columns">The names of the matching columns, in ordinal order; never empty.</param>
public sealed record CatalogColumnMatch(CatalogObjectRef Ref, IReadOnlyList<string> Columns);
