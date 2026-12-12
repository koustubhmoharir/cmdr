using System.Globalization;
using System.Text.RegularExpressions;

namespace Csvedit.Core.Formulas;

/// <summary>A CSV column's type and optional temporal format.</summary>
public readonly record struct FormulaColumnType(CsvColumnType Type, string? Format = null)
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly Regex Numeric = new(@"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant);
    private static readonly Regex Zone = new(@"(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Infers a type from at most 100 rows, ignoring empty cells.</summary>
    public static FormulaColumnType Infer(IReadOnlyList<string> values)
    {
        string[] sample = values.Take(100).Where(v => !string.IsNullOrEmpty(v)).ToArray();
        if (sample.Length == 0) return new(CsvColumnType.Text);
        if (sample.Count(v => Regex.IsMatch(v.Trim(), @"^\d{8}$")) * 10 >= sample.Length * 9)
        {
            string? compact = CsvDateFormat.Infer(sample, false, out bool ambiguous);
            if (ambiguous) return new(CsvColumnType.Text);
            if (compact is not null) return new(CsvColumnType.Date, compact);
        }
        FormulaColumnType best = new(CsvColumnType.Text);
        int bestCount = 0;
        foreach (CsvColumnType type in new[] { CsvColumnType.Integer, CsvColumnType.Decimal, CsvColumnType.Number, CsvColumnType.Boolean })
        {
            var candidate = new FormulaColumnType(type);
            int count = sample.Count(v => candidate.Parse(v).Kind != FormulaValueKind.Text);
            if (count * 10 >= sample.Length * 9 && count > bestCount) { best = candidate; bestCount = count; }
        }
        if (best.Type is CsvColumnType.Integer or CsvColumnType.Decimal or CsvColumnType.Number ||
            sample.Count(v => v.Any(char.IsAsciiDigit)) * 10 < sample.Length * 9) return best;
        string? date = CsvDateFormat.Infer(sample, false);
        string? dateTime = CsvDateFormat.Infer(sample, true);
        foreach (var candidate in new[] { new FormulaColumnType(CsvColumnType.Date, date), new FormulaColumnType(CsvColumnType.DateTime, dateTime) })
        {
            if (candidate.Format is null) continue;
            int count = sample.Count(v => CsvDateFormat.Matches(v, candidate.Format, candidate.Type == CsvColumnType.DateTime));
            if (count * 10 >= sample.Length * 9 && count > bestCount) { best = candidate; bestCount = count; }
        }
        return best;
    }

    /// <summary>Infers a column type from typed formula results, excluding blanks and errors.</summary>
    public static FormulaColumnType InferResults(IEnumerable<FormulaValue> values)
    {
        FormulaValue[] sample = values.Take(100).Where(v => !v.IsEmpty && v.Kind != FormulaValueKind.Error).ToArray();
        if (sample.Length == 0) return new(CsvColumnType.Text);
        FormulaColumnType best = new(CsvColumnType.Text);
        int bestCount = 0;
        foreach (CsvColumnType type in new[] { CsvColumnType.Integer, CsvColumnType.Decimal, CsvColumnType.Number, CsvColumnType.Boolean, CsvColumnType.Date, CsvColumnType.DateTime, CsvColumnType.Text })
        {
            var candidate = new FormulaColumnType(type);
            int count = sample.Count(candidate.Matches);
            if (count * 10 >= sample.Length * 9 && count > bestCount) { best = candidate; bestCount = count; }
        }
        return best;
    }

    /// <summary>Parses a file cell, retaining invalid values as text.</summary>
    public FormulaValue Parse(string text)
    {
        if (text.Length == 0) return FormulaValue.Blank;
        if (string.IsNullOrWhiteSpace(text)) return FormulaValue.FromText(text);
        string s = text.Trim();
        switch (Type)
        {
            case CsvColumnType.Integer when Regex.IsMatch(s, @"^[+-]?[0-9]+$") && long.TryParse(s, NumberStyles.AllowLeadingSign, Culture, out long i): return FormulaValue.FromInteger(i);
            case CsvColumnType.Decimal when Numeric.IsMatch(s) && s.IndexOfAny(['e', 'E']) < 0:
                var literal = FormulaMath.Literal(s);
                if (literal.Kind == FormulaValueKind.Decimal) return literal;
                if (literal.Kind == FormulaValueKind.Integer) return FormulaValue.FromDecimal(literal.Integer);
                break;
            case CsvColumnType.Number when Numeric.IsMatch(s) && FormulaNumber.TryParse(s, out double n): return FormulaValue.FromNumber(n);
            case CsvColumnType.Boolean when bool.TryParse(s, out bool b): return FormulaValue.FromBoolean(b);
            case CsvColumnType.Date or CsvColumnType.DateTime when Format is not null:
                if (TryTemporal(s, Format, Type == CsvColumnType.DateTime, out var value, allowDateOnly: true)) return value;
                break;
        }
        return FormulaValue.FromText(text);
    }

    internal static bool TryTemporal(string text, string format, bool withTime, out FormulaValue value, bool allowDateOnly = false)
    {
        value = FormulaValue.ValueError;
        try
        {
            if (withTime && (Zone.IsMatch(text) || format.Contains('z')))
            {
                if (!DateTimeOffset.TryParseExact(text, format, Culture, DateTimeStyles.AllowWhiteSpaces, out var dto)) return false;
                value = FormulaValue.FromDateTime(dto.DateTime, dto.Offset);
                return true;
            }
            if (!DateTime.TryParseExact(text, format, Culture, DateTimeStyles.AllowWhiteSpaces, out var dt))
            {
                if (!withTime || !allowDateOnly || CsvDateFormat.DateOnlyPrefix(format) is not string prefix ||
                    !DateTime.TryParseExact(text, prefix, Culture, DateTimeStyles.AllowWhiteSpaces, out dt)) return false;
            }
            value = withTime ? FormulaValue.FromDateTime(dt) : FormulaValue.FromDate(dt); return true;
        }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Checks whether a formula result fits this column.</summary>
    public bool Matches(FormulaValue value) => value.IsEmpty || Type switch
    {
        CsvColumnType.Auto => true,
        CsvColumnType.Text => value.Kind == FormulaValueKind.Text,
        CsvColumnType.Integer => value.Kind == FormulaValueKind.Integer,
        CsvColumnType.Decimal => value.Kind is FormulaValueKind.Integer or FormulaValueKind.Decimal,
        CsvColumnType.Number => value.IsNumeric,
        CsvColumnType.Boolean => value.Kind == FormulaValueKind.Boolean,
        CsvColumnType.Date => value.Kind == FormulaValueKind.Date,
        CsvColumnType.DateTime => value.Kind is FormulaValueKind.Date or FormulaValueKind.DateTime,
        _ => false,
    };
}
