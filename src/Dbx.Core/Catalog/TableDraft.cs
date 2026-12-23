using System.Text.RegularExpressions;
using Dbx.Core.Providers;
using Dbx.Core.Templates;

namespace Dbx.Core.Catalog;

public sealed record DraftColumn(string Name = "", string Type = "", bool Nullable = true, int Key = 0, string Default = "");
public sealed record DraftProblem(int Row, int Column, string Message);

public sealed record TableDraft(string Schema, string Name, IReadOnlyList<DraftColumn> Columns)
{
    public IReadOnlyList<DraftProblem> Problems(ProviderInfo provider)
    {
        var types = CreateTable.Types(provider);
        var problems = new List<DraftProblem>();
        if (!CreateTable.ValidName(Name)) problems.Add(new(-1, 0, "Invalid table name."));
        if (!string.IsNullOrEmpty(Schema) && !CreateTable.ValidName(Schema)) problems.Add(new(-1, 1, "Invalid schema name."));
        if (Columns is null || Columns.Count == 0)
        {
            problems.Add(new(-1, 0, "At least one column is required."));
            return problems;
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<int>();
        for (int i = 0; i < Columns.Count; i++)
        {
            var c = Columns[i];
            if (c is null) { problems.Add(new(i, 0, "Invalid column.")); continue; }
            if (!CreateTable.ValidName(c.Name)) problems.Add(new(i, 0, "Invalid column name."));
            else if (!names.Add(c.Name)) problems.Add(new(i, 0, "Duplicate column name."));
            if (!CreateTable.ValidType(c.Type, types, provider)) problems.Add(new(i, 1, $"Invalid type for column {c.Name}."));
            if (c.Key < 0 || (c.Key > 0 && !keys.Add(c.Key))) problems.Add(new(i, 3, "Invalid or duplicate key position."));
            if (c.Key > 0 && c.Nullable) problems.Add(new(i, 2, "Primary key columns cannot be nullable."));
            if (!ValidDefault(c.Default, provider)) problems.Add(new(i, 4, "Invalid default value."));
        }
        if (keys.Count > 0 && (keys.Max() != keys.Count)) problems.Add(new(-1, 3, "Primary key positions must be consecutive starting at 1."));
        return problems;
    }

    private static bool ValidDefault(string value, ProviderInfo provider)
    {
        if (string.IsNullOrEmpty(value)) return true;
        if (Regex.IsMatch(value, @"\A(?:NULL|-?[0-9]+(?:\.[0-9]+)?|'(?:[^'\\\x00-\x1f]|'')*')\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        if (value.Equals("CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase)) return true;
        string[] native = provider.Dialect switch
        {
            PostgresDialect => ["CURRENT_TIME", "CURRENT_DATE"],
            SqlServerDialect => ["GETDATE()", "NEWID()"],
            OracleDialect => ["SYSDATE", "SYSTIMESTAMP", "CURRENT_DATE"],
            _ => []
        };
        return native.Contains(value, StringComparer.OrdinalIgnoreCase);
    }

    public string Sql(ProviderInfo provider)
    {
        var problems = Problems(provider);
        if (problems.Count > 0) throw new DbxException(problems[0].Message);
        string Id(string value) => provider.Dialect!.QuoteIdentifier(value);
        var definitions = Columns.Select(c => Id(c.Name) + " " + c.Type
            + (string.IsNullOrEmpty(c.Default) ? "" : " DEFAULT " + c.Default)
            + (c.Nullable ? "" : " NOT NULL")).ToList();
        var keys = Columns.Where(c => c.Key > 0).OrderBy(c => c.Key).Select(c => Id(c.Name)).ToArray();
        if (keys.Length > 0) definitions.Add("PRIMARY KEY (" + string.Join(", ", keys) + ")");
        string table = string.IsNullOrEmpty(Schema) ? Id(Name) : Id(Schema) + "." + Id(Name);
        return $"CREATE TABLE {table} (\n    " + string.Join(",\n    ", definitions) + "\n)";
    }
}
