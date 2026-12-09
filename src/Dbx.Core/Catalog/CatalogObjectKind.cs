namespace Dbx.Core.Catalog;

/// <summary>What a catalog object is. The generic catalog reports only <see cref="Table"/> and <see cref="View"/>.</summary>
public enum CatalogObjectKind
{
    /// <summary>A base table.</summary>
    Table,

    /// <summary>A view.</summary>
    View,

    /// <summary>A materialized view (PostgreSQL).</summary>
    MaterializedView,

    /// <summary>A foreign table (PostgreSQL).</summary>
    ForeignTable,

    /// <summary>A partitioned table (PostgreSQL).</summary>
    PartitionedTable,
}
