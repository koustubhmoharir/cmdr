using System.Text;

namespace Shared.Core;

public static class DelimitedText
{
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string text, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(text);
        ValidateDelimiter(delimiter);
        var rows = new List<IReadOnlyList<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, closed = false, atStart = true, endedRow = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            endedRow = false;
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else { quoted = false; closed = true; }
                }
                else field.Append(c);
            }
            else if (c == delimiter)
            {
                fields.Add(field.ToString()); field.Clear(); atStart = true; closed = false;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                fields.Add(field.ToString()); field.Clear(); rows.Add(fields); fields = new();
                atStart = true; closed = false; endedRow = true;
            }
            else if (c == '"' && atStart && !closed) { quoted = true; atStart = false; }
            else
            {
                if (closed || c == '"') throw new FormatException("Invalid quote in delimited text.");
                field.Append(c); atStart = false;
            }
        }
        if (quoted) throw new FormatException("Unterminated quoted field.");
        if (!endedRow) { fields.Add(field.ToString()); rows.Add(fields); }
        return rows;
    }

    public static string Format(IReadOnlyList<string> fields, char delimiter)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ValidateDelimiter(delimiter);
        return string.Join(delimiter, fields.Select(field =>
        {
            ArgumentNullException.ThrowIfNull(field);
            return field.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0
                ? "\"" + field.Replace("\"", "\"\"") + "\""
                : field;
        }));
    }

    private static void ValidateDelimiter(char delimiter)
    {
        if (delimiter is '"' or '\r' or '\n') throw new ArgumentException("Invalid delimiter.", nameof(delimiter));
    }
}
