namespace Dbx.Core.Catalog;

/// <summary>
/// The details of one table or view. A section that is null is not available from this provider; an empty section means the
/// object has none. The UI shows the two differently.
/// </summary>
/// <param name="Ref">The object the details belong to.</param>
/// <param name="Metadata">The object's metadata; empty when the catalog reads none.</param>
/// <param name="Columns">The columns in ordinal order; null when the catalog cannot list columns.</param>
/// <param name="Indexes">The indexes; null when the catalog cannot list indexes.</param>
/// <param name="Keys">The keys and constraints; null when the catalog cannot list them.</param>
/// <param name="Definition">The definition of a view; null when the catalog does not give it.</param>
public sealed record CatalogDetails(
    CatalogObjectRef Ref,
    IReadOnlyList<MetadataEntry> Metadata,
    IReadOnlyList<CatalogColumn>? Columns,
    IReadOnlyList<CatalogIndex>? Indexes,
    IReadOnlyList<CatalogKey>? Keys,
    string? Definition)
{
    /// <summary>Why the catalog cannot reproduce this table's structure, when known.</summary>
    public string? TableDdlUnavailable { get; init; }
}
