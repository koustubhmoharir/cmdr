using System.Data;
using System.Data.Common;
using System.Globalization;

namespace Dbx.Core.Catalog;

/// <summary>
/// The catalog of any ADO.NET provider, read through <see cref="DbConnection.GetSchemaAsync(CancellationToken)"/>. It uses only the
/// collections the provider lists in its collection list, and finds each field by the spellings the providers use.
/// </summary>
/// <remarks>
/// What the generic catalog cannot give, it leaves out: no metadata, row estimates, view definitions or column search; no identity,
/// computed or generated flags (a computed column looks like a plain one); no collations on providers whose column collection has
/// none; no unique or primary flags, sort orders, filters or included columns on indexes that the provider does not list them for.
/// A section the provider does not list is null in the details. Listing and details use the provider's restriction numbers when it
/// has them, and filter the rows in memory otherwise.
/// Listing: base tables from <c>Tables</c> (types <c>BASE TABLE</c> and <c>TABLE</c>), views from <c>Views</c> and the
/// <c>VIEW</c> rows of <c>Tables</c>. System schemas are skipped.
/// </remarks>
public sealed class GenericCatalog : IObjectCatalog
{
    /// <inheritdoc/>
    public CatalogCapabilities Capabilities => CatalogCapabilities.None;

    /// <inheritdoc/>
    /// <remarks>Reads <c>Tables</c> and <c>Views</c> whole, then sorts and caps the objects in memory.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="objectCap"/> is negative.</exception>
    public async Task<CatalogListing> ListObjectsAsync(DbConnection connection, int objectCap, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        GenericSchemaReader reader = await GenericSchemaReader.OpenAsync(connection, token).ConfigureAwait(false);
        var found = new Dictionary<CatalogObjectRef, CatalogObject>();

        DataTable? tables = await reader.ReadAsync("Tables", [], token).ConfigureAwait(false);
        if (tables is not null)
        {
            DataColumn? schema = DataRowFields.Find(tables, "TABLE_SCHEMA", "TABLE_SCHEM", "TABLE_OWNER", "OWNER", "SCHEMA_NAME");
            DataColumn? name = DataRowFields.Find(tables, "TABLE_NAME");
            DataColumn? type = DataRowFields.Find(tables, "TABLE_TYPE");
            foreach (DataRow row in tables.Rows)
            {
                // A provider without a type field lists only tables in Tables.
                CatalogObjectKind? kind = type is null ? CatalogObjectKind.Table : TableKind(DataRowFields.Text(row, type));
                if (kind is not null)
                {
                    AddObject(found, DataRowFields.Text(row, schema), DataRowFields.Text(row, name), kind.Value);
                }
            }
        }

        DataTable? views = await reader.ReadAsync("Views", [], token).ConfigureAwait(false);
        if (views is not null)
        {
            DataColumn? schema = DataRowFields.Find(views, "TABLE_SCHEMA", "TABLE_SCHEM", "TABLE_OWNER", "OWNER", "SCHEMA_NAME");
            DataColumn? name = DataRowFields.Find(views, "TABLE_NAME");
            foreach (DataRow row in views.Rows)
            {
                AddObject(found, DataRowFields.Text(row, schema), DataRowFields.Text(row, name), CatalogObjectKind.View);
            }
        }

        List<CatalogObject> ordered = found.Values
            .OrderBy(obj => obj.Ref, Comparer<CatalogObjectRef>.Create(CompareRefs))
            .ToList();
        return new CatalogListing(ordered.Take(objectCap).ToList(), ordered.Count > objectCap);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each object is read on its own: its rows in <c>Tables</c>, <c>Views</c> and <c>Columns</c> decide whether it exists; its
    /// indexes come from <c>Indexes</c> and <c>IndexColumns</c>; its keys from <c>ForeignKeys</c> and any listed <c>Constraints</c>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="objects"/> is null.</exception>
    public async Task<IReadOnlyDictionary<CatalogObjectRef, CatalogDetails>> LoadDetailsAsync(
        DbConnection connection,
        IReadOnlyList<CatalogObjectRef> objects,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(objects);
        var result = new Dictionary<CatalogObjectRef, CatalogDetails>();
        List<CatalogObjectRef> wanted = objects.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return result;
        }

        GenericSchemaReader reader = await GenericSchemaReader.OpenAsync(connection, token).ConfigureAwait(false);
        foreach (CatalogObjectRef obj in wanted)
        {
            CatalogDetails? details = await DetailsOfAsync(reader, obj, token).ConfigureAwait(false);
            if (details is not null)
            {
                result[obj] = details;
            }
        }

        return result;
    }

    // Null when the database has no row for the object in Tables, Views or Columns: the object is not in the database.
    private static async Task<CatalogDetails?> DetailsOfAsync(GenericSchemaReader reader, CatalogObjectRef obj, CancellationToken token)
    {
        DataTable? tables = await reader.ReadForObjectAsync("Tables", obj, token).ConfigureAwait(false);
        DataTable? views = await reader.ReadForObjectAsync("Views", obj, token).ConfigureAwait(false);
        DataTable? columnTable = await reader.ReadForObjectAsync("Columns", obj, token).ConfigureAwait(false);
        bool exists = RowsOf(tables, obj).Count > 0 || RowsOf(views, obj).Count > 0 || RowsOf(columnTable, obj).Count > 0;
        if (!exists)
        {
            return null;
        }

        IReadOnlyList<CatalogColumn>? columns = columnTable is null ? null : ColumnsOf(columnTable, obj);
        IReadOnlyList<CatalogIndex>? indexes = null;
        DataTable? indexTable = await reader.ReadForObjectAsync("Indexes", obj, token).ConfigureAwait(false);
        if (indexTable is not null)
        {
            // The index columns are read only when the object has an index; without one there is nothing to look them up for.
            DataTable? indexColumnTable = DataRowFields.ForObject(indexTable, obj).Count == 0
                ? null
                : await reader.ReadForObjectAsync("IndexColumns", obj, token).ConfigureAwait(false);
            indexes = IndexesOf(indexTable, indexColumnTable, obj);
        }

        IReadOnlyList<CatalogKey>? keys = null;
        DataTable? foreignKeys = await reader.ReadForObjectAsync("ForeignKeys", obj, token).ConfigureAwait(false);
        DataTable? constraints = await reader.ReadForObjectAsync("Constraints", obj, token).ConfigureAwait(false);
        if (foreignKeys is not null || constraints is not null)
        {
            keys = KeysOf(foreignKeys, constraints, obj);
        }

        return new CatalogDetails(obj, [], columns, indexes, keys, null);
    }

    private static void AddObject(Dictionary<CatalogObjectRef, CatalogObject> found, string? schema, string? name, CatalogObjectKind kind)
    {
        if (string.IsNullOrEmpty(name) || IsSystemSchema(schema))
        {
            return;
        }

        // The first kind found wins: a view listed both in Tables and in Views is one object.
        var reference = new CatalogObjectRef(schema, name);
        found.TryAdd(reference, new CatalogObject(reference, kind, [], null));
    }

    private static CatalogObjectKind? TableKind(string? type)
    {
        if (type is null)
        {
            return null;
        }

        if (type.Equals("BASE TABLE", StringComparison.OrdinalIgnoreCase) || type.Equals("TABLE", StringComparison.OrdinalIgnoreCase))
        {
            return CatalogObjectKind.Table;
        }

        return type.Equals("VIEW", StringComparison.OrdinalIgnoreCase) ? CatalogObjectKind.View : null;
    }

    private static bool IsSystemSchema(string? schema) =>
        schema is not null
        && (schema.Equals("information_schema", StringComparison.OrdinalIgnoreCase)
            || schema.Equals("pg_catalog", StringComparison.OrdinalIgnoreCase)
            || schema.Equals("sys", StringComparison.OrdinalIgnoreCase)
            || schema.StartsWith("pg_toast", StringComparison.OrdinalIgnoreCase)
            || schema.StartsWith("pg_temp_", StringComparison.OrdinalIgnoreCase));

    // Ordinal ignoring case, then ordinal; a null schema sorts first.
    private static int CompareRefs(CatalogObjectRef left, CatalogObjectRef right)
    {
        int bySchema = CompareText(left.Schema, right.Schema);
        return bySchema != 0 ? bySchema : CompareText(left.Name, right.Name);
    }

    private static int CompareText(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : -1) : 1;
        }

        int ignoringCase = string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        return ignoringCase != 0 ? ignoringCase : string.CompareOrdinal(left, right);
    }

    private static List<DataRow> RowsOf(DataTable? table, CatalogObjectRef obj) =>
        table is null ? [] : DataRowFields.ForObject(table, obj);

    // Rows in ordinal order when the table has an ordinal; a row without one, or a table without the field, keeps its order.
    private static IEnumerable<DataRow> InOrder(DataTable table, CatalogObjectRef obj, DataColumn? ordinal) =>
        DataRowFields.ForObject(table, obj).OrderBy(row => DataRowFields.Integer(row, ordinal) ?? long.MaxValue);

    private static IReadOnlyList<CatalogColumn> ColumnsOf(DataTable table, CatalogObjectRef obj)
    {
        DataColumn? name = DataRowFields.Find(table, "COLUMN_NAME");
        DataColumn? ordinal = DataRowFields.Find(table, "ORDINAL_POSITION");
        DataColumn? nullable = DataRowFields.Find(table, "IS_NULLABLE", "NULLABLE");
        DataColumn? defaultValue = DataRowFields.Find(table, "COLUMN_DEFAULT", "COLUMN_DEF");
        DataColumn? collation = DataRowFields.Find(table, "COLLATION_NAME");
        var types = new TypeFields(table);
        var columns = new List<CatalogColumn>();
        int position = 0;
        foreach (DataRow row in InOrder(table, obj, ordinal))
        {
            position++;
            string? columnName = DataRowFields.Text(row, name);
            if (string.IsNullOrEmpty(columnName))
            {
                continue;
            }

            columns.Add(new CatalogColumn(
                (int)(DataRowFields.Integer(row, ordinal) ?? position),
                columnName,
                types.DataTypeOf(row),
                DataRowFields.Flag(row, nullable),
                DataRowFields.Text(row, defaultValue),
                null,
                DataRowFields.Text(row, collation),
                []));
        }

        return columns;
    }

    // The fields of the column collection that make up the data type text, looked up once per table.
    private sealed class TypeFields
    {
        private readonly DataColumn? typeName;
        private readonly DataColumn? dataType;
        private readonly DataColumn? length;
        private readonly DataColumn? precision;
        private readonly DataColumn? columnSize;
        private readonly DataColumn? scale;

        public TypeFields(DataTable table)
        {
            typeName = DataRowFields.Find(table, "TYPE_NAME");
            dataType = DataRowFields.Find(table, "DATA_TYPE");
            length = DataRowFields.Find(table, "CHARACTER_MAXIMUM_LENGTH", "COLUMN_SIZE");
            precision = DataRowFields.Find(table, "NUMERIC_PRECISION");
            columnSize = DataRowFields.Find(table, "COLUMN_SIZE");
            scale = DataRowFields.Find(table, "NUMERIC_SCALE", "DECIMAL_DIGITS");
        }

        // The type name, then the length or precision, as display text. A bare name when the length or precision does not apply.
        public string DataTypeOf(DataRow row)
        {
            // The type name is text; ODBC's DATA_TYPE is a number and is not used.
            string? name = DataRowFields.Text(row, typeName) ?? DataRowFields.TextOnly(row, dataType);
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            if (name.Contains("char", StringComparison.OrdinalIgnoreCase) || name.Contains("binary", StringComparison.OrdinalIgnoreCase))
            {
                long? characters = DataRowFields.Integer(row, length);
                if (characters == -1)
                {
                    return name + "(max)";
                }

                return characters > 0 ? name + "(" + characters.Value.ToString(CultureInfo.InvariantCulture) + ")" : name;
            }

            if (name.Equals("decimal", StringComparison.OrdinalIgnoreCase) || name.Equals("numeric", StringComparison.OrdinalIgnoreCase))
            {
                // ODBC gives a decimal's precision in COLUMN_SIZE and its scale in DECIMAL_DIGITS.
                long? digits = DataRowFields.Integer(row, precision) ?? DataRowFields.Integer(row, columnSize);
                if (digits is null)
                {
                    return name;
                }

                // A scale the provider does not give is 0, as in the SQL standard's default.
                long places = DataRowFields.Integer(row, scale) ?? 0;
                return name + "(" + digits.Value.ToString(CultureInfo.InvariantCulture) + ","
                    + places.ToString(CultureInfo.InvariantCulture) + ")";
            }

            return name;
        }
    }

    private static IReadOnlyList<CatalogIndex> IndexesOf(DataTable indexTable, DataTable? indexColumnTable, CatalogObjectRef obj)
    {
        DataColumn? indexName = DataRowFields.Find(indexTable, "INDEX_NAME");
        DataColumn? kind = DataRowFields.Find(indexTable, "TYPE_DESC");
        DataColumn? nonUnique = DataRowFields.Find(indexTable, "NON_UNIQUE");
        Dictionary<string, List<CatalogIndexColumn>> columnsByIndex = IndexColumnsOf(indexColumnTable, obj);

        var indexes = new List<CatalogIndex>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (DataRow row in DataRowFields.ForObject(indexTable, obj))
        {
            // ODBC lists an index once per column; the first row of an index gives its attributes.
            string? name = DataRowFields.Text(row, indexName);
            if (string.IsNullOrEmpty(name) || !seen.Add(name))
            {
                continue;
            }

            string? typeDescription = DataRowFields.Text(row, kind);
            bool? unique = DataRowFields.Flag(row, nonUnique) is bool isNonUnique ? !isNonUnique : null;
            IReadOnlyList<CatalogIndexColumn> columns = columnsByIndex.TryGetValue(name, out List<CatalogIndexColumn>? found)
                ? found
                : [];
            indexes.Add(new CatalogIndex(
                name,
                string.IsNullOrEmpty(typeDescription) ? null : typeDescription,
                unique,
                null,
                columns,
                [],
                null,
                null));
        }

        return indexes;
    }

    // The key columns of each index of the object, by index name, in key order.
    private static Dictionary<string, List<CatalogIndexColumn>> IndexColumnsOf(DataTable? table, CatalogObjectRef obj)
    {
        var byIndex = new Dictionary<string, List<CatalogIndexColumn>>(StringComparer.Ordinal);
        if (table is null)
        {
            return byIndex;
        }

        DataColumn? indexName = DataRowFields.Find(table, "INDEX_NAME");
        DataColumn? columnName = DataRowFields.Find(table, "COLUMN_NAME");
        DataColumn? ordinal = DataRowFields.Find(table, "ORDINAL_POSITION", "KEY_SEQ");
        DataColumn? ascOrDesc = DataRowFields.Find(table, "ASC_OR_DESC");
        foreach (DataRow row in InOrder(table, obj, ordinal))
        {
            string? index = DataRowFields.Text(row, indexName);
            string? column = DataRowFields.Text(row, columnName);
            if (string.IsNullOrEmpty(index) || string.IsNullOrEmpty(column))
            {
                continue;
            }

            if (!byIndex.TryGetValue(index, out List<CatalogIndexColumn>? columns))
            {
                columns = [];
                byIndex[index] = columns;
            }

            columns.Add(new CatalogIndexColumn(column, Descending(DataRowFields.TextOnly(row, ascOrDesc))));
        }

        return byIndex;
    }

    // ODBC's ASC_OR_DESC: D is descending, A is ascending; anything else is unknown.
    private static bool? Descending(string? code)
    {
        if (string.Equals(code, "D", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(code, "A", StringComparison.OrdinalIgnoreCase) ? false : null;
    }

    private static IReadOnlyList<CatalogKey> KeysOf(DataTable? foreignKeys, DataTable? constraints, CatalogObjectRef obj)
    {
        var keys = new List<CatalogKey>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        // A foreign key row without a constraint type is a foreign key; a constraint row without one has an unknown kind.
        AddKeys(keys, names, foreignKeys, obj, CatalogKeyKind.ForeignKey);
        AddKeys(keys, names, constraints, obj, CatalogKeyKind.Other);
        return keys;
    }

    private static void AddKeys(
        List<CatalogKey> keys,
        HashSet<string> names,
        DataTable? table,
        CatalogObjectRef obj,
        CatalogKeyKind defaultKind)
    {
        if (table is null)
        {
            return;
        }

        DataColumn? name = DataRowFields.Find(table, "CONSTRAINT_NAME");
        DataColumn? type = DataRowFields.Find(table, "CONSTRAINT_TYPE");
        foreach (DataRow row in DataRowFields.ForObject(table, obj))
        {
            string? constraintName = DataRowFields.Text(row, name);
            if (string.IsNullOrEmpty(constraintName) || !names.Add(constraintName))
            {
                continue;
            }

            string? constraintType = DataRowFields.Text(row, type);
            CatalogKeyKind kind = string.IsNullOrEmpty(constraintType) ? defaultKind : KeyKind(constraintType);
            keys.Add(new CatalogKey(constraintName, kind, [], null, [], null, null, null, false));
        }
    }

    private static CatalogKeyKind KeyKind(string constraintType)
    {
        if (constraintType.Equals("PRIMARY KEY", StringComparison.OrdinalIgnoreCase))
        {
            return CatalogKeyKind.PrimaryKey;
        }

        if (constraintType.Equals("UNIQUE", StringComparison.OrdinalIgnoreCase) || constraintType.Equals("UNIQUE KEY", StringComparison.OrdinalIgnoreCase))
        {
            return CatalogKeyKind.Unique;
        }

        if (constraintType.Equals("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
        {
            return CatalogKeyKind.ForeignKey;
        }

        return constraintType.Equals("CHECK", StringComparison.OrdinalIgnoreCase) ? CatalogKeyKind.Check : CatalogKeyKind.Other;
    }
}
