using System.Data.Common;
using System.Globalization;
using System.Text;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Templates;

namespace Dbx.Core.Schema;

/// <summary>
/// Loads the names and columns of a connection's database: its schemas, tables, views and routines (<see cref="LoadObjectsAsync"/>),
/// and the columns of given tables and views (<see cref="LoadColumnsAsync"/>). Each load opens its own connection through the shared
/// <see cref="ConnectionOpener"/> and closes it when done.
/// </summary>
/// <remarks>
/// System schemas are left out: PostgreSQL <c>pg_catalog</c>, <c>information_schema</c>, <c>pg_toast*</c> and <c>pg_temp_*</c>; SQL
/// Server <c>sys</c>, <c>INFORMATION_SCHEMA</c> and the objects the product ships (<c>is_ms_shipped</c>). A provider without a dialect
/// loads nothing and opens no connection.
/// Errors: cancellation is <see cref="OperationCanceledException"/>; a provider error is a <see cref="DbxException"/> naming the
/// connection, never its connection string.
/// </remarks>
public sealed class SchemaLoader
{
    /// <summary>The most objects (tables, views and routines) listed for one connection. Reading stops at the cap.</summary>
    public const int DefaultObjectCap = 50_000;

    /// <summary>The most objects whose columns are asked for in one SQL Server query; two parameters each, under the 2100 limit.</summary>
    public const int MaxObjectsPerColumnQuery = 1000;

    private const int CommandTimeoutSeconds = 120;

    private readonly ConnectionOpener opener;
    private readonly int objectCap;
    private readonly int columnChunkSize;

    /// <summary>Creates a loader.</summary>
    /// <param name="opener">Opens the connections; shared with the query sessions of the configuration.</param>
    /// <param name="objectCap">The most objects listed by <see cref="LoadObjectsAsync"/>; the default is 50 000.</param>
    /// <exception cref="ArgumentNullException"><paramref name="opener"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="objectCap"/> is negative.</exception>
    public SchemaLoader(ConnectionOpener opener, int objectCap = DefaultObjectCap)
        : this(opener, objectCap, MaxObjectsPerColumnQuery)
    {
    }

    // The chunk size is a parameter so that the chunking of SQL Server column queries can be tested with few objects.
    internal SchemaLoader(ConnectionOpener opener, int objectCap, int columnChunkSize)
    {
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentOutOfRangeException.ThrowIfNegative(objectCap);
        ArgumentOutOfRangeException.ThrowIfLessThan(columnChunkSize, 1);
        this.opener = opener;
        this.objectCap = objectCap;
        this.columnChunkSize = columnChunkSize;
    }

    /// <summary>
    /// Lists the schemas, the search path, the tables and views and the routines of the connection's database. Two queries run on one
    /// connection: the search path, then the catalog. Reading stops at the object cap, keeping the objects read so far.
    /// </summary>
    /// <param name="spec">The connection to list.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The names. For a provider without a dialect, <see cref="DbSchema.Empty"/>, and no connection is opened.</returns>
    /// <exception cref="DbxException">The connection could not be opened, or the database failed while the names were read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<DbSchema> LoadObjectsAsync(ConnectionSpec spec, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ISqlDialect? dialect = spec.ProviderInfo.Dialect;
        if (!IsSupported(dialect))
        {
            return DbSchema.Empty;
        }

        await using OpenedConnection opened = await opener.OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        try
        {
            return dialect switch
            {
                PostgresDialect => await ReadPostgresNamesAsync(opened.Connection, cancellationToken).ConfigureAwait(false),
                OracleDialect => await ReadOracleNamesAsync(opened.Connection, cancellationToken).ConfigureAwait(false),
                _ => await ReadSqlServerNamesAsync(opened.Connection, cancellationToken).ConfigureAwait(false),
            };
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, "could not read the schema: " + ex.Message), ex);
        }
    }

    /// <summary>
    /// Loads the columns of the given tables and views, in ordinal order, grouped by object. PostgreSQL uses one query; SQL Server one
    /// query per 1000 objects. The objects are bound as parameters, never written into the SQL.
    /// </summary>
    /// <param name="spec">The connection the objects belong to.</param>
    /// <param name="objects">The tables and views whose columns are wanted. Duplicates are loaded once.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>
    /// The columns by object, keyed by the objects passed in. An object that is absent from the database has no entry, and the caller
    /// decides what that means: <see cref="SchemaColumns.Loaded"/> records it as loaded with no columns. For a provider without a
    /// dialect, or with no objects, the result is empty and no connection is opened.
    /// </returns>
    /// <exception cref="DbxException">The connection could not be opened, or the database failed while the columns were read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>>> LoadColumnsAsync(
        ConnectionSpec spec,
        IReadOnlyList<SchemaObject> objects,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(objects);
        var result = new Dictionary<SchemaObject, IReadOnlyList<SchemaColumn>>();
        ISqlDialect? dialect = spec.ProviderInfo.Dialect;
        List<SchemaObject> wanted = objects.Distinct().ToList();
        if (!IsSupported(dialect) || wanted.Count == 0)
        {
            return result;
        }

        await using OpenedConnection opened = await opener.OpenAsync(spec, cancellationToken).ConfigureAwait(false);
        try
        {
            var grouped = new Dictionary<SchemaObject, List<SchemaColumn>>();
            if (dialect is PostgresDialect)
            {
                await ReadPostgresColumnsAsync(opened.Connection, wanted, grouped, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                for (int start = 0; start < wanted.Count; start += columnChunkSize)
                {
                    List<SchemaObject> chunk = wanted.GetRange(start, Math.Min(columnChunkSize, wanted.Count - start));
                    if (dialect is OracleDialect)
                    {
                        await ReadOracleColumnsAsync(opened.Connection, chunk, grouped, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await ReadSqlServerColumnsAsync(opened.Connection, chunk, grouped, cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            foreach (KeyValuePair<SchemaObject, List<SchemaColumn>> pair in grouped)
            {
                result[pair.Key] = pair.Value.OrderBy(column => column.Ordinal).ToList().AsReadOnly();
            }
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (DbException ex)
        {
            throw new DbxException(Message(spec, "could not read the columns: " + ex.Message), ex);
        }

        return result;
    }

    private static bool IsSupported(ISqlDialect? dialect) => dialect is PostgresDialect or SqlServerDialect or OracleDialect;

    private static string Message(ConnectionSpec spec, string detail) => $"connection '{spec.Name}': {detail}";

    private static DbCommand Command(DbConnection connection, string sql)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;
        return command;
    }

    private async Task<DbSchema> ReadPostgresNamesAsync(DbConnection connection, CancellationToken token)
    {
        IReadOnlyList<string> searchPath;
        using (DbCommand command = Command(connection, "select current_schemas(false)"))
        await using (DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            searchPath = await reader.ReadAsync(token).ConfigureAwait(false)
                ? (await reader.GetFieldValueAsync<string[]>(0, token).ConfigureAwait(false)).Distinct(StringComparer.Ordinal).ToList()
                : [];
        }

        return await ReadCatalogAsync(connection, PostgresCatalogSql, searchPath, token).ConfigureAwait(false);
    }

    private async Task<DbSchema> ReadSqlServerNamesAsync(DbConnection connection, CancellationToken token)
    {
        string? current;
        using (DbCommand command = Command(connection, "select schema_name()"))
        {
            current = (await command.ExecuteScalarAsync(token).ConfigureAwait(false)) as string;
        }

        var searchPath = new List<string>();
        if (current is not null)
        {
            searchPath.Add(current);
        }

        searchPath.Add("dbo");
        return await ReadCatalogAsync(connection, SqlServerCatalogSql, searchPath.Distinct(StringComparer.Ordinal).ToList(), token)
            .ConfigureAwait(false);
    }

    private async Task<DbSchema> ReadOracleNamesAsync(DbConnection connection, CancellationToken token)
    {
        using DbCommand command = Command(connection, "select sys_context('USERENV', 'CURRENT_SCHEMA') from dual");
        string? current = (await command.ExecuteScalarAsync(token).ConfigureAwait(false)) as string;
        IReadOnlyList<string> searchPath = current is null ? [] : [current];
        return await ReadCatalogAsync(connection, OracleCatalogSql, searchPath, token).ConfigureAwait(false);
    }

    // Reads the rows of the catalog query: schema rows first, then objects and routines, in name order. The cap counts objects and
    // routines; the query lists a routine's overloads once per kind (and limits its rows to one past the cap), and the reader collapses
    // what is left into the first row of each name.
    private async Task<DbSchema> ReadCatalogAsync(
        DbConnection connection,
        string sql,
        IReadOnlyList<string> searchPath,
        CancellationToken token)
    {
        var schemas = new List<string>();
        var objects = new List<SchemaObject>();
        var routines = new List<SchemaRoutine>();
        var routineNames = new HashSet<(string Schema, string Name)>();
        bool capReached = false;
        using DbCommand command = Command(connection, sql);

        // The database stops at one object past the cap, so a large catalog is not sent only to be dropped here.
        AddParameter(command, "limit", objectCap + 1L);
        await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            string kind = reader.GetString(1);
            string schema = reader.GetString(2);
            string name = reader.GetString(3);
            if (kind == "schema")
            {
                schemas.Add(schema);
                continue;
            }

            bool isRoutine = kind is "function" or "procedure";
            if (isRoutine && routineNames.Contains((schema, name)))
            {
                continue;
            }

            if (objects.Count + routines.Count >= objectCap)
            {
                capReached = true;
                break;
            }

            if (isRoutine)
            {
                routineNames.Add((schema, name));
                routines.Add(new SchemaRoutine(schema, name, kind == "procedure" ? SchemaRoutineKind.Procedure : SchemaRoutineKind.Function));
            }
            else
            {
                objects.Add(new SchemaObject(schema, name, kind == "view" ? SchemaObjectKind.View : SchemaObjectKind.Table));
            }
        }

        return new DbSchema(schemas, objects, routines, searchPath, capReached);
    }

    private async Task ReadPostgresColumnsAsync(
        DbConnection connection,
        IReadOnlyList<SchemaObject> wanted,
        Dictionary<SchemaObject, List<SchemaColumn>> grouped,
        CancellationToken token)
    {
        using DbCommand command = Command(connection, PostgresColumnsSql);
        AddParameter(command, "@schemas", wanted.Select(obj => obj.Schema).ToArray());
        AddParameter(command, "@names", wanted.Select(obj => obj.Name).ToArray());
        await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        await ReadColumnRowsAsync(reader, wanted, grouped, token).ConfigureAwait(false);
    }

    private async Task ReadSqlServerColumnsAsync(
        DbConnection connection,
        IReadOnlyList<SchemaObject> chunk,
        Dictionary<SchemaObject, List<SchemaColumn>> grouped,
        CancellationToken token)
    {
        using DbCommand command = Command(connection, SqlServerColumnsSql(chunk.Count));
        for (int i = 0; i < chunk.Count; i++)
        {
            AddParameter(command, "@s" + i.ToString(CultureInfo.InvariantCulture), chunk[i].Schema);
            AddParameter(command, "@n" + i.ToString(CultureInfo.InvariantCulture), chunk[i].Name);
        }

        await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        await ReadColumnRowsAsync(reader, chunk, grouped, token).ConfigureAwait(false);
    }

    private async Task ReadOracleColumnsAsync(
        DbConnection connection,
        IReadOnlyList<SchemaObject> chunk,
        Dictionary<SchemaObject, List<SchemaColumn>> grouped,
        CancellationToken token)
    {
        var pairs = new StringBuilder();
        using DbCommand command = Command(connection, "");
        for (int i = 0; i < chunk.Count; i++)
        {
            if (i > 0)
            {
                pairs.Append(", ");
            }

            string suffix = i.ToString(CultureInfo.InvariantCulture);
            pairs.Append("(:s").Append(suffix).Append(", :n").Append(suffix).Append(')');
            AddParameter(command, "s" + suffix, chunk[i].Schema);
            AddParameter(command, "n" + suffix, chunk[i].Name);
        }

        command.CommandText = "select owner, table_name, column_name, data_type, column_id " +
            "from all_tab_columns where (owner, table_name) in (" + pairs + ") order by owner, table_name, column_id";
        await using DbDataReader reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        await ReadColumnRowsAsync(reader, chunk, grouped, token).ConfigureAwait(false);
    }

    // Rows: schema, object, column, data type, ordinal. A row for an object that was not asked for is ignored.
    private static async Task ReadColumnRowsAsync(
        DbDataReader reader,
        IReadOnlyList<SchemaObject> wanted,
        Dictionary<SchemaObject, List<SchemaColumn>> grouped,
        CancellationToken token)
    {
        var byName = new Dictionary<(string Schema, string Name), SchemaObject>();
        foreach (SchemaObject obj in wanted)
        {
            byName[(obj.Schema, obj.Name)] = obj;
        }

        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            if (!byName.TryGetValue((reader.GetString(0), reader.GetString(1)), out SchemaObject? obj))
            {
                continue;
            }

            if (!grouped.TryGetValue(obj, out List<SchemaColumn>? columns))
            {
                columns = [];
                grouped[obj] = columns;
            }

            columns.Add(new SchemaColumn(
                reader.GetString(2),
                reader.GetString(3),
                Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture)));
        }
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string SqlServerColumnsSql(int count)
    {
        var values = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                values.Append(", ");
            }

            values.Append("(@s").Append(i.ToString(CultureInfo.InvariantCulture))
                .Append(", @n").Append(i.ToString(CultureInfo.InvariantCulture)).Append(')');
        }

        return """
            select s.name as [schema], ob.name as [object], c.name as [column],
                   case
                       when ty.name in ('nvarchar', 'nchar') then ty.name + '(' + case when c.max_length = -1 then 'max' else cast(c.max_length / 2 as varchar(10)) end + ')'
                       when ty.name in ('varchar', 'char', 'varbinary', 'binary') then ty.name + '(' + case when c.max_length = -1 then 'max' else cast(c.max_length as varchar(10)) end + ')'
                       when ty.name in ('decimal', 'numeric') then ty.name + '(' + cast(c.precision as varchar(10)) + ',' + cast(c.scale as varchar(10)) + ')'
                       when ty.name in ('datetime2', 'datetimeoffset', 'time') then ty.name + '(' + cast(c.scale as varchar(10)) + ')'
                       else ty.name
                   end as [type],
                   c.column_id as ordinal
            from (values
            """
            + " " + values + ") as o([schema], [name])"
            + """

            join sys.schemas s on s.name = o.[schema]
            join sys.objects ob on ob.schema_id = s.schema_id and ob.name = o.[name] and ob.type in ('U', 'V')
            join sys.columns c on c.object_id = ob.object_id
            join sys.types ty on ty.user_type_id = c.user_type_id
            order by s.name, ob.name, c.column_id
            """;
    }

    // Catalog rows: sort order, kind (schema, table, view, function or procedure), schema, name. Schemas sort first.
    private const string PostgresCatalogSql = """
        select 0 as sort_order, 'schema' as kind, n.nspname as schema, n.nspname as name
        from pg_catalog.pg_namespace n
        where n.nspname not in ('pg_catalog', 'information_schema')
          and n.nspname not like 'pg\_toast%' and n.nspname not like 'pg\_temp\_%'
        union all
        select * from (
            select 1 as sort_order, o.kind, o.schema, o.name
            from (
                select case when c.relkind in ('v', 'm') then 'view' else 'table' end as kind, n.nspname as schema, c.relname as name
                from pg_catalog.pg_class c
                join pg_catalog.pg_namespace n on n.oid = c.relnamespace
                where c.relkind in ('r', 'p', 'v', 'm', 'f')
                  and n.nspname not in ('pg_catalog', 'information_schema')
                  and n.nspname not like 'pg\_toast%' and n.nspname not like 'pg\_temp\_%'
                union all
                select distinct case when p.prokind = 'p' then 'procedure' else 'function' end, n.nspname, p.proname
                from pg_catalog.pg_proc p
                join pg_catalog.pg_namespace n on n.oid = p.pronamespace
                where n.nspname not in ('pg_catalog', 'information_schema')
                  and n.nspname not like 'pg\_toast%' and n.nspname not like 'pg\_temp\_%'
            ) o
            order by o.schema, o.name
            limit @limit
        ) limited
        order by sort_order, schema, name
        """;

    private const string OracleCatalogSql = """
        select 0 as sort_order, 'schema' as kind, username as schema_name, username as name
        from all_users
        where oracle_maintained = 'N' or username = sys_context('USERENV', 'CURRENT_SCHEMA')
        union all
        select * from (
            select 1 as sort_order, lower(o.object_type) as kind, o.owner as schema_name, o.object_name as name
            from all_objects o
            join all_users u on u.username = o.owner
            where o.object_type in ('TABLE', 'VIEW', 'FUNCTION', 'PROCEDURE')
              and (u.oracle_maintained = 'N' or u.username = sys_context('USERENV', 'CURRENT_SCHEMA'))
            order by o.owner, o.object_name
            fetch first :limit rows only
        )
        order by sort_order, schema_name, name
        """;

    private const string SqlServerCatalogSql = """
        select 0 as sort_order, 'schema' as kind, s.name as [schema], s.name as name
        from sys.schemas s
        where s.name not in ('sys', 'INFORMATION_SCHEMA') and s.schema_id not between 16384 and 16393
        union all
        select * from (
            select top (@limit) 1 as sort_order,
                   case when o.type = 'U' then 'table' when o.type = 'V' then 'view'
                        when o.type in ('P', 'PC') then 'procedure' else 'function' end as kind,
                   s.name as [schema], o.name as name
            from sys.objects o
            join sys.schemas s on s.schema_id = o.schema_id
            where o.type in ('U', 'V', 'P', 'PC', 'FN', 'FS', 'IF', 'TF', 'FT', 'AF')
              and o.is_ms_shipped = 0 and s.name not in ('sys', 'INFORMATION_SCHEMA')
            order by s.name, o.name
        ) limited
        order by sort_order, [schema], name
        """;

    // The objects are two arrays bound as parameters; unnest pairs them up.
    private const string PostgresColumnsSql = """
        select o.schema as schema, o.name as object, a.attname as column_name, format_type(a.atttypid, a.atttypmod) as type,
               a.attnum as ordinal
        from unnest(@schemas, @names) as o(schema, name)
        join pg_catalog.pg_namespace n on n.nspname = o.schema
        join pg_catalog.pg_class c on c.relnamespace = n.oid and c.relname = o.name and c.relkind in ('r', 'p', 'v', 'm', 'f')
        join pg_catalog.pg_attribute a on a.attrelid = c.oid and a.attnum > 0 and not a.attisdropped
        order by o.schema, o.name, a.attnum
        """;
}
