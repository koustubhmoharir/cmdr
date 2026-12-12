using System.Data.Common;
using Dbx.Core.Execution;
using Dbx.Core.Templates;

namespace Dbx.Core.Catalog;

/// <summary>
/// The catalog of a SQL Server database, read from the catalog views. The queries are ported from <c>ckiecho/sqla</c>
/// (<c>ddl_sqlserver.go</c>, <c>ddl_definition.go</c>, <c>ddl_metadata_sqlserver.go</c>) with their filters and joins: the columns (with
/// identity, computed, persisted and row version generation, and the collation), the primary key, the unique constraints, the indexes
/// and the outgoing foreign keys, and the extended properties of the objects and their columns.
/// Added for dbx: the incoming foreign keys, the check constraints, the view definitions, the row estimates and the listing.
/// </summary>
/// <remarks>
/// Left out, as the model does not hold them: temporary tables (sqla reads them in tempdb; dbx lists only the database's permanent
/// tables, so the catalog scope is always the current database); the row-level security, trigger and rule flags of a table, and the
/// version gate that sqla keeps for the row-level security views; the nulls mode and the expression flag of an index, which sqla derives
/// for its DDL and the model does not show; the code page of a column. Unlike sqla, the indexes that back the primary key and the unique
/// constraints are listed too, flagged primary and unique: the viewer shows every index of the object, and the keys list the constraints.
/// A heap is not an index and is not listed; every other kind is (clustered, nonclustered, columnstore, hash, XML, spatial).
/// </remarks>
public sealed class SqlServerCatalog : IObjectCatalog
{
    /// <summary>
    /// The database's default collation, read in every column row: the reader compares it with the column's collation, so both come from
    /// one read and the listing does not depend on a second round trip.
    /// </summary>
    private const string DatabaseCollationSql = "convert(sysname, databasepropertyex(db_name(), 'Collation'))";

    /// <inheritdoc/>
    public CatalogCapabilities Capabilities =>
        CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch;

    /// <inheritdoc/>
    /// <remarks>
    /// One query, limited to the cap plus one object, so the listing says whether the database has more objects without reading them all.
    /// The objects are ordered in SQL, which keeps the cap's first objects; the listing is then sorted as <see cref="GenericCatalog"/> sorts it.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="objectCap"/> is negative.</exception>
    public async Task<CatalogListing> ListObjectsAsync(DbConnection connection, int objectCap, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        var found = new List<CatalogObject>();
        var query = new CatalogQuery(ListSql, [("cap", objectCap + 1L)], (reader, cancellation) => ReadListingAsync(reader, found, cancellation));
        await CatalogBatch.RunAsync(connection, [query], token).ConfigureAwait(false);

        List<CatalogObject> ordered = found.OrderBy(obj => obj.Ref, CatalogOrder.Refs).ToList();
        return new CatalogListing(ordered.Take(objectCap).ToList(), ordered.Count > objectCap);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Every wanted object contributes its queries to one batch. An object whose table row is missing is absent from the result, and so is
    /// a system object: the schemas <c>sys</c> and <c>INFORMATION_SCHEMA</c> and the objects the product ships, as in the listing.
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
        List<ObjectReads> reads = objects
            .Where(obj => obj.Schema is not null)
            .Distinct()
            .Select(obj => new ObjectReads(obj))
            .ToList();
        if (reads.Count == 0)
        {
            return result;
        }

        var queries = new List<CatalogQuery>();
        foreach (ObjectReads read in reads)
        {
            queries.AddRange(read.Queries());
        }

        await CatalogBatch.RunAsync(connection, queries, token).ConfigureAwait(false);
        foreach (ObjectReads read in reads)
        {
            CatalogDetails? details = read.Details();
            if (details is not null)
            {
                result[read.Ref] = details;
            }
        }

        return result;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One query. The pattern is <see cref="SqlServerDialect"/>'s contains pattern for the text (wildcards and brackets escaped), bound as a
    /// parameter. A column matches on its name, or on any extended property value of the column (converted to <c>nvarchar(max)</c>); both
    /// sides are lowered before the <c>like</c>, so the match ignores case whatever the collation. The objects are the listing's.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="text"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="objectCap"/> is negative.</exception>
    public async Task<CatalogColumnSearch> SearchColumnsAsync(DbConnection connection, string text, int objectCap, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        if (text.Length == 0)
        {
            return new CatalogColumnSearch([], false);
        }

        string pattern = SqlServerDialect.Instance.MakeLikePattern(text, LikePattern.Contains, quotesAndEscapeChar: false);
        var columns = new Dictionary<CatalogObjectRef, List<string>>();
        var query = new CatalogQuery(
            ColumnSearchSql,
            [("pattern", pattern), ("cap", objectCap + 1L)],
            (reader, cancellation) => ReadColumnMatchesAsync(reader, columns, cancellation));
        await CatalogBatch.RunAsync(connection, [query], token).ConfigureAwait(false);
        return CatalogColumnSearch.Of(columns, objectCap);
    }

    /// <summary>The kind of an object, from its <c>sys.objects.type</c>, trimmed: <c>U</c> a user table, <c>V</c> a view.</summary>
    /// <param name="type">The object type code.</param>
    /// <exception cref="InvalidOperationException"><paramref name="type"/> is none the listing asks for.</exception>
    internal static CatalogObjectKind KindOf(string type) => type switch
    {
        "U" => CatalogObjectKind.Table,
        "V" => CatalogObjectKind.View,
        _ => throw new InvalidOperationException("the listing query gave an object type it does not ask for: " + type),
    };

    /// <summary>
    /// The word of a foreign key action, from <c>update_referential_action</c> or <c>delete_referential_action</c>: 0 NO ACTION, 1 CASCADE,
    /// 2 SET NULL, 3 SET DEFAULT. SQL Server has no RESTRICT action. Null for any other code.
    /// </summary>
    /// <param name="code">The action code.</param>
    internal static string? ActionWord(int code) => code switch
    {
        0 => "NO ACTION",
        1 => "CASCADE",
        2 => "SET NULL",
        3 => "SET DEFAULT",
        _ => null,
    };

    /// <summary>
    /// How a column's value is generated: <c>identity(seed,increment)</c> for an identity column, <c>computed: definition</c> or
    /// <c>computed persisted: definition</c> for a computed column, <c>rowversion</c> for a timestamp or rowversion column, and null otherwise.
    /// </summary>
    /// <param name="identitySeed">The identity seed as text; null when the column is not an identity column.</param>
    /// <param name="identityIncrement">The identity increment as text; null when the column is not an identity column.</param>
    /// <param name="computed">Whether the column is computed.</param>
    /// <param name="definition">The computed column's expression; null when the column is not computed.</param>
    /// <param name="persisted">Whether the computed column is persisted.</param>
    /// <param name="typeName">The name of the column's type.</param>
    internal static string? GenerationOf(string? identitySeed, string? identityIncrement, bool computed, string? definition, bool persisted, string typeName)
    {
        if (identitySeed is not null)
        {
            return "identity(" + identitySeed + "," + identityIncrement + ")";
        }

        if (computed)
        {
            return (persisted ? "computed persisted: " : "computed: ") + definition;
        }

        return typeName is "timestamp" or "rowversion" ? "rowversion" : null;
    }

    /// <summary>
    /// The native type of a column as sqla builds it: <c>nvarchar(50)</c> (the byte length halved), <c>nvarchar(max)</c>, <c>varbinary(max)</c>,
    /// <c>decimal(10,2)</c>, <c>datetime2(7)</c> (the fractional-second scale), <c>rowversion</c> for both row versions, and the bare name for
    /// the rest. A user-defined type is its bracketed schema and name, as sqla writes it.
    /// </summary>
    /// <param name="typeName">The name of the type, as <c>sys.types</c> gives it.</param>
    /// <param name="userDefined">Whether the type is a user-defined (alias or CLR) type.</param>
    /// <param name="typeSchema">The schema of a user-defined type; null for a system type.</param>
    /// <param name="maxLength">The column's <c>max_length</c>: the byte length, or -1 for the max types.</param>
    /// <param name="precision">The column's precision.</param>
    /// <param name="scale">The column's scale; for date and time types the fractional-second precision.</param>
    internal static string TypeText(string typeName, bool userDefined, string? typeSchema, int maxLength, int precision, int scale)
    {
        if (userDefined)
        {
            string schema = typeSchema is null ? string.Empty : Quote(typeSchema) + ".";
            return schema + Quote(typeName);
        }

        return typeName switch
        {
            "datetime2" or "datetimeoffset" or "time" => typeName + "(" + scale + ")",
            "timestamp" or "rowversion" => "rowversion",
            "nvarchar" or "nchar" => maxLength == -1 ? typeName + "(max)" : typeName + "(" + maxLength / 2 + ")",
            "varchar" or "char" or "binary" or "varbinary" => maxLength == -1 ? typeName + "(max)" : typeName + "(" + maxLength + ")",
            "decimal" or "numeric" => typeName + "(" + precision + "," + scale + ")",
            _ => typeName,
        };
    }

    /// <summary>
    /// The collation of a column for the listing: the column's own collation when it differs from the database's default, and null when it
    /// is the same (so that a column in the default is not labelled) or the column has none (a non-character type). The comparison ignores case,
    /// as collation names do.
    /// </summary>
    /// <param name="columnCollation">The column's collation; null for a column with none.</param>
    /// <param name="databaseCollation">The database's default collation.</param>
    internal static string? CollationOf(string? columnCollation, string databaseCollation)
    {
        if (columnCollation is null || string.Equals(columnCollation, databaseCollation, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return columnCollation;
    }

    /// <summary>
    /// The text of an extended property value, a <c>sql_variant</c> read as an object. A string is returned as it is; a binary value as all its
    /// bytes in hex (<c>0x</c> and two digits a byte, never shortened); other values as <see cref="ValueText.Format"/> gives them, which is
    /// culture-invariant. A NULL value is the empty string.
    /// </summary>
    /// <param name="value">The value as the reader returns it; null or <see cref="DBNull"/> for NULL.</param>
    internal static string PropertyText(object? value) => value switch
    {
        null or DBNull => string.Empty,
        string text => text,
        byte[] bytes => "0x" + Convert.ToHexString(bytes),
        _ => ValueText.Format(value) ?? string.Empty,
    };

    /// <summary>
    /// The listing query: the user tables and views, with their row estimate and their extended properties. The objects are chosen and ordered
    /// in the inner query, <c>top</c> applied to the sorted set, so the outer join adds the properties of only those objects. The ordering is
    /// the one of <see cref="CatalogOrder"/>: schema, then name, each ordinal ignoring case then ordinal. The database's collation may be case
    /// insensitive, so the upper-cased text is compared in the binary collation (which is ordinal for ASCII) and then the text itself.
    /// </summary>
    private const string ListSql = """
        select o.schema_name, o.object_name, o.object_id, o.object_type, o.row_estimate,
               ep.name as property_name, ep.value as property_value
        from (
            select top (@cap) s.name as schema_name, o.name as object_name, o.object_id,
                   rtrim(o.type) as object_type,
                   case when o.type = 'U' then (
                       select sum(p.[rows]) from sys.partitions p where p.object_id = o.object_id and p.index_id in (0, 1)
                   ) end as row_estimate
            from sys.objects o
            join sys.schemas s on s.schema_id = o.schema_id
            where o.type in ('U', 'V') and o.is_ms_shipped = 0 and s.name not in ('sys', 'INFORMATION_SCHEMA')
            order by upper(s.name) collate Latin1_General_BIN2, s.name collate Latin1_General_BIN2,
                     upper(o.name) collate Latin1_General_BIN2, o.name collate Latin1_General_BIN2
        ) o
        left join sys.extended_properties ep on ep.class = 1 and ep.major_id = o.object_id and ep.minor_id = 0
        """;

    /// <summary>
    /// The column search. The derived table picks the listing's objects that have a matching column, in the listing's order (the same
    /// ordering as <see cref="ListSql"/>), up to the cap plus one; the outer query gives their matching columns in column order. A column
    /// matches on its name or on an extended property value of the column, both lowered and compared with <c>like</c> against the bound
    /// <c>@pattern</c>, which escapes the wildcards and brackets with a backslash.
    /// </summary>
    private const string ColumnSearchSql = """
        select o.schema_name, o.object_name, o.object_type, c.name, c.column_id
        from (
            select top (@cap) s.name as schema_name, o.name as object_name, o.object_id, rtrim(o.type) as object_type
            from sys.objects o
            join sys.schemas s on s.schema_id = o.schema_id
            where o.type in ('U', 'V') and o.is_ms_shipped = 0 and s.name not in ('sys', 'INFORMATION_SCHEMA')
              and exists (
                  select 1
                  from sys.columns m
                  where m.object_id = o.object_id
                    and (lower(m.name) like lower(@pattern) escape '\'
                         or exists (
                             select 1
                             from sys.extended_properties ep
                             where ep.class = 1 and ep.major_id = m.object_id and ep.minor_id = m.column_id
                               and lower(convert(nvarchar(max), ep.value)) like lower(@pattern) escape '\')))
            order by upper(s.name) collate Latin1_General_BIN2, s.name collate Latin1_General_BIN2,
                     upper(o.name) collate Latin1_General_BIN2, o.name collate Latin1_General_BIN2
        ) o
        join sys.columns c on c.object_id = o.object_id
        where lower(c.name) like lower(@pattern) escape '\'
           or exists (
               select 1
               from sys.extended_properties ep
               where ep.class = 1 and ep.major_id = c.object_id and ep.minor_id = c.column_id
                 and lower(convert(nvarchar(max), ep.value)) like lower(@pattern) escape '\')
        order by o.object_id, c.column_id
        """;

    /// <summary>The object row: its type, trimmed. Its absence means the object is not in the database (or is a system object).</summary>
    private const string TableSql = """
        select rtrim(o.type)
        from sys.objects o
        join sys.schemas s on s.schema_id = o.schema_id
        where s.name = @schema and o.name = @name and o.type in ('U', 'V') and o.is_ms_shipped = 0
          and s.name not in ('sys', 'INFORMATION_SCHEMA')
        """;

    /// <summary>
    /// The extended properties of the object (<c>minor_id</c> 0) and of its columns (<c>minor_id</c> the column id), sqla's
    /// <c>sqlServerTableMetadataQuery</c> without the rows of the table and columns themselves: the rows are grouped by the reader.
    /// </summary>
    private const string PropertiesSql = """
        select ep.minor_id, ep.name, ep.value
        from sys.extended_properties ep
        join sys.objects o on o.object_id = ep.major_id
        join sys.schemas s on s.schema_id = o.schema_id
        where ep.class = 1 and s.name = @schema and o.name = @name and o.type in ('U', 'V')
        """;

    /// <summary>
    /// sqla's <c>sqlServerColumnsQuery</c>, with the identity seed and increment, the collation's database default (compared by the reader),
    /// and the column id, which keys the column's extended properties. The data type is built by <see cref="TypeText"/>.
    /// </summary>
    private static string ColumnsSql => $$"""
        select c.column_id,
               c.name as column_name,
               c.is_nullable,
               d.definition as column_default,
               ty.name as type_name,
               ty.is_user_defined,
               schema_name(ty.schema_id) as type_schema,
               cast(c.max_length as int) as max_length,
               cast(c.precision as int) as precision,
               cast(c.scale as int) as scale,
               c.collation_name,
               {{DatabaseCollationSql}} as database_collation,
               c.is_computed,
               cc.definition as computed_definition,
               cast(coalesce(cc.is_persisted, 0) as bit) as is_persisted,
               cast(ic.seed_value as nvarchar(40)) as identity_seed,
               cast(ic.increment_value as nvarchar(40)) as identity_increment,
               case when d.is_system_named = 0 then d.name end as default_constraint
        from sys.columns c
        join sys.objects o on o.object_id = c.object_id and o.type in ('U', 'V')
        join sys.schemas s on s.schema_id = o.schema_id
        join sys.types ty on ty.user_type_id = c.user_type_id
        left join sys.default_constraints d on d.object_id = c.default_object_id
        left join sys.computed_columns cc on cc.object_id = c.object_id and cc.column_id = c.column_id
        left join sys.identity_columns ic on ic.object_id = c.object_id and ic.column_id = c.column_id
        where s.name = @schema and o.name = @name
        order by c.column_id
        """;

    /// <summary>sqla's <c>sqlServerPrimaryKeyQuery</c>: one row per column, in key order. The tables are the user tables, as sqla's are.</summary>
    private const string PrimaryKeySql = """
        select kc.name, c.name
        from sys.key_constraints kc
        join sys.tables t on t.object_id = kc.parent_object_id
        join sys.schemas s on s.schema_id = t.schema_id
        join sys.indexes i on i.object_id = kc.parent_object_id and i.index_id = kc.unique_index_id
        join sys.index_columns ic on ic.object_id = i.object_id and ic.index_id = i.index_id
        join sys.columns c on c.object_id = ic.object_id and c.column_id = ic.column_id
        where kc.type = 'PK' and s.name = @schema and t.name = @name
        order by kc.name, ic.key_ordinal
        """;

    /// <summary>sqla's <c>sqlServerUniqueConstraintsQuery</c>: one row per column, in key order.</summary>
    private const string UniqueSql = """
        select kc.name, c.name
        from sys.key_constraints kc
        join sys.tables t on t.object_id = kc.parent_object_id
        join sys.schemas s on s.schema_id = t.schema_id
        join sys.indexes i on i.object_id = kc.parent_object_id and i.index_id = kc.unique_index_id
        join sys.index_columns ic on ic.object_id = i.object_id and ic.index_id = i.index_id
        join sys.columns c on c.object_id = ic.object_id and c.column_id = ic.column_id
        where kc.type = 'UQ' and s.name = @schema and t.name = @name
        order by kc.name, ic.key_ordinal
        """;

    /// <summary>
    /// sqla's <c>sqlServerIndexesQuery</c>, with the heap left out (<c>type &gt; 0</c>, where sqla keeps only types 1 and 2), the primary and
    /// unique-constraint indexes kept and flagged, and the kind (<c>type_desc</c>) added. The joins to the columns are outer joins: a columnstore
    /// index may have no column rows, and is then listed without columns. Rows are grouped by index name, the key columns in key order and the
    /// included columns after them.
    /// </summary>
    private const string IndexesSql = """
        select i.name, i.type_desc, i.is_unique, i.is_primary_key, i.is_disabled, i.filter_definition,
               c.name as column_name, ic.is_included_column, ic.is_descending_key
        from sys.indexes i
        join sys.objects o on o.object_id = i.object_id and o.type in ('U', 'V')
        join sys.schemas s on s.schema_id = o.schema_id
        left join sys.index_columns ic on ic.object_id = i.object_id and ic.index_id = i.index_id
        left join sys.columns c on c.object_id = ic.object_id and c.column_id = ic.column_id
        where s.name = @schema and o.name = @name and i.type > 0
        order by i.name, ic.is_included_column, ic.key_ordinal, ic.index_column_id
        """;

    /// <summary>
    /// sqla's <c>sqlServerForeignKeysQuery</c>: the outgoing keys of the table, with the referenced table in its own schema. Each row is one column.
    /// The fields are: constraint name, the column on this table, the other table's schema and name, the column on the other table, and the codes.
    /// </summary>
    private const string ForeignKeysSql = """
        select fk.name, pc.name, rs.name, rt.name, rc.name,
               cast(fk.update_referential_action as int), cast(fk.delete_referential_action as int)
        from sys.foreign_keys fk
        join sys.foreign_key_columns fkc on fkc.constraint_object_id = fk.object_id
        join sys.tables t on t.object_id = fk.parent_object_id
        join sys.schemas s on s.schema_id = t.schema_id
        join sys.columns pc on pc.object_id = fkc.parent_object_id and pc.column_id = fkc.parent_column_id
        join sys.tables rt on rt.object_id = fk.referenced_object_id
        join sys.schemas rs on rs.schema_id = rt.schema_id
        join sys.columns rc on rc.object_id = fkc.referenced_object_id and rc.column_id = fkc.referenced_column_id
        where s.name = @schema and t.name = @name
        order by fk.name, fkc.constraint_column_id
        """;

    /// <summary>
    /// The incoming keys: foreign keys of other tables that reference this one. The same fields as <see cref="ForeignKeysSql"/>, with the other
    /// table on the referencing side: its name and schema are the fields the outgoing query gives for the referenced table, and this table's
    /// columns are the referenced columns.
    /// </summary>
    private const string IncomingForeignKeysSql = """
        select fk.name, pc.name, s.name, t.name, rc.name,
               cast(fk.update_referential_action as int), cast(fk.delete_referential_action as int)
        from sys.foreign_keys fk
        join sys.foreign_key_columns fkc on fkc.constraint_object_id = fk.object_id
        join sys.tables t on t.object_id = fk.parent_object_id
        join sys.schemas s on s.schema_id = t.schema_id
        join sys.columns pc on pc.object_id = fkc.parent_object_id and pc.column_id = fkc.parent_column_id
        join sys.tables rt on rt.object_id = fk.referenced_object_id
        join sys.schemas rs on rs.schema_id = rt.schema_id
        join sys.columns rc on rc.object_id = fkc.referenced_object_id and rc.column_id = fkc.referenced_column_id
        where rs.name = @schema and rt.name = @name
        order by s.name, t.name, fk.name, fkc.constraint_column_id
        """;

    /// <summary>The check constraints. Their definition is the stored expression; it is prefixed with the keyword, as PostgreSQL gives it.</summary>
    private const string ChecksSql = """
        select cc.name, cc.definition
        from sys.check_constraints cc
        join sys.tables t on t.object_id = cc.parent_object_id
        join sys.schemas s on s.schema_id = t.schema_id
        where s.name = @schema and t.name = @name
        order by cc.name
        """;

    /// <summary>The definition of a view as stored (<c>sys.sql_modules</c>). Tables have none, and an encrypted view has a null definition.</summary>
    private const string DefinitionSql = """
        select m.definition
        from sys.sql_modules m
        join sys.objects o on o.object_id = m.object_id and o.type = 'V'
        join sys.schemas s on s.schema_id = o.schema_id
        where s.name = @schema and o.name = @name
        """;

    /// <summary>The metadata entries ordered by key, ordinal, as the metadata of every object is shown.</summary>
    /// <param name="entries">The entries, in any order.</param>
    private static IReadOnlyList<MetadataEntry> Sorted(IEnumerable<MetadataEntry> entries) =>
        entries.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToList();

    /// <summary>The text of a column that may be NULL; null for NULL.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The column's position.</param>
    private static string? Text(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>Quotes a name in brackets, doubling a <c>]</c>, as the dialect does.</summary>
    /// <param name="name">The name.</param>
    private static string Quote(string name) => SqlServerDialect.Instance.QuoteIdentifier(name);

    /// <summary>Reads the column search rows into <paramref name="columns"/>: schema, name, object type, column name, column id.</summary>
    /// <param name="reader">The reader of the search query.</param>
    /// <param name="columns">The matching columns of each object, in the order the rows come.</param>
    /// <param name="token">Cancels the read.</param>
    private static async Task ReadColumnMatchesAsync(DbDataReader reader, Dictionary<CatalogObjectRef, List<string>> columns, CancellationToken token)
    {
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            var reference = new CatalogObjectRef(reader.GetString(0), reader.GetString(1));
            if (!columns.TryGetValue(reference, out List<string>? names))
            {
                names = [];
                columns[reference] = names;
            }

            names.Add(reader.GetString(3));
        }
    }

    /// <summary>Reads the listing rows: schema, name, object id, type, row estimate, then one property per row.</summary>
    /// <param name="reader">The reader of the listing query.</param>
    /// <param name="found">The objects read so far.</param>
    /// <param name="token">Cancels the read.</param>
    private static async Task ReadListingAsync(DbDataReader reader, List<CatalogObject> found, CancellationToken token)
    {
        // A row per property, so the objects are gathered by their id first; their order is fixed by the caller.
        var byId = new Dictionary<int, ListingRows>();
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            int id = reader.GetInt32(2);
            if (!byId.TryGetValue(id, out ListingRows? listed))
            {
                listed = new ListingRows(
                    new CatalogObjectRef(reader.GetString(0), reader.GetString(1)),
                    KindOf(reader.GetString(3)),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4));
                byId[id] = listed;
            }

            if (!reader.IsDBNull(5))
            {
                listed.Metadata.Add(new MetadataEntry(reader.GetString(5), PropertyText(reader.GetValue(6))));
            }
        }

        foreach (ListingRows listed in byId.Values)
        {
            found.Add(new CatalogObject(listed.Ref, listed.Kind, Sorted(listed.Metadata), listed.RowEstimate));
        }
    }

    /// <summary>The rows of one object in the listing, while they are read.</summary>
    /// <param name="reference">The object's identity.</param>
    /// <param name="kind">The object's kind.</param>
    /// <param name="rowEstimate">The row estimate; null for a view.</param>
    private sealed class ListingRows(CatalogObjectRef reference, CatalogObjectKind kind, long? rowEstimate)
    {
        /// <summary>The object's identity.</summary>
        public CatalogObjectRef Ref { get; } = reference;

        /// <summary>The object's kind.</summary>
        public CatalogObjectKind Kind { get; } = kind;

        /// <summary>The row estimate; null for a view.</summary>
        public long? RowEstimate { get; } = rowEstimate;

        /// <summary>The object's extended properties, as read.</summary>
        public List<MetadataEntry> Metadata { get; } = [];
    }

    /// <summary>The queries of one object, and what they read: the details are assembled from the results once the batch has run.</summary>
    private sealed class ObjectReads
    {
        /// <summary>The columns, in column id order, with their metadata not yet attached.</summary>
        private readonly List<(int Id, CatalogColumn Column)> columns = [];

        /// <summary>The column metadata by column id.</summary>
        private readonly Dictionary<int, List<MetadataEntry>> columnMetadata = [];

        /// <summary>The indexes, by name.</summary>
        private readonly List<CatalogIndex> indexes = [];

        /// <summary>The keys and checks, in the order of their queries: primary key, unique, outgoing foreign keys, incoming, checks.</summary>
        private readonly List<CatalogKey> keys = [];

        /// <summary>The object's metadata, as read.</summary>
        private readonly List<MetadataEntry> metadata = [];

        /// <summary>True when the object row was found.</summary>
        private bool found;

        /// <summary>The view definition; null for a table.</summary>
        private string? definition;

        /// <summary>Creates the reads of one object.</summary>
        /// <param name="reference">The object; its schema is not null.</param>
        public ObjectReads(CatalogObjectRef reference)
        {
            Ref = reference;
        }

        /// <summary>The object.</summary>
        public CatalogObjectRef Ref { get; }

        /// <summary>The queries of the object, in the order their results are read.</summary>
        public IReadOnlyList<CatalogQuery> Queries() =>
        [
            new CatalogQuery(TableSql, Parameters(), ReadTableAsync),
            new CatalogQuery(PropertiesSql, Parameters(), ReadPropertiesAsync),
            new CatalogQuery(ColumnsSql, Parameters(), ReadColumnsAsync),
            new CatalogQuery(PrimaryKeySql, Parameters(), (reader, token) => ReadConstraintsAsync(reader, token, CatalogKeyKind.PrimaryKey)),
            new CatalogQuery(UniqueSql, Parameters(), (reader, token) => ReadConstraintsAsync(reader, token, CatalogKeyKind.Unique)),
            new CatalogQuery(IndexesSql, Parameters(), ReadIndexesAsync),
            new CatalogQuery(ForeignKeysSql, Parameters(), (reader, token) => ReadForeignKeysAsync(reader, token, incoming: false)),
            new CatalogQuery(IncomingForeignKeysSql, Parameters(), (reader, token) => ReadForeignKeysAsync(reader, token, incoming: true)),
            new CatalogQuery(ChecksSql, Parameters(), ReadChecksAsync),
            new CatalogQuery(DefinitionSql, Parameters(), ReadDefinitionAsync),
        ];

        /// <summary>The details read, or null when the object is not in the database.</summary>
        public CatalogDetails? Details()
        {
            if (!found)
            {
                return null;
            }

            IReadOnlyList<CatalogColumn> assembled = columns
                .Select(entry => entry.Column with
                {
                    Metadata = Sorted(columnMetadata.TryGetValue(entry.Id, out List<MetadataEntry>? entries) ? entries : []),
                })
                .ToList();
            return new CatalogDetails(Ref, Sorted(metadata), assembled, indexes, keys, definition);
        }

        /// <summary>The parameters of every query of the object: its schema and its name.</summary>
        private IReadOnlyList<(string Name, object? Value)> Parameters() => [("schema", Ref.Schema), ("name", Ref.Name)];

        /// <summary>Reads the object row. Every other query returns rows only for an object that exists.</summary>
        /// <param name="reader">The reader of the object query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadTableAsync(DbDataReader reader, CancellationToken token)
        {
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                found = true;
            }
        }

        /// <summary>Reads the extended properties: those of the object, and those of each column by its id.</summary>
        /// <param name="reader">The reader of the property query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadPropertiesAsync(DbDataReader reader, CancellationToken token)
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                int id = reader.GetInt32(0);
                var entry = new MetadataEntry(reader.GetString(1), PropertyText(reader.GetValue(2)));
                if (id == 0)
                {
                    metadata.Add(entry);
                    continue;
                }

                if (!columnMetadata.TryGetValue(id, out List<MetadataEntry>? entries))
                {
                    entries = [];
                    columnMetadata[id] = entries;
                }

                entries.Add(entry);
            }
        }

        /// <summary>
        /// Reads the columns. Ordinals are counted over the rows that remain (dropped columns are gone), from 1, as the PostgreSQL catalog does.
        /// </summary>
        /// <param name="reader">The reader of the column query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadColumnsAsync(DbDataReader reader, CancellationToken token)
        {
            int position = 0;
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                position++;
                string typeName = reader.GetString(4);
                string? collation = CollationOf(Text(reader, 10), reader.GetString(11));
                string? generation = GenerationOf(
                    Text(reader, 15),
                    Text(reader, 16),
                    reader.GetBoolean(12),
                    Text(reader, 13),
                    reader.GetBoolean(14),
                    typeName);
                columns.Add((reader.GetInt32(0), new CatalogColumn(
                    position,
                    reader.GetString(1),
                    TypeText(typeName, reader.GetBoolean(5), Text(reader, 6), reader.GetInt32(7), reader.GetInt32(8), reader.GetInt32(9)),
                    reader.GetBoolean(2),
                    Text(reader, 3),
                    generation,
                    collation,
                    []) { DefaultConstraint = Text(reader, 17) }));
            }
        }

        /// <summary>Reads a primary key or unique constraint: one row per column, grouped by constraint name, in key order.</summary>
        /// <param name="reader">The reader of the constraint query.</param>
        /// <param name="token">Cancels the read.</param>
        /// <param name="kind">The kind of the constraint.</param>
        private async Task ReadConstraintsAsync(DbDataReader reader, CancellationToken token, CatalogKeyKind kind)
        {
            var names = new List<string>();
            var byName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                string name = reader.GetString(0);
                if (!byName.TryGetValue(name, out List<string>? columnNames))
                {
                    columnNames = [];
                    byName[name] = columnNames;
                    names.Add(name);
                }

                columnNames.Add(reader.GetString(1));
            }

            foreach (string name in names)
            {
                keys.Add(new CatalogKey(name, kind, byName[name], null, [], null, null, null, false));
            }
        }

        /// <summary>
        /// Reads the indexes. Rows: index name, kind, unique, primary, disabled, filter, then the column (absent for an index without column rows),
        /// whether it is included, and whether it is descending. Grouped by index name, in the query's order.
        /// </summary>
        /// <param name="reader">The reader of the index query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadIndexesAsync(DbDataReader reader, CancellationToken token)
        {
            var names = new List<string>();
            var byName = new Dictionary<string, IndexRows>(StringComparer.Ordinal);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                string name = reader.GetString(0);
                if (!byName.TryGetValue(name, out IndexRows? index))
                {
                    index = new IndexRows(name, reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetBoolean(4), Text(reader, 5));
                    byName[name] = index;
                    names.Add(name);
                }

                if (reader.IsDBNull(6))
                {
                    continue;
                }

                string column = reader.GetString(6);
                if (reader.GetBoolean(7))
                {
                    index.Includes.Add(column);
                }
                else
                {
                    index.Columns.Add(new CatalogIndexColumn(column, reader.GetBoolean(8)));
                }
            }

            foreach (string name in names)
            {
                IndexRows index = byName[name];
                indexes.Add(new CatalogIndex(index.Name, index.Kind, index.Unique, index.Primary, index.Columns, index.Includes, index.Filter, index.Disabled));
            }
        }

        /// <summary>
        /// Reads the foreign keys, outgoing or incoming. Rows: constraint name, the column of the referencing side, the other table's schema and name,
        /// the column of the referenced side, and the update and delete codes. Rows are grouped by constraint and other table.
        /// </summary>
        /// <param name="reader">The reader of the foreign key query.</param>
        /// <param name="token">Cancels the read.</param>
        /// <param name="incoming">True when the other table is the referencing one.</param>
        private async Task ReadForeignKeysAsync(DbDataReader reader, CancellationToken token, bool incoming)
        {
            var order = new List<(string Schema, string Table, string Name)>();
            var byKey = new Dictionary<(string Schema, string Table, string Name), ForeignKeyRows>();
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var key = (reader.GetString(2), reader.GetString(3), reader.GetString(0));
                if (!byKey.TryGetValue(key, out ForeignKeyRows? foreignKey))
                {
                    foreignKey = new ForeignKeyRows(
                        key.Item3,
                        new CatalogObjectRef(key.Item1, key.Item2),
                        ActionWord(reader.GetInt32(5)),
                        ActionWord(reader.GetInt32(6)));
                    byKey[key] = foreignKey;
                    order.Add(key);
                }

                foreignKey.Columns.Add(reader.GetString(1));
                foreignKey.ReferencedColumns.Add(reader.GetString(4));
            }

            foreach (var key in order)
            {
                ForeignKeyRows foreignKey = byKey[key];
                keys.Add(new CatalogKey(
                    foreignKey.Name,
                    CatalogKeyKind.ForeignKey,
                    foreignKey.Columns,
                    foreignKey.Other,
                    foreignKey.ReferencedColumns,
                    foreignKey.OnDelete,
                    foreignKey.OnUpdate,
                    null,
                    incoming));
            }
        }

        /// <summary>Reads the check constraints: name and definition, the definition with its CHECK keyword.</summary>
        /// <param name="reader">The reader of the check query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadChecksAsync(DbDataReader reader, CancellationToken token)
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                string? expression = Text(reader, 1);
                keys.Add(new CatalogKey(
                    reader.GetString(0),
                    CatalogKeyKind.Check,
                    [],
                    null,
                    [],
                    null,
                    null,
                    expression is null ? null : "CHECK " + expression,
                    false));
            }
        }

        /// <summary>Reads the view definition, if the object has one.</summary>
        /// <param name="reader">The reader of the definition query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadDefinitionAsync(DbDataReader reader, CancellationToken token)
        {
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                definition = Text(reader, 0);
            }
        }

        /// <summary>The rows of one index while they are read.</summary>
        /// <param name="name">The index's name.</param>
        /// <param name="kind">The index's kind, as <c>type_desc</c> gives it.</param>
        /// <param name="unique">Whether the index is unique.</param>
        /// <param name="primary">Whether the index backs the primary key.</param>
        /// <param name="disabled">Whether the index is disabled.</param>
        /// <param name="filter">The filter predicate of a filtered index; null when there is none.</param>
        private sealed class IndexRows(string name, string kind, bool unique, bool primary, bool disabled, string? filter)
        {
            /// <summary>The index's name.</summary>
            public string Name { get; } = name;

            /// <summary>The index's kind.</summary>
            public string Kind { get; } = kind;

            /// <summary>Whether the index is unique.</summary>
            public bool Unique { get; } = unique;

            /// <summary>Whether the index backs the primary key.</summary>
            public bool Primary { get; } = primary;

            /// <summary>Whether the index is disabled.</summary>
            public bool Disabled { get; } = disabled;

            /// <summary>The filter predicate; null when there is none.</summary>
            public string? Filter { get; } = filter;

            /// <summary>The key columns, in key order.</summary>
            public List<CatalogIndexColumn> Columns { get; } = [];

            /// <summary>The included columns.</summary>
            public List<string> Includes { get; } = [];
        }

        /// <summary>The rows of one foreign key while they are read.</summary>
        /// <param name="name">The constraint's name.</param>
        /// <param name="other">The other table: referenced for an outgoing key, referencing for an incoming one.</param>
        /// <param name="onUpdate">The update action's word; null when unknown.</param>
        /// <param name="onDelete">The delete action's word; null when unknown.</param>
        private sealed class ForeignKeyRows(string name, CatalogObjectRef other, string? onUpdate, string? onDelete)
        {
            /// <summary>The constraint's name.</summary>
            public string Name { get; } = name;

            /// <summary>The other table.</summary>
            public CatalogObjectRef Other { get; } = other;

            /// <summary>The update action's word; null when unknown.</summary>
            public string? OnUpdate { get; } = onUpdate;

            /// <summary>The delete action's word; null when unknown.</summary>
            public string? OnDelete { get; } = onDelete;

            /// <summary>The constraint's columns on the referencing side, in order.</summary>
            public List<string> Columns { get; } = [];

            /// <summary>The referenced columns, in order: on the other table for an outgoing key, on this table for an incoming one.</summary>
            public List<string> ReferencedColumns { get; } = [];
        }
    }
}
