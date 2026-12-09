namespace Dbx.Core.Catalog;

/// <summary>
/// A table or view as a listing shows it: its identity, its kind, its metadata and the row estimate the catalog gives, if any.
/// </summary>
/// <param name="Ref">The object's identity.</param>
/// <param name="Kind">What the object is.</param>
/// <param name="Metadata">The object's metadata; empty when the catalog reads none.</param>
/// <param name="RowEstimate">The estimated number of rows; null when the catalog gives no estimate.</param>
public sealed record CatalogObject(
    CatalogObjectRef Ref,
    CatalogObjectKind Kind,
    IReadOnlyList<MetadataEntry> Metadata,
    long? RowEstimate);
