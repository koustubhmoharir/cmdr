namespace Dbx.Core.Catalog;

/// <summary>
/// The primary key of a table, from its details. The first primary index gives the key columns with their directions; without one, the
/// outgoing primary key gives the columns in order, with no direction.
/// </summary>
public static class CatalogPrimaryKey
{
    /// <summary>
    /// The columns of the primary key, in key order. The names are matched exactly as the catalog gives them.
    /// </summary>
    /// <param name="details">The details of the table.</param>
    /// <returns>The key columns; empty when the table has no primary key or the catalog does not give one.</returns>
    public static IReadOnlyList<CatalogKeyColumn> Columns(CatalogDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        CatalogIndex? primary = details.Indexes?.FirstOrDefault(index => index.Primary == true);
        if (primary is not null)
        {
            return primary.Columns.Select(column => new CatalogKeyColumn(column.Name, column.Descending)).ToList();
        }

        CatalogKey? primaryKey = details.Keys?.FirstOrDefault(found => !found.Incoming && found.Kind == CatalogKeyKind.PrimaryKey);
        if (primaryKey is not null)
        {
            return primaryKey.Columns.Select(name => new CatalogKeyColumn(name, null)).ToList();
        }

        return [];
    }
}
