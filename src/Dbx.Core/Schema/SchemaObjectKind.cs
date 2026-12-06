namespace Dbx.Core.Schema;

/// <summary>What a schema object is. A materialized view is a <see cref="View"/>; a foreign table is a <see cref="Table"/>.</summary>
public enum SchemaObjectKind
{
    /// <summary>A table (on PostgreSQL also a partitioned or foreign table).</summary>
    Table,

    /// <summary>A view (on PostgreSQL also a materialized view).</summary>
    View,
}
