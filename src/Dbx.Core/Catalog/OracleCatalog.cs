using System.Data.Common;
using System.Globalization;

namespace Dbx.Core.Catalog;

/// <summary>Reads Oracle objects from accessible dictionary views.</summary>
public sealed class OracleCatalog : IObjectCatalog
{
    /// <inheritdoc/>
    public CatalogCapabilities Capabilities => CatalogCapabilities.None;

    /// <inheritdoc/>
    public async Task<CatalogListing> ListObjectsAsync(DbConnection connection, int objectCap, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        var found = new List<CatalogObject>();
        var query = new CatalogQuery(ListSql, [("cap", objectCap + 1L)],
            (reader, cancellation) => ReadListingAsync(reader, found, cancellation));
        await CatalogBatch.RunAsync(connection, [query], token).ConfigureAwait(false);
        var ordered = found.OrderBy(item => item.Ref, CatalogOrder.Refs).ToList();
        return new CatalogListing(ordered.Take(objectCap).ToList(), ordered.Count > objectCap);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        DbConnection connection, IReadOnlyList<CatalogObjectRef> objects, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(objects);
        var result = new Dictionary<CatalogObjectRef, CatalogDetails>();
        foreach (var reference in objects.Where(item => item.Schema is not null).Distinct())
        {
            var columns = new List<CatalogColumn>();
            var indexes = new List<CatalogIndex>();
            var keys = new List<CatalogKey>();
            (string, object?)[] parameters = [("p_owner", reference.Schema), ("p_name", reference.Name)];
            CatalogQuery[] queries =
            [
                new(ColumnsSql, parameters, (reader, cancellation) => ReadColumnsAsync(reader, columns, cancellation)),
                new(IndexesSql, parameters, (reader, cancellation) => ReadIndexesAsync(reader, indexes, cancellation)),
                new(KeysSql, parameters, (reader, cancellation) => ReadKeysAsync(reader, keys, cancellation)),
            ];
            await CatalogBatch.RunAsync(connection, queries, token).ConfigureAwait(false);
            if (columns.Count > 0)
            {
                result[reference] = new CatalogDetails(reference, [], columns, indexes, keys, null);
            }
        }

        return result;
    }

    /// <inheritdoc/>
    public Task<CatalogColumnSearch> SearchColumnsAsync(DbConnection connection, string text, int objectCap, CancellationToken token)
        => throw new NotSupportedException();

    private const string ListSql = """
        select owner, object_name, object_type from (
          select o.owner, o.object_name, o.object_type
          from all_objects o join all_users u on u.username = o.owner
          where o.object_type in ('TABLE', 'VIEW') and o.secondary = 'N'
            and (u.oracle_maintained = 'N' or o.owner = sys_context('USERENV', 'CURRENT_SCHEMA'))
          order by upper(o.owner), o.owner, upper(o.object_name), o.object_name
        ) where rownum <= :cap
        """;

    private const string ColumnsSql = """
        select column_id, column_name, data_type, nullable, char_length, char_used,
               data_length, data_precision, data_scale, identity_column, virtual_column
        from all_tab_cols
        where owner = :p_owner and table_name = :p_name and hidden_column = 'NO'
        order by column_id
        """;

    private const string IndexesSql = """
        select i.index_name, i.index_type, i.uniqueness, i.status, c.column_name, c.descend,
               case when exists (
                   select 1 from all_constraints k
                   where k.owner = i.table_owner and k.table_name = i.table_name
                     and k.index_owner = i.owner and k.index_name = i.index_name and k.constraint_type = 'P'
               ) then 'Y' else 'N' end
        from all_indexes i join all_ind_columns c on c.index_owner = i.owner and c.index_name = i.index_name
        where i.table_owner = :p_owner and i.table_name = :p_name
        order by i.index_name, c.column_position
        """;

    private const string KeysSql = """
        select k.constraint_name, k.constraint_type, c.column_name from all_constraints k
        join all_cons_columns c on c.owner = k.owner and c.constraint_name = k.constraint_name
        where k.owner = :p_owner and k.table_name = :p_name and k.constraint_type in ('P','U')
        order by k.constraint_type, k.constraint_name, c.position
        """;

    private static async Task ReadListingAsync(DbDataReader reader, List<CatalogObject> found, CancellationToken token)
    {
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            var reference = new CatalogObjectRef(reader.GetString(0), reader.GetString(1));
            var kind = reader.GetString(2) == "TABLE" ? CatalogObjectKind.Table : CatalogObjectKind.View;
            found.Add(new CatalogObject(reference, kind, [], null));
        }
    }

    private static async Task ReadColumnsAsync(DbDataReader reader, List<CatalogColumn> columns, CancellationToken token)
    {
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            string type = reader.GetString(2);
            if (type is "VARCHAR2" or "CHAR" or "NVARCHAR2" or "NCHAR")
            {
                int length = Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture);
                string semantics = !reader.IsDBNull(5) && reader.GetString(5) == "C" ? " CHAR" : " BYTE";
                if (type is "NVARCHAR2" or "NCHAR")
                {
                    semantics = string.Empty;
                }
                else if (semantics == " BYTE")
                {
                    length = Convert.ToInt32(reader.GetValue(6), CultureInfo.InvariantCulture);
                }

                type += "(" + length.ToString(CultureInfo.InvariantCulture) + semantics + ")";
            }
            else if (type == "NUMBER" && !reader.IsDBNull(7))
            {
                string precision = Convert.ToString(reader.GetValue(7), CultureInfo.InvariantCulture)!;
                string scale = reader.IsDBNull(8) ? "0" : Convert.ToString(reader.GetValue(8), CultureInfo.InvariantCulture)!;
                type += "(" + precision + "," + scale + ")";
            }
            else if (type == "NUMBER" && !reader.IsDBNull(8))
            {
                type += "(*," + Convert.ToString(reader.GetValue(8), CultureInfo.InvariantCulture) + ")";
            }

            string? generation = reader.GetString(9) == "YES" ? "identity" :
                reader.GetString(10) == "YES" ? "virtual" : null;
            int position = Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture);
            columns.Add(new CatalogColumn(position, reader.GetString(1), type, reader.GetString(3) == "Y", null, generation, null, []));
        }
    }

    private static async Task ReadIndexesAsync(DbDataReader reader, List<CatalogIndex> indexes, CancellationToken token)
    {
        var groups = new Dictionary<string, (string Kind, bool Unique, bool Disabled, bool Primary, List<CatalogIndexColumn> Columns)>();
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            string name = reader.GetString(0);
            if (!groups.TryGetValue(name, out var index))
            {
                index = (reader.GetString(1), reader.GetString(2) == "UNIQUE", reader.GetString(3) == "UNUSABLE", reader.GetString(6) == "Y", []);
                groups.Add(name, index);
            }

            index.Columns.Add(new CatalogIndexColumn(reader.GetString(4), reader.GetString(5) == "DESC"));
        }

        foreach (var (name, index) in groups)
        {
            indexes.Add(new CatalogIndex(name, index.Kind, index.Unique, index.Primary, index.Columns, [], null, index.Disabled));
        }
    }

    private static async Task ReadKeysAsync(DbDataReader reader, List<CatalogKey> keys, CancellationToken token)
    {
        var groups = new Dictionary<string, (CatalogKeyKind Kind, List<string> Columns)>();
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            string name = reader.GetString(0);
            if (!groups.TryGetValue(name, out var key))
            {
                key = (reader.GetString(1) == "P" ? CatalogKeyKind.PrimaryKey : CatalogKeyKind.Unique, []);
                groups.Add(name, key);
            }

            key.Columns.Add(reader.GetString(2));
        }

        foreach (var (name, key) in groups)
        {
            keys.Add(new CatalogKey(name, key.Kind, key.Columns, null, [], null, null, null, false));
        }
    }
}
