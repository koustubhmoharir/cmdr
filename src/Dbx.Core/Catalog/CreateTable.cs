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
        if (columns is null)
            throw new DbxException("At least one column is required.");
        int key = 0;
        var draft = new TableDraft(schema, name, columns.Select(c => c is null
            ? new DraftColumn()
            : new DraftColumn(c.Name, c.DataType, c.PrimaryKey ? false : c.Nullable, c.PrimaryKey ? ++key : 0)).ToArray());
        return draft.Sql(provider).Replace("{{", "\\{{", StringComparison.Ordinal);
    }

    internal static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);
    internal static bool ValidType(string type, IReadOnlyList<string> choices, ProviderInfo provider)
    {
        if (string.IsNullOrWhiteSpace(type))
            return false;
        if (choices.Contains(type, StringComparer.OrdinalIgnoreCase))
            return true;

        // Reuse the ordinary size checks for the spellings returned by the catalogs.
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (provider.Dialect is PostgresDialect)
        {
            if (Regex.IsMatch(type, @"\A(?:character varying|timestamp(?:\([0-6]\))? (?:with|without) time zone|double precision|real|decimal|numeric|character|char|varchar)\z", options))
                return true;
            type = Regex.Replace(type, @"\Acharacter varying\(", "varchar(", options);
        }
        if (provider.Dialect is SqlServerDialect &&
            Regex.IsMatch(type, @"\A(?:money|smallmoney|datetime|smalldatetime|datetime2(?:\([0-7]\))?|datetimeoffset(?:\([0-7]\))?|time(?:\([0-7]\))?|float|real|tinyint)\z", options))
            return true;
        if (provider.Dialect is OracleDialect)
        {
            if (Regex.IsMatch(type, @"\Atimestamp\([0-9]\)(?: with (?:local )?time zone)?\z", options))
                return true;
            type = Regex.Replace(type, @"\A(varchar2|char)\(([0-9]+) (?:char|byte)\)\z", "$1($2)", options);
        }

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
                PostgresDialect when name is "numeric" or "decimal" => 1000,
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
            PostgresDialect when name is "varchar" or "char" => 10485760,
            SqlServerDialect when name is "varchar" or "varbinary" => 8000,
            SqlServerDialect when name == "nvarchar" => 4000,
            OracleDialect when name == "varchar2" => 4000,
            OracleDialect when name is "nvarchar2" or "char" => 2000,
            _ => 0
        };
        return precision >= 1 && precision <= max;
    }
}
