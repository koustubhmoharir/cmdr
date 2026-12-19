using System.Text.RegularExpressions;
using Dbx.Core.Providers;
using Dbx.Core.Templates;

namespace Dbx.Core.Catalog;

public sealed record NewColumn(string Name, string DataType, bool Nullable, bool PrimaryKey);

public static class CreateTable
{
    private static readonly string[] Postgres = ["integer", "bigint", "smallint", "boolean", "text", "varchar(255)", "numeric(18,2)", "date", "timestamp", "uuid", "bytea"];
    private static readonly string[] SqlServer = ["int", "bigint", "smallint", "bit", "nvarchar(255)", "nvarchar(max)", "varchar(255)", "varchar(max)", "decimal(18,2)", "numeric(18,2)", "date", "datetime2", "uniqueidentifier", "varbinary(255)"];
    private static readonly string[] Oracle = ["number", "number(18,2)", "varchar2(255)", "nvarchar2(255)", "char(1)", "date", "timestamp", "clob", "blob"];

    public static IReadOnlyList<string> Types(ProviderInfo provider) => provider?.Dialect switch
    {
        PostgresDialect => Postgres.ToArray(),
        SqlServerDialect => SqlServer.ToArray(),
        OracleDialect => Oracle.ToArray(),
        _ => throw new DbxException("Unsupported database provider.")
    };

    public static string Script(ProviderInfo provider, string schema, string name, IReadOnlyList<NewColumn> columns)
    {
        var choices = Types(provider);
        if (!ValidName(name) || (schema is not null && schema.Length > 0 && !ValidName(schema)))
            throw new DbxException("Invalid table or schema name.");
        if (columns is null || columns.Count == 0)
            throw new DbxException("At least one column is required.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definitions = new List<string>();
        var keys = new List<string>();
        string Id(string value) => provider.Dialect!.QuoteIdentifier(value);
        foreach (var column in columns)
        {
            if (column is null || !ValidName(column.Name))
                throw new DbxException("Invalid column name.");
            if (!names.Add(column.Name))
                throw new DbxException($"Duplicate column name: {column.Name}.");
            if (!ValidType(column.DataType, choices, provider))
                throw new DbxException($"Invalid type for column {column.Name}.");
            definitions.Add(Id(column.Name) + " " + column.DataType + (!column.Nullable || column.PrimaryKey ? " NOT NULL" : ""));
            if (column.PrimaryKey)
                keys.Add(Id(column.Name));
        }
        if (keys.Count > 0)
            definitions.Add("PRIMARY KEY (" + string.Join(", ", keys) + ")");
        string table = string.IsNullOrEmpty(schema) ? Id(name) : Id(schema) + "." + Id(name);
        return ($"CREATE TABLE {table} (\n    " + string.Join(",\n    ", definitions) + "\n)").Replace("{{", "\\{{", StringComparison.Ordinal);
    }

    private static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
    private static bool ValidType(string type, IReadOnlyList<string> choices, ProviderInfo provider)
    {
        if (string.IsNullOrWhiteSpace(type))
            return false;
        if (choices.Contains(type, StringComparer.OrdinalIgnoreCase))
            return true;

        var match = Regex.Match(type, @"\A([a-zA-Z][a-zA-Z0-9]*)\(\s*([0-9]{1,8}|max)\s*(?:,\s*([0-9]{1,4})\s*)?\)\z",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        if (!match.Success)
            return false;

        string name = match.Groups[1].Value.ToLowerInvariant();
        string size = match.Groups[2].Value;
        bool hasScale = match.Groups[3].Success;
        if (size.Equals("max", StringComparison.OrdinalIgnoreCase))
            return provider.Dialect is SqlServerDialect && !hasScale && name is ("varchar" or "nvarchar" or "varbinary");
        int precision = int.Parse(size);
        int scale = hasScale ? int.Parse(match.Groups[3].Value) : 0;
        if (name is "decimal" or "numeric" or "number")
        {
            int limit = provider.Dialect switch
            {
                PostgresDialect when name == "numeric" => 1000,
                SqlServerDialect when name is "numeric" or "decimal" => 38,
                OracleDialect when name == "number" => 38,
                _ => 0
            };
            return precision >= 1 && precision <= limit && scale <= precision;
        }

        if (hasScale)
            return false;
        int max = provider.Dialect switch
        {
            PostgresDialect when name == "varchar" => 10485760,
            SqlServerDialect when name is "varchar" or "varbinary" => 8000,
            SqlServerDialect when name == "nvarchar" => 4000,
            OracleDialect when name == "varchar2" => 4000,
            OracleDialect when name is "nvarchar2" or "char" => 2000,
            _ => 0
        };
        return precision >= 1 && precision <= max;
    }
}
