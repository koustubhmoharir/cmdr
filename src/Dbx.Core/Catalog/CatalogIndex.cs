namespace Dbx.Core.Catalog;

/// <summary>
/// An index of a table. A field the catalog does not give is null (or empty for a list); null is not "no".
/// </summary>
/// <param name="Name">The index's name.</param>
/// <param name="Kind">The index's kind as the catalog names it (for example <c>CLUSTERED</c>); null when unknown.</param>
/// <param name="Unique">Whether the index is unique; null when unknown.</param>
/// <param name="Primary">Whether the index backs the primary key; null when unknown.</param>
/// <param name="Columns">The key columns, in key order.</param>
/// <param name="Includes">The included (non-key) columns; empty when the catalog gives none.</param>
/// <param name="Filter">The filter predicate of a partial index; null when there is none or the catalog does not give it.</param>
/// <param name="Disabled">Whether the index is disabled; null when unknown.</param>
public sealed record CatalogIndex(
    string Name,
    string? Kind,
    bool? Unique,
    bool? Primary,
    IReadOnlyList<CatalogIndexColumn> Columns,
    IReadOnlyList<string> Includes,
    string? Filter,
    bool? Disabled)
{
    /// <summary>The native CREATE INDEX statement, when available.</summary>
    public string? CreateSql { get; init; }

    /// <summary>Whether a primary, unique, or exclusion constraint owns this index.</summary>
    public bool ConstraintBacked { get; init; }
}
