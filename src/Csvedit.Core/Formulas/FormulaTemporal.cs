using System.Globalization;
using System.Text.RegularExpressions;

namespace Csvedit.Core.Formulas;

internal static class FormulaTemporal
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static bool Temporal(FormulaValue v) => v.Kind is FormulaValueKind.Date or FormulaValueKind.DateTime;
    private static bool Int(FormulaValue v, out int n)
    {
        n = 0;
        if (!v.IsNumeric || v.Number != Math.Truncate(v.Number) || v.Number < int.MinValue || v.Number > int.MaxValue) return false;
        n = (int)v.Number; return true;
    }
    private static bool Offset(FormulaValue v, out TimeSpan offset)
    {
        offset = default;
        if (v.IsNumeric && Int(v, out int minutes) && minutes is >= -840 and <= 840) { offset = TimeSpan.FromMinutes(minutes); return true; }
        if (v.Kind != FormulaValueKind.Text) return false;
        string s = v.ToText();
        if (s.Equals("Z", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Regex.IsMatch(s, @"^[+-]\d{2}:\d{2}$")) return false;
        int hours = int.Parse(s.AsSpan(1, 2), Culture), mins = int.Parse(s.AsSpan(4, 2), Culture);
        if (hours > 14 || mins > 59 || (hours == 14 && mins != 0)) return false;
        offset = TimeSpan.FromMinutes((hours * 60 + mins) * (s[0] == '-' ? -1 : 1)); return true;
    }
    private static FormulaValue Like(FormulaValue original, DateTime result) => original.Kind == FormulaValueKind.Date && result.TimeOfDay == TimeSpan.Zero ? FormulaValue.FromDate(result) : FormulaValue.FromDateTime(result, original.Offset);

    internal static FormulaValue Binary(FormulaTokenKind op, FormulaValue left, FormulaValue right)
    {
        try
        {
            if (op == FormulaTokenKind.Minus && Temporal(left) && Temporal(right))
            {
                if (left.Offset.HasValue != right.Offset.HasValue) return FormulaValue.ValueError;
                DateTime a = left.Temporal, b = right.Temporal;
                if (left.Offset.HasValue) { a = a.Subtract(left.Offset.Value); b = b.Subtract(right.Offset!.Value); }
                return FormulaValue.FromNumber((a - b).TotalDays);
            }
            if (Temporal(left) && right.IsNumeric && op is FormulaTokenKind.Plus or FormulaTokenKind.Minus)
                return Like(left, left.Temporal.AddDays(op == FormulaTokenKind.Plus ? right.Number : -right.Number));
            if (op == FormulaTokenKind.Plus && left.IsNumeric && Temporal(right)) return Like(right, right.Temporal.AddDays(left.Number));
        }
        catch (ArgumentOutOfRangeException) { }
        return FormulaValue.ValueError;
    }

    internal static FormulaValue Invoke(string name, FormulaValue[] args, DateTimeOffset now)
    {
        try { return InvokeCore(name, args, now); }
        catch (ArgumentException) { return FormulaValue.ValueError; }
        catch (FormatException) { return FormulaValue.ValueError; }
        catch (OverflowException) { return FormulaValue.ValueError; }
    }

    private static FormulaValue InvokeCore(string name, FormulaValue[] a, DateTimeOffset now)
    {
        switch (name.ToUpperInvariant())
        {
            case "TODAY" when a.Length == 0: return FormulaValue.FromDate(now.Date);
            case "NOW" when a.Length == 0: return FormulaValue.FromDateTime(now.DateTime, now.Offset);
            case "UTCNOW" when a.Length == 0: return FormulaValue.FromDateTime(now.UtcDateTime, TimeSpan.Zero);
            case "DATE" when a.Length == 3:
            case "DATETIME" when a.Length is >= 3 and <= 6:
                var parts = new int[6];
                for (int i = 0; i < a.Length; i++) if (!Int(a[i], out parts[i])) return FormulaValue.ValueError;
                var dt = new DateTime(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]);
                return name.Equals("DATE", StringComparison.OrdinalIgnoreCase) ? FormulaValue.FromDate(dt) : FormulaValue.FromDateTime(dt);
            case "PARSEDATE" when a.Length == 2:
            case "PARSEDATETIME" when a.Length == 2:
                if (a[0].Kind != FormulaValueKind.Text || a[1].Kind != FormulaValueKind.Text) return FormulaValue.ValueError;
                bool withTime = name.Equals("PARSEDATETIME", StringComparison.OrdinalIgnoreCase);
                string format = a[1].ToText();
                if (!CsvDateFormat.IsValid(format, withTime)) return FormulaValue.ValueError;
                return FormulaColumnType.TryTemporal(a[0].ToText(), format, withTime, out var parsed) ? parsed : FormulaValue.ValueError;
            case "YEAR" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Year);
            case "MONTH" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Month);
            case "DAY" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Day);
            case "HOUR" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Hour);
            case "MINUTE" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Minute);
            case "SECOND" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.Second);
            case "WEEKDAY" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(((int)a[0].Temporal.DayOfWeek + 6) % 7 + 1);
            case "DAYOFYEAR" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromInteger(a[0].Temporal.DayOfYear);
            case "DATEONLY" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromDate(a[0].Temporal);
            case "EDATE" when a.Length is 2 or 3 && Temporal(a[0]) && Int(a[1], out int months):
                if (a.Length == 3 && a[2].Kind != FormulaValueKind.Boolean) return FormulaValue.ValueError;
                DateTime moved = a[0].Temporal.AddMonths(months);
                if (a.Length == 3 && a[2].Boolean && a[0].Temporal.Day == DateTime.DaysInMonth(a[0].Temporal.Year, a[0].Temporal.Month)) moved = moved.AddDays(DateTime.DaysInMonth(moved.Year, moved.Month) - moved.Day);
                return Like(a[0], moved);
            case "EOMONTH" when a.Length is 1 or 2 && Temporal(a[0]):
                int count = 0;
                if (a.Length == 2 && !Int(a[1], out count)) return FormulaValue.ValueError;
                DateTime month = a[0].Temporal.AddMonths(count);
                return FormulaValue.FromDate(new DateTime(month.Year, month.Month, DateTime.DaysInMonth(month.Year, month.Month)));
            case "HASOFFSET" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromBoolean(a[0].Offset.HasValue);
            case "OFFSETMINUTES" when a.Length == 1 && Temporal(a[0]): return a[0].Offset.HasValue ? FormulaValue.FromInteger((long)a[0].Offset.GetValueOrDefault().TotalMinutes) : FormulaValue.ValueError;
            case "WITHOFFSET" when a.Length == 2 && Temporal(a[0]) && Offset(a[1], out var offset): return FormulaValue.FromDateTime(a[0].Temporal, offset);
            case "CONVERTOFFSET" when a.Length == 2 && Temporal(a[0]) && a[0].Offset.HasValue && Offset(a[1], out var target): return FormulaValue.FromDateTime(a[0].Temporal.Subtract(a[0].Offset.GetValueOrDefault()).Add(target), target);
            case "UTC" when a.Length == 1 && Temporal(a[0]) && a[0].Offset.HasValue: return FormulaValue.FromDateTime(a[0].Temporal.Subtract(a[0].Offset.GetValueOrDefault()), TimeSpan.Zero);
            case "REMOVEOFFSET" when a.Length == 1 && Temporal(a[0]): return FormulaValue.FromDateTime(a[0].Temporal);
            case "TEXT" when a.Length == 2 && a[1].Kind == FormulaValueKind.Text:
                string pattern = a[1].ToText();
                if (a[0].IsNumeric && Regex.IsMatch(pattern, @"^[0#]+(,[0#]+)*(\.[0#]+)?%?\z"))
                {
                    string result = a[0].Kind switch { FormulaValueKind.Integer => a[0].Integer.ToString(pattern, Culture), FormulaValueKind.Decimal => a[0].Decimal.ToString(pattern, Culture), _ => a[0].Number.ToString(pattern, Culture) };
                    return FormulaValue.FromText(result);
                }
                if (Temporal(a[0]) && pattern.Length > 0 &&
                    Regex.IsMatch(pattern, @"^[yMdHhmsfFtKzT :/.,-]+\z") && Regex.IsMatch(pattern, @"[yMdHhmsfFtKz]") &&
                    (a[0].Offset.HasValue || !pattern.Contains('z')))
                    return FormulaValue.FromText(a[0].Offset.HasValue ? new DateTimeOffset(a[0].Temporal, a[0].Offset.GetValueOrDefault()).ToString(pattern, Culture) : a[0].Temporal.ToString(pattern, Culture));
                return FormulaValue.ValueError;
            default: return FormulaValue.ValueError;
        }
    }
}
