using Dbx.Core.Config;
using Dbx.Core.Providers;

namespace Dbx.Core.Queries;

/// <summary>
/// The queries dbx ships for each provider: listings of tables, views, columns, indexes, routines and sizes. They are
/// SQL templates like a saved query's, so values go through parameters and identifiers through the dialect.
/// </summary>
public static class BuiltInQueries
{
    private static readonly ParameterSpec PostgresSchema = new("schema", ParameterType.Text, true, "public", false);
    private static readonly ParameterSpec PostgresTable = new("table", ParameterType.Text, false, null, false);
    private static readonly ParameterSpec OracleTable = new("table_name", ParameterType.Text, false, null, false);
    private static readonly ParameterSpec SqlServerSchema = new("schema", ParameterType.Text, true, "dbo", false);
    private static readonly ParameterSpec SqlServerTable = new("table", ParameterType.Text, false, null, false);

    private static readonly IReadOnlyList<BuiltInQuery> PostgresQueries =
    [
        new BuiltInQuery(
            "Columns of a table",
            """
            select a.attname as name, format_type(a.atttypid, a.atttypmod) as type, not a.attnotnull as nullable,
                   pg_get_expr(d.adbin, d.adrelid) as "default", a.attnum as ordinal
            from pg_catalog.pg_attribute a
            join pg_catalog.pg_class c on c.oid = a.attrelid
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            left join pg_catalog.pg_attrdef d on d.adrelid = a.attrelid and d.adnum = a.attnum
            where n.nspname = {{@schema}} and c.relname = {{@table}} and a.attnum > 0 and not a.attisdropped
            order by a.attnum
            """,
            [PostgresSchema, PostgresTable]),
        new BuiltInQuery(
            "Functions and procedures",
            """
            select n.nspname as schema, p.proname as name,
                   case p.prokind when 'p' then 'procedure' when 'a' then 'aggregate' when 'w' then 'window' else 'function' end as kind,
                   pg_get_function_identity_arguments(p.oid) as arguments
            from pg_catalog.pg_proc p
            join pg_catalog.pg_namespace n on n.oid = p.pronamespace
            where n.nspname not in ('pg_catalog', 'information_schema')
            order by n.nspname, p.proname, arguments
            """,
            []),
        new BuiltInQuery(
            "Indexes of a table",
            """
            select i.relname as name, pg_get_indexdef(x.indexrelid) as definition, x.indisunique as "unique",
                   x.indisprimary as "primary"
            from pg_catalog.pg_index x
            join pg_catalog.pg_class t on t.oid = x.indrelid
            join pg_catalog.pg_class i on i.oid = x.indexrelid
            join pg_catalog.pg_namespace n on n.oid = t.relnamespace
            where n.nspname = {{@schema}} and t.relname = {{@table}}
            order by i.relname
            """,
            [PostgresSchema, PostgresTable]),
        new BuiltInQuery(
            "Table sizes",
            """
            select n.nspname as schema, c.relname as name, pg_size_pretty(pg_total_relation_size(c.oid)) as total_size,
                   pg_total_relation_size(c.oid) as total_bytes
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p', 'm') and n.nspname not in ('pg_catalog', 'information_schema')
            order by total_bytes desc, schema, name
            """,
            []),
        new BuiltInQuery(
            "Tables",
            """
            select schemaname as schema, tablename as name, tableowner as owner
            from pg_catalog.pg_tables
            where schemaname not in ('pg_catalog', 'information_schema')
            order by schemaname, tablename
            """,
            []),
        new BuiltInQuery(
            "Views",
            """
            select schemaname as schema, viewname as name, viewowner as owner
            from pg_catalog.pg_views
            where schemaname not in ('pg_catalog', 'information_schema')
            order by schemaname, viewname
            """,
            []),
    ];

    private static readonly IReadOnlyList<BuiltInQuery> OracleQueries =
    [
        new BuiltInQuery(
            "Columns of a table",
            """
            select column_name as name, data_type as type, nullable, data_default as "default", column_id as ordinal
            from user_tab_columns
            where table_name = {{@table_name}}
            order by column_id
            """,
            [OracleTable]),
        new BuiltInQuery(
            "Functions and procedures",
            """
            select object_name as name, object_type as kind
            from user_objects
            where object_type in ('FUNCTION', 'PROCEDURE')
            order by object_name, object_type
            """,
            []),
        new BuiltInQuery(
            "Indexes of a table",
            """
            select index_name as name, index_type as kind, uniqueness as "unique"
            from user_indexes
            where table_name = {{@table_name}}
            order by index_name
            """,
            [OracleTable]),
        new BuiltInQuery(
            "Table sizes",
            """
            select segment_name as name, sum(bytes) as table_bytes
            from user_segments
            where segment_type in ('TABLE', 'TABLE PARTITION', 'TABLE SUBPARTITION')
            group by segment_name
            order by table_bytes desc, name
            """,
            []),
        new BuiltInQuery(
            "Tables",
            """
            select table_name as name
            from user_tables
            order by table_name
            """,
            []),
        new BuiltInQuery(
            "Views",
            """
            select view_name as name
            from user_views
            order by view_name
            """,
            []),
    ];

    private static readonly IReadOnlyList<BuiltInQuery> SqlServerQueries =
    [
        new BuiltInQuery(
            "Columns of a table",
            """
            select c.name as name,
                   case
                       when ty.name in ('nvarchar', 'nchar') then ty.name + '(' + case when c.max_length = -1 then 'max' else cast(c.max_length / 2 as varchar(10)) end + ')'
                       when ty.name in ('varchar', 'char', 'varbinary', 'binary') then ty.name + '(' + case when c.max_length = -1 then 'max' else cast(c.max_length as varchar(10)) end + ')'
                       when ty.name in ('decimal', 'numeric') then ty.name + '(' + cast(c.precision as varchar(10)) + ',' + cast(c.scale as varchar(10)) + ')'
                       when ty.name in ('datetime2', 'datetimeoffset', 'time') then ty.name + '(' + cast(c.scale as varchar(10)) + ')'
                       else ty.name
                   end as [type],
                   c.is_nullable as nullable,
                   object_definition(c.default_object_id) as [default],
                   c.column_id as ordinal
            from sys.columns c
            join sys.objects o on o.object_id = c.object_id
            join sys.schemas s on s.schema_id = o.schema_id
            join sys.types ty on ty.user_type_id = c.user_type_id
            where s.name = {{@schema}} and o.name = {{@table}}
            order by c.column_id
            """,
            [SqlServerSchema, SqlServerTable]),
        new BuiltInQuery(
            "Indexes of a table",
            """
            select i.name as name, i.type_desc as kind, i.is_unique as [unique], i.is_primary_key as [primary key]
            from sys.indexes i
            join sys.objects o on o.object_id = i.object_id
            join sys.schemas s on s.schema_id = o.schema_id
            where s.name = {{@schema}} and o.name = {{@table}}
            order by i.index_id
            """,
            [SqlServerSchema, SqlServerTable]),
        new BuiltInQuery(
            "Procedures and functions",
            """
            select s.name as [schema], o.name as name, o.type_desc as kind, o.create_date as created
            from sys.objects o
            join sys.schemas s on s.schema_id = o.schema_id
            where o.type in ('P', 'PC', 'FN', 'FS', 'IF', 'TF', 'FT', 'AF') and o.is_ms_shipped = 0
            order by s.name, o.name
            """,
            []),
        new BuiltInQuery(
            "Table row counts",
            """
            select s.name as [schema], t.name as name, sum(p.rows) as row_count
            from sys.tables t
            join sys.schemas s on s.schema_id = t.schema_id
            join sys.partitions p on p.object_id = t.object_id
            where p.index_id in (0, 1) and t.is_ms_shipped = 0
            group by s.name, t.name
            order by row_count desc, [schema], name
            """,
            []),
        new BuiltInQuery(
            "Tables",
            """
            select s.name as [schema], t.name as name, t.create_date as created
            from sys.tables t
            join sys.schemas s on s.schema_id = t.schema_id
            where t.is_ms_shipped = 0
            order by s.name, t.name
            """,
            []),
        new BuiltInQuery(
            "Views",
            """
            select s.name as [schema], v.name as name, v.create_date as created
            from sys.views v
            join sys.schemas s on s.schema_id = v.schema_id
            where v.is_ms_shipped = 0
            order by s.name, v.name
            """,
            []),
    ];

    /// <summary>
    /// The built-in queries of a provider, ordered by name. Empty for a provider that ships none, such as one without a dialect.
    /// </summary>
    /// <param name="provider">The provider of the connection.</param>
    /// <returns>The queries, in the order of their names.</returns>
    public static IReadOnlyList<BuiltInQuery> For(ProviderInfo provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (string.Equals(provider.InvariantName, KnownProviders.PostgreSql.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return PostgresQueries;
        }

        if (string.Equals(provider.InvariantName, KnownProviders.SqlServer.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return SqlServerQueries;
        }

        if (string.Equals(provider.InvariantName, KnownProviders.Oracle.InvariantName, StringComparison.OrdinalIgnoreCase))
        {
            return OracleQueries;
        }

        return [];
    }
}
