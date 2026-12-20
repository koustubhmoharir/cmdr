using System.Globalization;
using System.Text.RegularExpressions;
using Dbx.Core.Providers;
using Dbx.Core.Templates;
using Shared.Core;

namespace Dbx.Core.Catalog;

public sealed record SampleColumn(DraftColumn Column, string Evidence);

public static class DraftSample
{
    public static IReadOnlyList<SampleColumn> Infer(string text, bool headings, ProviderInfo provider)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormatException("The sample is empty.");
        var rows = DelimitedText.Parse(text, Delimiter(text));
        if (rows.Count == 0 || rows[0].Count == 0 || rows.Any(r => r.Count != rows[0].Count))
            throw new FormatException("Sample rows have different widths.");
        int start = headings ? 1 : 0;
        if (rows.Count <= start) throw new FormatException("The sample needs at least one data row.");
        var result = new List<SampleColumn>();
        for (int c = 0; c < rows[0].Count; c++)
        {
            var values = rows.Skip(start).Select(r => r[c]).Where(v => v.Length > 0).ToArray();
            bool integer = values.Length > 0 && values.All(v => Regex.IsMatch(v, @"^-?(0|[1-9][0-9]*)$") && long.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
            bool boolean = values.Length > 0 && values.All(v => v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase));
            bool date = values.Length > 0 && values.All(v => DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
            bool decimalValues = values.Length > 0 && values.All(v => Regex.IsMatch(v, @"^-?(0|[1-9][0-9]*)(\.[0-9]+)?$")) && values.Any(v => v.Contains('.'));
            int scale = decimalValues ? values.Max(v => v.Contains('.') ? v.Length - v.IndexOf('.') - 1 : 0) : 0;
            int whole = decimalValues ? values.Max(v => (v.Contains('.') ? v.IndexOf('.') : v.Length) - (v.StartsWith('-') ? 1 : 0)) : 0;
            int precision = whole + scale;
            decimalValues &= precision <= 38;
            string kind = boolean ? "boolean" : integer ? "integer" : decimalValues ? "decimal" : date ? "ISO date" : "text";
            string type = provider.Dialect switch
            {
                PostgresDialect => kind switch { "boolean" => "boolean", "integer" => "bigint", "decimal" => $"numeric({precision},{scale})", "ISO date" => "date", _ => "text" },
                SqlServerDialect => kind switch { "boolean" => "bit", "integer" => "bigint", "decimal" => $"decimal({precision},{scale})", "ISO date" => "date", _ => "nvarchar(max)" },
                OracleDialect => kind switch { "boolean" => "number(1)", "integer" => "number", "decimal" => $"number({precision},{scale})", "ISO date" => "date", _ => "clob" },
                _ => throw new FormatException("Unsupported database provider.")
            };
            string name = headings && !string.IsNullOrWhiteSpace(rows[0][c]) ? rows[0][c] : $"column_{c + 1}";
            result.Add(new(new DraftColumn(name, type), $"{values.Length} nonempty values; {kind}"));
        }
        return result;
    }

    private static char Delimiter(string text)
    {
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"')
            {
                if (quoted && i + 1 < text.Length && text[i + 1] == '"') { i++; continue; }
                quoted = !quoted;
            }
            else if (!quoted && text[i] == '\t') return '\t';
        }
        return ',';
    }
}
