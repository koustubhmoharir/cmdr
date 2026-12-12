using Dbx.Core.Language;
using Dbx.Core.Templates;

namespace Dbx.Core.Catalog;

/// <summary>Paired DROP and CREATE scripts for the query editor. No database commands run here.</summary>
public static class DdlScripts
{
    public static bool HasPrimaryKey(CatalogDetails details) =>
        details.Keys?.Any(k => k.Kind == CatalogKeyKind.PrimaryKey && !k.Incoming) == true ||
        details.Indexes?.Any(i => i.Primary == true) == true;

    // A constraint owns its supporting index. Dropping it as an ordinary index would fail.
    public static IReadOnlyList<CatalogIndex> StandaloneIndexes(CatalogDetails details) =>
        (details.Indexes ?? []).Where(i => !i.ConstraintBacked && i.Primary != true &&
            details.Keys?.Any(k => !k.Incoming && k.Name == i.Name &&
                k.Kind is CatalogKeyKind.PrimaryKey or CatalogKeyKind.Unique) != true).ToArray();

    public static string RecreatePrimaryKey(CatalogDetails details, SqlDialectKind dialect)
    {
        var sql = new Writer(details, dialect);
        CatalogKey key = sql.PrimaryKey();
        return Finish($"alter table {sql.Table} drop constraint {sql.Id(key.Name)};\n\n" +
            $"alter table {sql.Table} add {sql.Constraint(key)};");
    }

    public static string RecreateIndex(CatalogDetails details, SqlDialectKind dialect, CatalogIndex index)
    {
        if (!StandaloneIndexes(details).Contains(index))
            throw new NotSupportedException("Choose a standalone index of this table.");

        var sql = new Writer(details, dialect);
        string drop = dialect == SqlDialectKind.SqlServer
            ? $"drop index {sql.Id(index.Name)} on {sql.Table};"
            : $"drop index {sql.Qualified(new CatalogObjectRef(details.Ref.Schema, index.Name))};";
        return Finish(drop + "\n\n" + sql.CreateIndex(index));
    }

    public static string RecreateTable(CatalogDetails details, SqlDialectKind dialect)
    {
        if (details.Columns is not { Count: > 0 } columns || details.Keys is null || details.Indexes is null)
            throw new NotSupportedException("Recreating a table requires its columns, keys and indexes.");
        if (details.TableDdlUnavailable is { } reason) throw new NotSupportedException(reason);

        var sql = new Writer(details, dialect);
        string drop = $"drop table {sql.Table};";
        // SQL Server needs DROP and CREATE in separate batches. GO is not a server statement.
        if (dialect == SqlDialectKind.SqlServer)
            drop = $"exec sys.sp_executesql {SqlServerDialect.Instance.QuoteValue(drop)};";

        var blocks = new List<string>
        {
            "-- WARNING: Dropping this table deletes all its rows. Review dependencies before running.\n" +
            "-- This is a structure script. Permissions, triggers and storage options are not scripted.",
            drop,
        };
        foreach (CatalogColumn column in columns)
            if (column.OwnedSequence is { } sequence && column.Generation is null)
                blocks.Add($"create sequence {sequence.NameSql} {sequence.OptionsSql};");

        var definitions = columns.OrderBy(c => c.Ordinal).Select(sql.Column).ToList();
        if (HasPrimaryKey(details)) definitions.Add(sql.Constraint(sql.PrimaryKey()));
        foreach (CatalogKey key in details.Keys.Where(k => !k.Incoming && k.Kind is CatalogKeyKind.Unique or CatalogKeyKind.Check))
            definitions.Add(sql.Constraint(key));

        blocks.Add($"create table {sql.Table} (\n    " + string.Join(",\n    ", definitions) + "\n);");
        foreach (CatalogColumn column in columns)
            if (column.OwnedSequence is { } sequence && column.Generation is null)
                blocks.Add($"alter sequence {sequence.NameSql} owned by {sql.Table}.{sql.Id(column.Name)};");

        foreach (CatalogIndex index in StandaloneIndexes(details))
            blocks.Add(sql.CreateIndex(index));
        foreach (CatalogKey key in details.Keys.Where(k => !k.Incoming && k.Kind == CatalogKeyKind.ForeignKey))
            blocks.Add($"alter table {sql.Table} add {sql.Constraint(key)};");

        return Finish(string.Join("\n\n", blocks));
    }

    // SQL in a query tab is parsed as a dbx template, including identifiers and native expressions.
    private static string Finish(string text) => text.Replace("{{", "\\{{", StringComparison.Ordinal);

    private sealed class Writer(CatalogDetails details, SqlDialectKind dialect)
    {
        private bool SqlServer => dialect == SqlDialectKind.SqlServer;
        public string Table => Qualified(details.Ref);
        public string Id(string name) => SqlNames.Identifier(name, dialect);
        public string Qualified(CatalogObjectRef obj) =>
            string.IsNullOrEmpty(obj.Schema) ? Id(obj.Name) : Id(obj.Schema) + "." + Id(obj.Name);

        private string Names(IEnumerable<string> names) => "(" + string.Join(", ", names.Select(Id)) + ")";

        public CatalogKey PrimaryKey()
        {
            if (details.Keys?.FirstOrDefault(k => !k.Incoming && k.Kind == CatalogKeyKind.PrimaryKey) is { } key)
                return key;
            if (details.Indexes?.FirstOrDefault(i => i.Primary == true) is not { } index)
                throw new NotSupportedException("This table has no primary key.");
            return new CatalogKey(index.Name, CatalogKeyKind.PrimaryKey, index.Columns.Select(c => c.Name).ToArray(),
                null, [], null, null, null, false);
        }

        public string Column(CatalogColumn column)
        {
            string name = Id(column.Name);
            string? generation = column.Generation;
            if (SqlServer && generation is not null && generation.StartsWith("computed", StringComparison.Ordinal))
            {
                bool persisted = generation.StartsWith("computed persisted: ", StringComparison.Ordinal);
                string prefix = persisted ? "computed persisted: " : "computed: ";
                if (!generation.StartsWith(prefix, StringComparison.Ordinal) || generation.Length == prefix.Length)
                    throw new NotSupportedException("The computed column expression is unavailable.");
                return name + " as " + generation[prefix.Length..] + (persisted ? " persisted" : "");
            }

            if (string.IsNullOrWhiteSpace(column.DataType) || column.Nullable is null)
                throw new NotSupportedException("Column type or nullability is unavailable.");
            string text = name + " " + column.DataType;
            if (column.Collation is { } collation) text += " collate " + (column.CollationSql ?? Id(collation));
            if (generation is not null)
            {
                if (SqlServer && generation.StartsWith("identity(", StringComparison.Ordinal)) text += " " + generation;
                else if (!SqlServer && generation is "identity always" or "identity by default")
                {
                    text += " generated " + generation["identity ".Length..] + " as identity";
                    if (column.OwnedSequence is { } sequence)
                        text += $" (sequence name {sequence.NameSql} {sequence.OptionsSql})";
                }
                else if (!SqlServer && generation.StartsWith("generated: ", StringComparison.Ordinal))
                    text += " generated always as (" + generation["generated: ".Length..] + ")" + (column.Virtual ? " virtual" : " stored");
                else if (!SqlServer || generation != "rowversion")
                    throw new NotSupportedException("The catalog cannot reproduce this generated column.");
            }

            text += column.Nullable.Value ? " null" : " not null";
            if (column.Default is { } value)
            {
                if (column.DefaultConstraint is { } constraint) text += " constraint " + Id(constraint);
                text += " default " + value;
            }
            return text;
        }

        public string Constraint(CatalogKey key)
        {
            string prefix = "constraint " + Id(key.Name) + " ";
            if (!SqlServer && key.ConstraintSql is { } native) return prefix + native;
            if (key.Kind == CatalogKeyKind.Check && key.Definition is { } check) return prefix + check;
            if (key.Columns.Count == 0) throw new NotSupportedException("The constraint definition is incomplete.");
            if (key.Kind == CatalogKeyKind.ForeignKey && key.Referenced is { } other && key.ReferencedColumns.Count == key.Columns.Count)
            {
                string fk = prefix + "foreign key " + Names(key.Columns) + " references " + Qualified(other) + " " + Names(key.ReferencedColumns);
                if (key.OnDelete is { } delete) fk += " on delete " + delete;
                if (key.OnUpdate is { } update) fk += " on update " + update;
                return fk;
            }
            if (key.Kind is not (CatalogKeyKind.PrimaryKey or CatalogKeyKind.Unique))
                throw new NotSupportedException("The catalog cannot reproduce a table constraint.");
            string kind = key.Kind == CatalogKeyKind.PrimaryKey ? "primary key" : "unique";
            CatalogIndex? backing = details.Indexes?.FirstOrDefault(i => i.Name == key.Name);
            return prefix + kind + (SqlServer && backing is not null
                ? Clustering(backing) + " " + IndexColumns(backing) : " " + Names(key.Columns));
        }

        private static string Clustering(CatalogIndex index) => index.Kind?.ToUpperInvariant() switch
        {
            "CLUSTERED" => " clustered",
            "NONCLUSTERED" => " nonclustered",
            null => "",
            _ => throw new NotSupportedException("Only clustered and nonclustered rowstore indexes can be scripted on SQL Server."),
        };

        private string IndexColumns(CatalogIndex index)
        {
            if (index.Columns.Count == 0) throw new NotSupportedException("The index has no known key columns.");
            return "(" + string.Join(", ", index.Columns.Select(c => Id(c.Name) + (c.Descending == true ? " desc" : ""))) + ")";
        }

        public string CreateIndex(CatalogIndex index)
        {
            if (!SqlServer && index.CreateSql is { } native) return native.TrimEnd(';') + ";";
            string kind = SqlServer ? Clustering(index) : "";
            string method = !SqlServer && index.Kind is { } access ? " using " + Id(access.ToLowerInvariant()) : "";
            string create = "create" + (index.Unique == true ? " unique" : "") + kind +
                $" index {Id(index.Name)} on {Table}{method} {IndexColumns(index)}";
            if (index.Includes.Count > 0) create += "\n    include " + Names(index.Includes);
            if (index.Filter is { } filter) create += "\n    where " + filter;
            create += ";";
            if (SqlServer && index.Disabled == true) create += $"\nalter index {Id(index.Name)} on {Table} disable;";
            return create;
        }
    }
}
