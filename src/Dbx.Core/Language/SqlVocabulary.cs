using Dbx.Core.Templates;

namespace Dbx.Core.Language;

/// <summary>
/// The words of one SQL dialect that the editor knows: its keywords, its built-in functions and its type names. The lists are lower
/// case, sorted ordinally and distinct, and they are disjoint: a word that two lists name is kept in the first of them (keywords, then
/// functions, then types). They serve the highlighting and, later, the completion, and they hold no Terminal.Gui.
/// </summary>
/// <remarks>
/// Keywords are the dialect's reserved words and the statement words of everyday use. Words that are non-reserved and common as column
/// names (<c>name</c>, <c>type</c>, <c>value</c>, <c>id</c>, <c>status</c>, <c>data</c>, <c>description</c>, and <c>date</c>, <c>time</c>,
/// <c>text</c> among the types) are left out, so that a column of that name is not coloured as a keyword or a type. Conversion and
/// null-handling functions (<c>coalesce</c>, <c>nullif</c>, <c>convert</c>, <c>cast</c>) are functions, not keywords.
/// </remarks>
public sealed class SqlVocabulary
{
    private static readonly string[] SqlServerKeywords =
    [
        "add", "all", "alter", "and", "any", "apply", "as", "asc", "authorization", "backup", "begin", "between", "break", "browse", "bulk",
        "by", "cascade", "case", "catch", "check", "checkpoint", "close", "clustered", "collate", "column", "commit", "compute", "constraint",
        "contains", "containstable", "continue", "create", "cross", "current", "current_date", "current_time", "current_timestamp",
        "current_user", "cursor", "database", "dbcc", "deallocate", "declare", "default", "delete", "deny", "desc", "disk", "distinct",
        "distributed", "drop", "dump", "else", "end", "errlvl", "escape", "except", "exec", "execute", "exists", "exit", "external", "fetch",
        "file", "fillfactor", "for", "foreign", "freetext", "freetexttable", "from", "full", "function", "goto", "grant", "group", "having",
        "holdlock", "identity", "identity_insert", "identitycol", "if", "in", "index", "inner", "insert", "intersect", "into", "is", "join",
        "key", "kill", "left", "like", "lineno", "load", "merge", "national", "nocheck", "nonclustered", "not", "null", "of", "off", "offsets",
        "on", "open", "opendatasource", "openquery", "openrowset", "openxml", "option", "or", "order", "outer", "over", "percent", "pivot",
        "plan", "primary", "print", "proc", "procedure", "public", "raiserror", "read", "readtext", "reconfigure", "references", "replication",
        "restore", "restrict", "return", "revert", "revoke", "right", "rollback", "rowcount", "rowguidcol", "rule", "save", "schema",
        "securityaudit", "select", "semantickeytophrasetable", "semanticsimilaritydetailstable", "semanticsimilaritytable", "session_user",
        "set", "setuser", "shutdown", "some", "statistics", "system_user", "table", "tablesample", "textsize", "then", "throw", "to", "top",
        "tran", "transaction", "trigger", "truncate", "try", "tsequal", "union", "unique", "unpivot", "update", "updatetext", "use", "user",
        "values", "view", "waitfor", "when", "where", "while", "with", "within", "writetext", "output",

        // Everyday statement words that T-SQL does not reserve: paging, window frames, MERGE, TOP WITH TIES, sequences, routines and
        // table hints.
        "after", "before", "cycle", "first", "following", "increment", "instead", "isolation", "last", "level", "matched", "maxrecursion",
        "next", "nocount", "nolock", "offset", "only", "partition", "preceding", "range", "readonly", "recompile", "returns", "row", "rows",
        "sequence", "ties", "unbounded", "xact_abort", "at", "zone",
    ];

    private static readonly string[] SqlServerFunctions =
    [
        "abs", "acos", "approx_count_distinct", "ascii", "asin", "atan", "atn2", "avg", "ceiling", "charindex", "choose", "concat",
        "concat_ws", "cos", "cot", "count", "count_big", "cume_dist", "datalength", "datediff", "datediff_big", "dateadd", "datefromparts",
        "datename", "datepart", "datetime2fromparts", "datetimefromparts", "datetimeoffsetfromparts", "day", "degrees", "dense_rank",
        "difference", "eomonth", "exp", "first_value", "floor", "format", "getdate", "getutcdate", "grouping", "grouping_id", "host_name",
        "iif", "isdate", "isjson", "isnull", "json_modify", "json_query", "json_value", "lag", "last_value", "lead", "len", "log", "log10",
        "lower", "ltrim", "max", "min", "month", "newid", "newsequentialid", "ntile", "object_id", "object_name", "openjson", "patindex",
        "percent_rank", "percentile_cont", "percentile_disc", "pi", "power", "quotename", "radians", "rand", "rank", "replace", "replicate",
        "reverse", "round", "row_number", "rtrim", "scope_identity", "sign", "sin", "soundex", "space", "sqrt", "square", "stdev", "stdevp",
        "str", "string_agg", "string_split", "stuff", "substring", "sum", "suser_name", "sysdatetime", "sysdatetimeoffset",
        "sysutcdatetime", "tan", "timefromparts", "translate", "trim", "try_cast", "try_convert", "try_parse", "unicode", "upper",
        "user_name", "var", "varp", "year", "parse", "cast", "convert", "coalesce", "nullif", "db_name", "error_message", "error_number",
        "error_severity", "isnumeric", "app_name", "col_name", "compress", "date_bucket", "datetrunc", "decompress", "error_line",
        "error_procedure", "error_state", "generate_series", "greatest", "json_array", "json_object", "least", "object_schema_name",
        "original_login", "schema_name", "string_escape", "suser_sname", "type_name", "xact_state",
    ];

    private static readonly string[] SqlServerTypes =
    [
        "bigint", "binary", "bit", "char", "datetime", "datetime2", "datetimeoffset", "decimal", "float", "geography", "geometry",
        "hierarchyid", "int", "money", "nchar", "ntext", "numeric", "nvarchar", "real", "rowversion", "smalldatetime", "smallint",
        "smallmoney", "sql_variant", "tinyint", "uniqueidentifier", "varbinary", "varchar", "xml", "image", "sysname",
    ];

    private static readonly string[] PostgreSqlKeywords =
    [
        "all", "analyse", "analyze", "and", "any", "array", "as", "asc", "asymmetric", "begin", "both", "case", "check", "collate", "column",
        "commit", "constraint", "create", "cross", "current_catalog", "current_date", "current_role", "current_time", "current_timestamp",
        "current_user", "deferrable", "delete", "desc", "distinct", "do", "else", "end", "except", "exclude", "exists", "false", "fetch",
        "filter", "for", "foreign", "from", "full", "grant", "group", "groups", "having", "if", "ilike", "in", "inner", "insert", "intersect",
        "into", "is", "isnull", "join", "lateral", "leading", "left", "like", "limit", "localtime", "localtimestamp", "natural", "not",
        "notnull", "null", "offset", "on", "only", "or", "order", "outer", "over", "partition", "placing", "primary", "range", "recursive",
        "references", "returning", "right", "rollback", "rows", "select", "session_user", "set", "similar", "some", "symmetric", "table",
        "then", "to", "trailing", "true", "union", "unique", "update", "user", "using", "values", "variadic", "when", "where", "window", "with",
        "language", "returns", "conflict", "nothing", "between", "alter", "drop", "truncate", "explain", "vacuum", "lock", "procedure",
        "function", "call", "perform", "savepoint",

        // Everyday statement words that PostgreSQL does not reserve (or reserves only as function or type names): GROUP BY and ORDER BY,
        // DDL, routines and PL/pgSQL, window frames, transactions and maintenance.
        "add", "after", "at", "authorization", "before", "by", "cascade", "cluster", "concurrently", "copy", "cycle", "deallocate",
        "declare", "default", "definer", "domain", "each", "elsif", "exception", "execute", "extension", "first", "following", "freeze",
        "immutable", "increment", "index", "instead", "isolation", "key", "last", "level", "loop", "materialized", "nulls", "overlaps",
        "owner", "preceding", "prepare", "raise", "refresh", "reindex", "rename", "restrict", "return", "revoke", "row", "schema",
        "security", "sequence", "show", "stable", "start", "strict", "temp", "temporary", "tablesample", "ties", "transaction", "trigger",
        "unbounded", "unlogged", "verbose", "view", "volatile", "zone",
    ];

    private static readonly string[] PostgreSqlFunctions =
    [
        "abs", "age", "array_agg", "array_append", "array_cat", "array_length", "array_lower", "array_to_string", "array_upper", "avg",
        "bit_length", "bool_and", "bool_or", "btrim", "cardinality", "cbrt", "ceil", "ceiling", "char_length", "clock_timestamp", "coalesce",
        "concat", "concat_ws", "cos", "count", "cume_dist", "currval", "current_database", "current_schema", "current_setting", "date_part",
        "date_trunc", "dense_rank", "div", "every", "exp", "first_value", "floor", "format", "gen_random_uuid", "generate_series",
        "greatest", "gcd", "jsonb_array_length", "jsonb_build_array", "jsonb_build_object", "jsonb_extract_path",
        "jsonb_extract_path_text", "jsonb_insert", "jsonb_object_agg", "jsonb_set", "jsonb_typeof", "json_agg", "json_array_length",
        "json_build_array", "json_build_object", "json_extract_path", "json_extract_path_text", "json_object_agg", "json_typeof", "lag",
        "last_value", "lastval", "lcm", "lead", "least", "length", "ln", "log", "lower", "lpad", "ltrim", "make_date",
        "make_interval", "make_timestamp", "make_timestamptz", "max", "min", "mod", "now", "nextval", "nth_value", "ntile", "octet_length",
        "overlay", "percent_rank", "pg_sleep", "pg_typeof", "pi", "position", "power", "radians", "random", "rank", "regexp_match",
        "regexp_matches", "regexp_replace", "regexp_split_to_array", "regexp_split_to_table", "repeat", "replace", "reverse",
        "round", "row_number", "rpad", "rtrim", "setval", "sign", "sin", "split_part", "sqrt", "statement_timestamp", "stddev", "string_agg",
        "string_to_array", "strpos", "substr", "substring", "sum", "tan", "timeofday", "to_char", "to_date", "to_json", "to_jsonb",
        "to_number", "to_timestamp", "transaction_timestamp", "trim", "trunc", "unnest", "upper", "variance", "version", "gen_random_uuid",
        "initcap", "justify_days", "to_regclass", "cast", "nullif", "extract", "array_position", "array_remove", "array_to_json", "ascii",
        "bit_and", "bit_or", "chr", "corr", "decode", "encode", "format_type", "json_array_elements", "json_each", "json_object_keys",
        "jsonb_agg", "jsonb_array_elements", "jsonb_each", "jsonb_object_keys", "jsonb_pretty", "jsonb_strip_nulls", "md5",
        "percentile_cont", "percentile_disc", "pg_get_expr", "pg_get_functiondef", "pg_get_indexdef", "pg_get_viewdef", "pg_relation_size",
        "pg_size_pretty", "pg_total_relation_size", "plainto_tsquery", "quote_ident", "quote_literal", "quote_nullable", "row_to_json",
        "starts_with", "to_hex", "to_tsquery", "to_tsvector", "translate", "ts_rank",
    ];

    private static readonly string[] PostgreSqlTypes =
    [
        "bigint", "bigserial", "bit", "bool", "boolean", "bytea", "char", "character", "cidr", "circle", "decimal", "double", "float",
        "float4", "float8", "inet", "int", "int2", "int4", "int8", "integer", "interval", "json", "jsonb", "lseg", "macaddr", "money",
        "numeric", "oid", "pg_lsn", "polygon", "precision", "real", "regclass", "regtype", "serial", "serial2", "serial4",
        "serial8", "smallint", "smallserial", "timestamp", "timestamptz", "timetz", "tsquery", "tsvector", "uuid", "varbit", "varchar",
        "varying", "xml",
    ];

    private static readonly string[] OracleKeywords =
    [
        "access", "add", "all", "alter", "and", "any", "as", "asc", "audit", "between", "by", "case", "check", "cluster",
        "column", "comment", "compress", "connect", "create", "current", "decimal", "default", "delete", "desc",
        "distinct", "drop", "else", "end", "exclusive", "exists", "file", "float", "for", "from", "grant", "group",
        "having", "identified", "immediate", "in", "increment", "index", "initial", "insert", "integer", "intersect",
        "into", "is", "level", "like", "lock", "long", "maxextents", "minus", "mlslabel", "mode", "modify", "noaudit",
        "nocompress", "not", "nowait", "null", "number", "of", "offline", "on", "online", "option", "or", "order",
        "pctfree", "prior", "privileges", "public", "raw", "rename", "resource", "revoke", "row", "rowid", "rownum",
        "rows", "select", "session", "set", "share", "size", "smallint", "start", "successful", "synonym", "sysdate",
        "table", "then", "to", "trigger", "uid", "union", "unique", "update", "user", "validate", "values", "view",
        "whenever", "where", "with", "join", "inner", "outer", "left", "right", "full", "fetch", "offset", "only", "over",
        "partition", "merge", "when", "matched", "using", "begin", "commit", "rollback", "sequence", "procedure",
        "function",
    ];

    private static readonly string[] OracleFunctions =
    [
        "abs", "avg", "cast", "coalesce", "count", "decode", "dense_rank", "extract", "length", "listagg", "lower", "max",
        "min", "nvl", "nvl2", "nullif", "rank", "round", "row_number", "substr", "sum", "to_char", "to_date", "to_number",
        "to_timestamp", "trim", "trunc", "upper",
    ];

    private static readonly string[] OracleTypes =
    [
        "binary_double", "binary_float", "blob", "char", "clob", "date", "nchar", "nclob", "nvarchar2", "timestamp",
        "varchar", "varchar2",
    ];

    /// <summary>The vocabulary of Oracle Database.</summary>
    public static readonly SqlVocabulary Oracle = new(SqlDialectKind.Oracle, OracleKeywords, OracleFunctions, OracleTypes);

    /// <summary>The vocabulary of Microsoft SQL Server (T-SQL). Declared after its word lists, which the static initialiser reads.</summary>
    public static readonly SqlVocabulary SqlServer = new(SqlDialectKind.SqlServer, SqlServerKeywords, SqlServerFunctions, SqlServerTypes);

    /// <summary>The vocabulary of PostgreSQL. Declared after its word lists, which the static initialiser reads.</summary>
    public static readonly SqlVocabulary PostgreSql = new(SqlDialectKind.PostgreSql, PostgreSqlKeywords, PostgreSqlFunctions, PostgreSqlTypes);

    /// <summary>The dialect of the vocabulary, whose lexical rules apply to the text it is used for.</summary>
    public SqlDialectKind Dialect { get; }

    /// <summary>The keywords, lower case, sorted ordinally.</summary>
    public IReadOnlyList<string> Keywords { get; }

    /// <summary>The built-in functions, lower case, sorted ordinally, without the words of <see cref="Keywords"/>.</summary>
    public IReadOnlyList<string> Functions { get; }

    /// <summary>The type names, lower case, sorted ordinally, without the words of <see cref="Keywords"/> and <see cref="Functions"/>.</summary>
    public IReadOnlyList<string> Types { get; }

    /// <summary>
    /// Creates a vocabulary from its lists, which are normalised: lower cased, distinct, sorted, and disjoint (a word already in an earlier
    /// list is removed from a later one).
    /// </summary>
    /// <param name="dialect">The dialect of the vocabulary.</param>
    /// <param name="keywords">The keywords as written.</param>
    /// <param name="functions">The function names as written.</param>
    /// <param name="types">The type names as written.</param>
    private SqlVocabulary(SqlDialectKind dialect, IEnumerable<string> keywords, IEnumerable<string> functions, IEnumerable<string> types)
    {
        Dialect = dialect;
        Keywords = Normalise(keywords, new HashSet<string>(StringComparer.Ordinal));
        var taken = new HashSet<string>(Keywords, StringComparer.Ordinal);
        Functions = Normalise(functions, taken);
        taken.UnionWith(Functions);
        Types = Normalise(types, taken);
    }

    /// <summary>
    /// The vocabulary of a dialect, or null when the dialect has none (and so templates and highlighting are not offered for it).
    /// </summary>
    /// <param name="dialect">The dialect of a provider, or null for a provider without one.</param>
    /// <returns>The vocabulary for the dialect, or null if the editor has none.</returns>
    public static SqlVocabulary? For(ISqlDialect? dialect) => dialect switch
    {
        SqlServerDialect => SqlServer,
        PostgresDialect => PostgreSql,
        OracleDialect => Oracle,
        _ => null,
    };

    /// <summary>Lower cases the words, removes those in <paramref name="taken"/> and the repeats, and sorts them ordinally.</summary>
    /// <param name="words">The words as written.</param>
    /// <param name="taken">The words that a list has already, which this list leaves out. Updated with the words it keeps.</param>
    /// <returns>The words of the list, read-only.</returns>
    private static IReadOnlyList<string> Normalise(IEnumerable<string> words, HashSet<string> taken)
    {
        var kept = new List<string>();
        foreach (string word in words)
        {
            string lower = word.ToLowerInvariant();
            if (taken.Add(lower))
            {
                kept.Add(lower);
            }
        }

        kept.Sort(StringComparer.Ordinal);
        return kept.AsReadOnly();
    }
}
