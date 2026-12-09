namespace Dbx.Core.Catalog;

/// <summary>What a key or constraint of a table is.</summary>
public enum CatalogKeyKind
{
    /// <summary>The primary key.</summary>
    PrimaryKey,

    /// <summary>A unique constraint.</summary>
    Unique,

    /// <summary>A foreign key.</summary>
    ForeignKey,

    /// <summary>A check constraint.</summary>
    Check,

    /// <summary>Any other kind of constraint.</summary>
    Other,
}
