namespace Dbx.Core.Catalog;

/// <summary>
/// A column of a table or view. Each nullable field is null when the catalog does not know it, which is not the same as "none".
/// </summary>
/// <param name="Ordinal">The column's position in the object, from 1.</param>
/// <param name="Name">The column's name, as the database spells it.</param>
/// <param name="DataType">The data type as display text, with its length or precision: <c>varchar(50)</c>, <c>nvarchar(max)</c>,
/// <c>character varying(50)</c>, <c>numeric(10,2)</c>, <c>int</c>, <c>text</c>.</param>
/// <param name="Nullable">Whether the column accepts null; null when unknown.</param>
/// <param name="Default">The default expression, as the database gives it; null when the column has none or the catalog does not give it.</param>
/// <param name="Generation">How the column's value is generated (identity, computed, generated); null when unknown or none.</param>
/// <param name="Collation">The collation of a text column; null when the catalog does not give it.</param>
/// <param name="Metadata">The column's metadata; empty when the catalog reads none.</param>
public sealed record CatalogColumn(
    int Ordinal,
    string Name,
    string DataType,
    bool? Nullable,
    string? Default,
    string? Generation,
    string? Collation,
    IReadOnlyList<MetadataEntry> Metadata)
{
    /// <summary>Native sequence name and creation options for a PostgreSQL serial or identity column.</summary>
    public (string NameSql, string OptionsSql)? OwnedSequence { get; init; }

    /// <summary>Schema-qualified PostgreSQL collation, quoted by the server.</summary>
    public string? CollationSql { get; init; }

    /// <summary>Whether the PostgreSQL generated expression is virtual.</summary>
    public bool Virtual { get; init; }

    /// <summary>A user-named SQL Server default constraint.</summary>
    public string? DefaultConstraint { get; init; }
}
