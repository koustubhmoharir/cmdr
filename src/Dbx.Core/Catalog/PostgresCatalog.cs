using System.Data.Common;
using Dbx.Core.Templates;

namespace Dbx.Core.Catalog;

/// <summary>
/// The catalog of a PostgreSQL database, read from the system catalogs. The queries are ported from <c>ckiecho/sqla</c>
/// (<c>ddl_postgres.go</c>, <c>ddl_definition.go</c>) with their filters, joins and server version gates: the columns (with
/// <c>attgenerated</c> from PostgreSQL 12), the primary key, the unique constraints, the indexes and the outgoing foreign keys.
/// Added for dbx: the incoming foreign keys, the check constraints, the view and materialized view definitions, the row estimates
/// and the comments as metadata (<see cref="PostgresComments"/>).
/// </summary>
/// <remarks>
/// The outline shows the column names and expressions. DDL additionally uses native index and constraint definitions.
/// Indexes include those owned by primary, unique and exclusion constraints.
/// </remarks>
public sealed class PostgresCatalog : IObjectCatalog
{
    /// <inheritdoc/>
    public CatalogCapabilities Capabilities =>
        CatalogCapabilities.Metadata | CatalogCapabilities.RowEstimates | CatalogCapabilities.ViewDefinitions | CatalogCapabilities.ColumnSearch;

    /// <inheritdoc/>
    /// <remarks>
    /// One query, limited to the cap plus one row, so the listing says whether the database has more objects without reading them all.
    /// The rows are ordered in SQL, which keeps the cap's first objects; the listing is then sorted as <see cref="GenericCatalog"/> sorts it.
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
    /// Every wanted object contributes its queries to one batch. An object whose table row is missing is absent from the result.
    /// Objects without a schema are absent too: a PostgreSQL relation always has one.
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

        int? major = CatalogServerVersion.MajorOf(connection.ServerVersion);
        var queries = new List<CatalogQuery>();
        foreach (ObjectReads read in reads)
        {
            queries.AddRange(read.Queries(major));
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
    /// One query. The pattern is <see cref="PostgresDialect"/>'s contains pattern for the text (wildcards escaped), bound as a parameter;
    /// a column matches on its name or its comment as stored, ignoring case (<c>ilike</c>). The objects are the listing's, so the
    /// system schemas and the temporary schemas are left out.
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

        string pattern = PostgresDialect.Instance.MakeLikePattern(text, LikePattern.Contains, quotesAndEscapeChar: false);
        var columns = new Dictionary<CatalogObjectRef, List<string>>();
        var query = new CatalogQuery(
            ColumnSearchSql,
            [("pattern", pattern), ("cap", objectCap + 1L)],
            (reader, cancellation) => ReadColumnMatchesAsync(reader, columns, cancellation));
        await CatalogBatch.RunAsync(connection, [query], token).ConfigureAwait(false);
        return CatalogColumnSearch.Of(columns, objectCap);
    }

    /// <summary>The kind of a relation, from its <c>pg_class.relkind</c>.</summary>
    /// <param name="relkind">The relation kind: r, p, v, m or f.</param>
    /// <exception cref="InvalidOperationException"><paramref name="relkind"/> is none the listing asks for.</exception>
    internal static CatalogObjectKind KindOf(string relkind) => relkind switch
    {
        "r" => CatalogObjectKind.Table,
        "p" => CatalogObjectKind.PartitionedTable,
        "v" => CatalogObjectKind.View,
        "m" => CatalogObjectKind.MaterializedView,
        "f" => CatalogObjectKind.ForeignTable,
        _ => throw new InvalidOperationException("the listing query gave a relation kind it does not ask for: " + relkind),
    };

    /// <summary>
    /// The word of a foreign key action, from <c>confupdtype</c> or <c>confdeltype</c>: <c>a</c> NO ACTION, <c>r</c> RESTRICT,
    /// <c>c</c> CASCADE, <c>n</c> SET NULL, <c>d</c> SET DEFAULT. Null for any other code.
    /// </summary>
    /// <param name="code">The one-letter code.</param>
    internal static string? ActionWord(string code) => code switch
    {
        "a" => "NO ACTION",
        "r" => "RESTRICT",
        "c" => "CASCADE",
        "n" => "SET NULL",
        "d" => "SET DEFAULT",
        _ => null,
    };

    /// <summary>
    /// How a column's value is generated: <c>identity always</c> or <c>identity by default</c> for an identity column (<c>attidentity</c>
    /// a or d), <c>generated: expression</c> for a stored generated column, and null otherwise. A serial column is only a default
    /// (<c>nextval</c>), so it has no generation.
    /// </summary>
    /// <param name="identity">The <c>attidentity</c> code: a, d, or empty.</param>
    /// <param name="generated">Whether the column is generated (<c>attgenerated</c> is set).</param>
    /// <param name="expression">The generation expression; null when the column is not generated.</param>
    internal static string? GenerationOf(string identity, bool generated, string? expression)
    {
        if (identity == "a")
        {
            return "identity always";
        }

        if (identity == "d")
        {
            return "identity by default";
        }

        if (!generated)
        {
            return null;
        }

        return expression is null ? "generated" : "generated: " + expression;
    }

    /// <summary>
    /// The generated-column part of the column query. <c>attgenerated</c> exists from PostgreSQL 12; an older server, and a server whose
    /// version is unknown, have no generated column, so the oldest form is used (as sqla does for 11).
    /// </summary>
    /// <param name="major">The server's major version; null when unknown.</param>
    private static string GeneratedSelect(int? major) => major is null or < 12
        ? "false as is_generated, null::text as generation_expression"
        : """
          (a.attgenerated <> '') as is_generated,
          case when a.attgenerated <> '' then pg_get_expr(d.adbin, d.adrelid) end as generation_expression
          """;

    /// <summary>
    /// The column query of sqla's <c>pgColumnsQuery</c>, minus the type codes and the base type that the model does not need. The
    /// collation is shown only when it differs from the type's default, so that a text column is not labelled <c>default</c>.
    /// </summary>
    /// <param name="major">The server's major version; null when unknown.</param>
    private static string ColumnsSql(int? major) => $$"""
        select a.attname as column_name,
               not a.attnotnull as is_nullable,
               pg_get_expr(d.adbin, d.adrelid) as column_default,
               format_type(a.atttypid, a.atttypmod) as native_type,
               a.attidentity::text as identity,
               case when a.attcollation <> t.typcollation then co.collname end as collation_name,
               col_description(c.oid, a.attnum) as comment,
               {{GeneratedSelect(major)}},
               {{(major >= 18 ? "a.attgenerated = 'v'" : "false")}} as is_virtual,
               case when a.attcollation <> t.typcollation then format('%I.%I', cn.nspname, co.collname) end,
               case when seq.seqrelid is not null then format('%I.%I', n.nspname, sc.relname) end,
               case when seq.seqrelid is not null then
                   (case when a.attidentity = '' then 'as ' || format_type(seq.seqtypid, null) || ' ' else '' end)
                   || format('start with %s increment by %s minvalue %s maxvalue %s cache %s %s',
                       seq.seqstart, seq.seqincrement, seq.seqmin, seq.seqmax, seq.seqcache,
                       case when seq.seqcycle then 'cycle' else 'no cycle' end)
               end
        from pg_catalog.pg_class c
        join pg_catalog.pg_namespace n on n.oid = c.relnamespace
        join pg_catalog.pg_attribute a on a.attrelid = c.oid
        join pg_catalog.pg_type t on a.atttypid = t.oid
        left join pg_catalog.pg_attrdef d on a.attrelid = d.adrelid and a.attnum = d.adnum
        left join pg_catalog.pg_collation co on co.oid = a.attcollation
        left join pg_catalog.pg_namespace cn on cn.oid = co.collnamespace
        left join pg_catalog.pg_sequence seq on seq.seqrelid =
            case when a.attidentity <> '' or d.adbin is not null
                 then pg_get_serial_sequence(format('%I.%I', n.nspname, c.relname), a.attname)::regclass end
        left join pg_catalog.pg_class sc on sc.oid = seq.seqrelid
        where n.nspname = @schema and c.relname = @name and c.relkind in ('r', 'p', 'v', 'm', 'f')
          and a.attnum > 0 and not a.attisdropped
        order by a.attnum
        """;

    /// <summary>
    /// The listing query: the relations of the user's schemas, with their comment and row estimate. Partitions are listed too. The
    /// estimate of a partitioned table is the sum over its partitions that have been analysed (<c>reltuples</c> is -1 when not); a
    /// partition of a partition is not summed, as it has no estimate of its own. Ordering: schema, then name, ignoring case, then
    /// ordinal; ASCII ordering in SQL is the same as the listing's, and the listing sorts the rows it read again in the same order.
    /// </summary>
    private const string ListSql = """
        select n.nspname as schema_name,
               c.relname as object_name,
               c.relkind::text as kind,
               obj_description(c.oid, 'pg_class') as comment,
               case
                   when c.relkind in ('r', 'm') and c.reltuples >= 0 then round(c.reltuples)::bigint
                   when c.relkind = 'p' then (
                       select round(sum(pc.reltuples))::bigint
                       from pg_catalog.pg_inherits i
                       join pg_catalog.pg_class pc on pc.oid = i.inhrelid
                       where i.inhparent = c.oid and pc.reltuples >= 0)
               end as row_estimate
        from pg_catalog.pg_class c
        join pg_catalog.pg_namespace n on n.oid = c.relnamespace
        where c.relkind in ('r', 'p', 'v', 'm', 'f')
          and n.nspname not in ('pg_catalog', 'information_schema')
          and n.nspname not like 'pg\_toast%' and n.nspname not like 'pg\_temp\_%'
        order by upper(n.nspname) collate "C", n.nspname collate "C", upper(c.relname) collate "C", c.relname collate "C"
        limit @cap
        """;

    /// <summary>
    /// The column search. The inner query picks the listing's relations that have a matching column, in the listing's order, up to the cap
    /// plus one (the same ordering as <see cref="ListSql"/>); the outer query gives their matching columns in ordinal order. A column
    /// matches on its name or its comment, both compared with <c>ilike</c> against the bound <c>@pattern</c>, which escapes the wildcards
    /// with a backslash.
    /// </summary>
    private const string ColumnSearchSql = """
        select o.schema_name, o.object_name, o.relkind::text, a.attname::text
        from (
            select n.nspname as schema_name, c.relname as object_name, c.oid, c.relkind
            from pg_catalog.pg_class c
            join pg_catalog.pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p', 'v', 'm', 'f')
              and n.nspname not in ('pg_catalog', 'information_schema')
              and n.nspname not like 'pg\_toast%' and n.nspname not like 'pg\_temp\_%'
              and exists (
                  select 1
                  from pg_catalog.pg_attribute m
                  where m.attrelid = c.oid and m.attnum > 0 and not m.attisdropped
                    and (m.attname::text ilike @pattern escape '\' or col_description(c.oid, m.attnum) ilike @pattern escape '\'))
            order by upper(n.nspname) collate "C", n.nspname collate "C", upper(c.relname) collate "C", c.relname collate "C"
            limit @cap
        ) o
        join pg_catalog.pg_attribute a on a.attrelid = o.oid and a.attnum > 0 and not a.attisdropped
        where a.attname::text ilike @pattern escape '\' or col_description(o.oid, a.attnum) ilike @pattern escape '\'
        order by o.oid, a.attnum
        """;

    /// <summary>The table row: its kind and its comment. Its absence means the object is not in the database.</summary>
    private const string TableSql = """
        select c.relkind::text, obj_description(c.oid, 'pg_class'),
               c.relkind <> 'r' or c.relpersistence <> 'p' or c.relispartition
               or exists (select 1 from pg_catalog.pg_inherits h where h.inhrelid = c.oid or h.inhparent = c.oid)
               or exists (select 1 from pg_catalog.pg_constraint k where k.conrelid = c.oid and k.contype = 'x')
        from pg_catalog.pg_class c
        join pg_catalog.pg_namespace n on n.oid = c.relnamespace
        where n.nspname = @schema and c.relname = @name and c.relkind in ('r', 'p', 'v', 'm', 'f')
        """;

    /// <summary>sqla's <c>pgPrimaryKeyQuery</c>, with the constraint's columns in key order.</summary>
    private const string PrimaryKeySql = """
        select c.conname, a.attname, pg_get_constraintdef(c.oid)
        from pg_catalog.pg_constraint c
        join pg_catalog.pg_class t on c.conrelid = t.oid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        cross join lateral unnest(c.conkey) with ordinality as uc(attnum, ord)
        join pg_catalog.pg_attribute a on a.attrelid = t.oid and a.attnum = uc.attnum
        where c.contype = 'p' and n.nspname = @schema and t.relname = @name
        order by c.conname, uc.ord
        """;

    /// <summary>
    /// sqla's <c>pgUniqueConstraintsQuery</c>, without the join to <c>pg_index</c> that only the NULLS NOT DISTINCT flag needed.
    /// </summary>
    private const string UniqueSql = """
        select c.conname, a.attname, pg_get_constraintdef(c.oid)
        from pg_catalog.pg_constraint c
        join pg_catalog.pg_class t on c.conrelid = t.oid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        cross join lateral unnest(c.conkey) with ordinality as uc(attnum, ord)
        join pg_catalog.pg_attribute a on a.attrelid = t.oid and a.attnum = uc.attnum
        where c.contype = 'u' and n.nspname = @schema and t.relname = @name
        order by c.conname, uc.ord
        """;

    /// <summary>
    /// sqla's <c>pgIndexesQuery</c>, with the access method added (the index kind). The expression of an expression column is its text
    /// (<c>pg_get_indexdef</c>); INCLUDE columns are not key columns and have no option, so the sort order is read for key columns only.
    /// Unlike sqla, the indexes that back the primary key and the unique constraints are listed too, flagged primary and unique: the
    /// viewer shows every index of the table, and the keys list the constraints themselves.
    /// </summary>
    private const string IndexesSql = """
        select i.relname as index_name,
               am.amname as access_method,
               case when uc.attnum = 0 then pg_get_indexdef(ix.indexrelid, uc.ord::int, true)
                    else coalesce(a.attname, '') end as column_name,
               (uc.ord <= ix.indnkeyatts) as is_key,
               coalesce((uo.opt::int & 1) = 1, false) as is_desc,
               ix.indisunique,
               ix.indisvalid,
               pg_get_expr(ix.indpred, ix.indrelid) as filter_expr,
               ix.indisprimary,
               case when uc.ord = 1 then pg_get_indexdef(ix.indexrelid) end as create_sql,
               uc.ord = 1 and exists (select 1 from pg_catalog.pg_constraint c
                                     where c.conindid = ix.indexrelid and c.contype in ('p', 'u', 'x')) as constraint_backed
        from pg_catalog.pg_index ix
        join pg_catalog.pg_class i on i.oid = ix.indexrelid
        join pg_catalog.pg_class t on t.oid = ix.indrelid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        join pg_catalog.pg_am am on am.oid = i.relam
        cross join lateral unnest(ix.indkey) with ordinality as uc(attnum, ord)
        left join lateral unnest(ix.indoption) with ordinality as uo(opt, ord) on uo.ord = uc.ord
        left join pg_catalog.pg_attribute a on a.attrelid = t.oid and a.attnum = uc.attnum
        where n.nspname = @schema and t.relname = @name
        order by i.relname, uc.ord
        """;

    /// <summary>
    /// sqla's <c>getForeignKeys</c>: the outgoing keys of the table, with the referenced table in its own schema. Each row is one column.
    /// </summary>
    private const string ForeignKeysSql = """
        select c.conname, a.attname, nr.nspname, cr.relname, ar.attname, c.confupdtype::text, c.confdeltype::text,
               pg_get_constraintdef(c.oid)
        from pg_catalog.pg_constraint c
        join pg_catalog.pg_class t on c.conrelid = t.oid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        join pg_catalog.pg_class cr on c.confrelid = cr.oid
        join pg_catalog.pg_namespace nr on cr.relnamespace = nr.oid
        cross join lateral unnest(c.conkey) with ordinality as uc(attnum, ord)
        join pg_catalog.pg_attribute a on a.attrelid = t.oid and a.attnum = uc.attnum
        join pg_catalog.pg_attribute ar on ar.attrelid = cr.oid and ar.attnum = c.confkey[uc.ord]
        where c.contype = 'f' and n.nspname = @schema and t.relname = @name
        order by c.conname, uc.ord
        """;

    /// <summary>
    /// The incoming keys: foreign keys of other tables that reference this one. The same fields as <see cref="ForeignKeysSql"/>, with the
    /// other table on the referencing side: its name and schema are the fields that the outgoing query gives for the referenced table,
    /// and this table's columns are the referenced columns.
    /// </summary>
    private const string IncomingForeignKeysSql = """
        select c.conname, a.attname, n.nspname, t.relname, ar.attname, c.confupdtype::text, c.confdeltype::text
        from pg_catalog.pg_constraint c
        join pg_catalog.pg_class cr on c.confrelid = cr.oid
        join pg_catalog.pg_namespace nr on cr.relnamespace = nr.oid
        join pg_catalog.pg_class t on c.conrelid = t.oid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        cross join lateral unnest(c.conkey) with ordinality as uc(attnum, ord)
        join pg_catalog.pg_attribute a on a.attrelid = t.oid and a.attnum = uc.attnum
        join pg_catalog.pg_attribute ar on ar.attrelid = cr.oid and ar.attnum = c.confkey[uc.ord]
        where c.contype = 'f' and nr.nspname = @schema and cr.relname = @name
        order by n.nspname, t.relname, c.conname, uc.ord
        """;

    /// <summary>The check constraints. Their definition is <c>pg_get_constraintdef</c>, which gives the CHECK keyword and the expression.</summary>
    private const string ChecksSql = """
        select c.conname, pg_get_constraintdef(c.oid)
        from pg_catalog.pg_constraint c
        join pg_catalog.pg_class t on c.conrelid = t.oid
        join pg_catalog.pg_namespace n on t.relnamespace = n.oid
        where c.contype = 'c' and n.nspname = @schema and t.relname = @name
        order by c.conname
        """;

    /// <summary>The definition of a view or materialized view, pretty-printed. Tables have none, so the query returns no row for them.</summary>
    private const string DefinitionSql = """
        select pg_get_viewdef(c.oid, true)
        from pg_catalog.pg_class c
        join pg_catalog.pg_namespace n on n.oid = c.relnamespace
        where n.nspname = @schema and c.relname = @name and c.relkind in ('v', 'm')
        """;

    /// <summary>The text of a column that may be NULL; null for NULL.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The column's position.</param>
    private static string? Text(DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    /// <summary>Reads the listing rows into <paramref name="found"/>: schema, name, relation kind, comment, row estimate.</summary>
    /// <param name="reader">The reader of the listing query.</param>
    /// <param name="found">The objects read so far.</param>
    /// <param name="token">Cancels the read.</param>
    private static async Task ReadListingAsync(DbDataReader reader, List<CatalogObject> found, CancellationToken token)
    {
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            var reference = new CatalogObjectRef(reader.GetString(0), reader.GetString(1));
            long? estimate = reader.IsDBNull(4) ? null : reader.GetInt64(4);
            found.Add(new CatalogObject(reference, KindOf(reader.GetString(2)), PostgresComments.Parse(Text(reader, 3)), estimate));
        }
    }

    /// <summary>Reads the column search rows into <paramref name="columns"/>: schema, name, relation kind, then one matching column per row.</summary>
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

    /// <summary>The queries of one object, and what they read: the details are assembled from the results once the batch has run.</summary>
    private sealed class ObjectReads
    {
        /// <summary>The columns, in ordinal order.</summary>
        private readonly List<CatalogColumn> columns = [];

        /// <summary>The indexes, by name.</summary>
        private readonly List<CatalogIndex> indexes = [];

        /// <summary>The keys and checks, in the order of their queries: primary key, unique, outgoing foreign keys, incoming, checks.</summary>
        private readonly List<CatalogKey> keys = [];

        /// <summary>True when the table query found the object.</summary>
        private bool found;
        private bool unsupportedTable;

        /// <summary>The object's comment, as stored.</summary>
        private string? comment;

        /// <summary>The view or materialized view definition; null for a table.</summary>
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
        /// <param name="major">The server's major version; null when unknown.</param>
        public IReadOnlyList<CatalogQuery> Queries(int? major) =>
        [
            new CatalogQuery(TableSql, Parameters(), ReadTableAsync),
            new CatalogQuery(ColumnsSql(major), Parameters(), ReadColumnsAsync),
            new CatalogQuery(PrimaryKeySql, Parameters(), (reader, token) => ReadConstraintsAsync(reader, token, CatalogKeyKind.PrimaryKey)),
            new CatalogQuery(UniqueSql, Parameters(), (reader, token) => ReadConstraintsAsync(reader, token, CatalogKeyKind.Unique)),
            new CatalogQuery(IndexesSql, Parameters(), ReadIndexesAsync),
            new CatalogQuery(ForeignKeysSql, Parameters(), (reader, token) => ReadForeignKeysAsync(reader, token, incoming: false)),
            new CatalogQuery(IncomingForeignKeysSql, Parameters(), (reader, token) => ReadForeignKeysAsync(reader, token, incoming: true)),
            new CatalogQuery(ChecksSql, Parameters(), ReadChecksAsync),
            new CatalogQuery(DefinitionSql, Parameters(), ReadDefinitionAsync),
        ];

        /// <summary>The details read, or null when the object is not in the database.</summary>
        public CatalogDetails? Details() => found
            ? new CatalogDetails(Ref, PostgresComments.Parse(comment), columns, indexes, keys, definition)
            {
                TableDdlUnavailable = unsupportedTable ? "Only ordinary permanent tables without inheritance or exclusion constraints can be recreated." : null,
            }
            : null;

        /// <summary>The parameters of every query of the object: its schema and its name.</summary>
        private IReadOnlyList<(string Name, object? Value)> Parameters() => [("schema", Ref.Schema), ("name", Ref.Name)];

        /// <summary>Reads the table row. Every other query returns rows only for an object that exists.</summary>
        /// <param name="reader">The reader of the table query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadTableAsync(DbDataReader reader, CancellationToken token)
        {
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                found = true;
                comment = Text(reader, 1);
                unsupportedTable = reader.GetBoolean(2);
            }
        }

        /// <summary>Reads the columns. Ordinals are counted over the rows that remain (dropped columns are gone), from 1.</summary>
        /// <param name="reader">The reader of the column query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadColumnsAsync(DbDataReader reader, CancellationToken token)
        {
            int position = 0;
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                position++;
                bool generated = reader.GetBoolean(7);
                string? defaultText = Text(reader, 2);
                columns.Add(new CatalogColumn(
                    position,
                    reader.GetString(0),
                    reader.GetString(3),
                    reader.GetBoolean(1),
                    generated ? null : defaultText,
                    GenerationOf(reader.GetString(4), generated, Text(reader, 8)),
                    Text(reader, 5),
                    PostgresComments.Parse(Text(reader, 6)))
                {
                    Virtual = reader.GetBoolean(9),
                    CollationSql = Text(reader, 10),
                    OwnedSequence = Text(reader, 11) is { } sequence ? (sequence, reader.GetString(12)) : null,
                });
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
            var definitions = new Dictionary<string, string>(StringComparer.Ordinal);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                string name = reader.GetString(0);
                if (!byName.TryGetValue(name, out List<string>? columnNames))
                {
                    columnNames = [];
                    byName[name] = columnNames;
                    definitions[name] = reader.GetString(2);
                    names.Add(name);
                }

                columnNames.Add(reader.GetString(1));
            }

            foreach (string name in names)
            {
                keys.Add(new CatalogKey(name, kind, byName[name], null, [], null, null, null, false) { ConstraintSql = definitions[name] });
            }
        }

        /// <summary>
        /// Reads the indexes. Rows: index name, access method, column (or expression), is key, descending, unique, valid, filter. The
        /// rows are grouped by index name, in the query's order.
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
                    index = new IndexRows(name, reader.GetString(1), reader.GetBoolean(5), !reader.GetBoolean(6), Text(reader, 7), reader.GetBoolean(8), reader.GetString(9), reader.GetBoolean(10));
                    byName[name] = index;
                    names.Add(name);
                }

                string column = reader.GetString(2);
                if (reader.GetBoolean(3))
                {
                    index.Columns.Add(new CatalogIndexColumn(column, reader.GetBoolean(4)));
                }
                else
                {
                    index.Includes.Add(column);
                }
            }

            foreach (string name in names)
            {
                IndexRows index = byName[name];
                indexes.Add(new CatalogIndex(index.Name, index.Kind, index.Unique, index.Primary, index.Columns, index.Includes, index.Filter, index.Disabled)
                {
                    CreateSql = index.CreateSql,
                    ConstraintBacked = index.ConstraintBacked,
                });
            }
        }

        /// <summary>
        /// Reads the foreign keys, outgoing or incoming. Rows: constraint name, the constraint's column (on the referencing table), the other
        /// table's schema and name, the referenced column, update and delete codes. Rows are grouped by constraint and other table.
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
                        ActionWord(reader.GetString(5)),
                        ActionWord(reader.GetString(6))) { ConstraintSql = incoming ? null : reader.GetString(7) };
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
                    incoming) { ConstraintSql = foreignKey.ConstraintSql });
            }
        }

        /// <summary>Reads the check constraints: name and definition.</summary>
        /// <param name="reader">The reader of the check query.</param>
        /// <param name="token">Cancels the read.</param>
        private async Task ReadChecksAsync(DbDataReader reader, CancellationToken token)
        {
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                keys.Add(new CatalogKey(reader.GetString(0), CatalogKeyKind.Check, [], null, [], null, null, reader.GetString(1), false));
            }
        }

        /// <summary>Reads the view or materialized view definition, if the object has one.</summary>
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
        /// <param name="kind">The access method's name.</param>
        /// <param name="unique">Whether the index is unique.</param>
        /// <param name="disabled">Whether the index is not valid.</param>
        /// <param name="filter">The predicate of a partial index; null when there is none.</param>
        /// <param name="primary">Whether the index backs the primary key.</param>
        /// <param name="createSql">The native CREATE INDEX statement.</param>
        /// <param name="constraintBacked">Whether a constraint owns the index.</param>
        private sealed class IndexRows(string name, string kind, bool unique, bool disabled, string? filter, bool primary, string createSql, bool constraintBacked)
        {
            /// <summary>Whether the index backs the primary key.</summary>
            public bool Primary { get; } = primary;

            /// <summary>The native CREATE INDEX statement.</summary>
            public string CreateSql { get; } = createSql;

            /// <summary>Whether a constraint owns the index.</summary>
            public bool ConstraintBacked { get; } = constraintBacked;

            /// <summary>The index's name.</summary>
            public string Name { get; } = name;

            /// <summary>The access method's name.</summary>
            public string Kind { get; } = kind;

            /// <summary>Whether the index is unique.</summary>
            public bool Unique { get; } = unique;

            /// <summary>Whether the index is not valid.</summary>
            public bool Disabled { get; } = disabled;

            /// <summary>The predicate of a partial index; null when there is none.</summary>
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

            /// <summary>Preserve match type, deferrability and validation of outgoing keys.</summary>
            public string? ConstraintSql { get; init; }

            /// <summary>The update action's word; null when unknown.</summary>
            public string? OnUpdate { get; } = onUpdate;

            /// <summary>The delete action's word; null when unknown.</summary>
            public string? OnDelete { get; } = onDelete;

            /// <summary>The constraint's columns, in order.</summary>
            public List<string> Columns { get; } = [];

            /// <summary>The referenced columns, in order: on the other table for an outgoing key, on this table for an incoming one.</summary>
            public List<string> ReferencedColumns { get; } = [];
        }
    }
}
