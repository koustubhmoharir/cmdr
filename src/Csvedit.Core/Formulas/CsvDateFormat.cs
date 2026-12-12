using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Csvedit.Core.Formulas;

/// <summary>Recognizes invariant date formats without guessing an ambiguous numeric date order.</summary>
public static class CsvDateFormat
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private static readonly Regex DateParts = new(
        @"^(?<a>\d{1,4}|[A-Za-z]+)(?<s>[/\.\- ])(?<b>\d{1,2}|[A-Za-z]+)(?<comma>,?)(?<s2>[/\.\- ])(?<c>\d{1,4})(?<rest>.*)$",
        RegexOptions.CultureInvariant);
    private static readonly Regex Compact = new(@"^\d{8}$", RegexOptions.CultureInvariant);
    private static readonly Regex Time = new(
        @"^(?<join>T| )(?<hour>\d{1,2}):(?<minute>\d{2})(?::(?<second>\d{2})(?:\.(?<fraction>\d{1,7}))?)?(?<ampm> ?(?:AM|PM|am|pm))?(?<zone>Z|[+-]\d{2}:\d{2})?$",
        RegexOptions.CultureInvariant);

    public static string? Infer(IReadOnlyList<string> values, bool withTime) => Infer(values, withTime, out _);

    public static string? Infer(IReadOnlyList<string> values, bool withTime, out bool ambiguous)
    {
        ambiguous = false;
        var sample = values.Take(100).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToArray();
        if (sample.Length == 0) return null;

        var candidates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in sample)
            foreach (var candidate in Candidates(value, withTime))
                candidates.Add(candidate);

        var bestScore = 0;
        string? best = null;
        var tied = false;
        foreach (var candidate in candidates)
        {
            var score = sample.Count(value => Matches(value, candidate, withTime));
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
                tied = false;
            }
            else if (score == bestScore && score > 0)
                tied = true;
        }
        if (bestScore * 10 < sample.Length * 9) return null;
        ambiguous = tied;
        return tied ? null : best;
    }

    public static bool Matches(string value, string format, bool withTime)
    {
        if (string.IsNullOrWhiteSpace(format) || string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            if (DateTimeOffset.TryParseExact(value.Trim(), format, Culture,
                DateTimeStyles.AllowWhiteSpaces, out _)) return true;
            var dateOnly = withTime ? DateOnlyPrefix(format) : null;
            return dateOnly != null && DateTimeOffset.TryParseExact(value.Trim(), dateOnly, Culture,
                DateTimeStyles.AllowWhiteSpaces, out _);
        }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }

    public static bool IsValid(string format, bool withTime)
    {
        if (string.IsNullOrWhiteSpace(format) || format.Length == 1) return false;
        var year = false;
        var month = false;
        var day = false;
        var hour = false;
        var minute = false;
        var quote = '\0';
        for (var i = 0; i < format.Length; i++)
        {
            var ch = format[i];
            if (ch == '\\')
            {
                if (++i >= format.Length) return false;
                continue;
            }
            if (quote != '\0')
            {
                if (ch == quote) quote = '\0';
                continue;
            }
            if (ch is '\'' or '"') { quote = ch; continue; }
            if (ch == '%')
            {
                if (++i >= format.Length || format[i] == '%') return false;
                ch = format[i];
            }
            var count = 1;
            while (i + 1 < format.Length && format[i + 1] == ch) { count++; i++; }
            switch (ch)
            {
                case 'y': year = true; break;
                case 'M': month = true; break;
                case 'd': if (count <= 2) day = true; break;
                case 'H': case 'h': hour = true; break;
                case 'm': minute = true; break;
            }
        }
        if (quote != '\0' || !year || !month || !day || (withTime && (!hour || !minute))) return false;
        try
        {
            var example = new DateTimeOffset(2024, 11, 23, 15, 47, 52, TimeSpan.FromHours(2));
            var formatted = example.ToString(format, Culture);
            return DateTimeOffset.TryParseExact(formatted, format, Culture, DateTimeStyles.None, out _);
        }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }

    // Generated timestamp patterns have a literal space or T before the clock.
    internal static string? DateOnlyPrefix(string format)
    {
        var time = format.IndexOf("TH:", StringComparison.Ordinal);
        if (time < 0) time = format.IndexOf("Th:", StringComparison.Ordinal);
        if (time < 0) time = format.IndexOf(" H:", StringComparison.Ordinal);
        if (time < 0) time = format.IndexOf(" h:", StringComparison.Ordinal);
        return time > 0 ? format[..time] : null;
    }

    private static IEnumerable<string> Candidates(string value, bool withTime)
    {
        var timePattern = "";
        var date = value;
        if (withTime)
        {
            // The time starts with a colon-bearing clock, so spaces in a date are harmless.
            var match = Regex.Match(value, @"(?:T| )\d{1,2}:\d{2}.*$", RegexOptions.CultureInvariant);
            if (!match.Success) yield break;
            var time = Time.Match(match.Value);
            if (!time.Success) yield break;
            date = value[..match.Index];
            var builder = new StringBuilder(time.Groups["join"].Value);
            builder.Append(time.Groups["ampm"].Success ? "h:mm" : "H:mm");
            if (time.Groups["second"].Success) builder.Append(":ss");
            if (time.Groups["fraction"].Success) builder.Append('.').Append('F', 7);
            if (time.Groups["ampm"].Success)
            {
                if (time.Groups["ampm"].Value.StartsWith(' ')) builder.Append(' ');
                builder.Append("tt");
            }
            if (time.Groups["zone"].Success) builder.Append('K');
            timePattern = builder.ToString();
        }
        if (Compact.IsMatch(date))
        {
            yield return "yyyyMMdd" + timePattern;
            yield return "ddMMyyyy" + timePattern;
            yield return "MMddyyyy" + timePattern;
            yield break;
        }
        var parts = DateParts.Match(date);
        if (!parts.Success || parts.Groups["rest"].Length != 0) yield break;
        var a = parts.Groups["a"].Value;
        var b = parts.Groups["b"].Value;
        var c = parts.Groups["c"].Value;
        var s1 = parts.Groups["s"].Value;
        var s2 = parts.Groups["comma"].Value + parts.Groups["s2"].Value;
        string Month(string s) => s.Length <= 3 ? "MMM" : "MMMM";
        if (a.Length == 4 && int.TryParse(a, out _))
            yield return "yyyy" + s1 + (int.TryParse(b, out _) ? "M" : Month(b)) + s2 + "d" + timePattern;
        else if ((c.Length == 4 || c.Length == 2) && int.TryParse(c, out _))
        {
            var year = c.Length == 4 ? "yyyy" : "yy";
            if (!int.TryParse(a, out _))
                yield return Month(a) + s1 + "d" + s2 + year + timePattern;
            else if (!int.TryParse(b, out _))
                yield return "d" + s1 + Month(b) + s2 + year + timePattern;
            else
            {
                yield return "d" + s1 + "M" + s2 + year + timePattern;
                yield return "M" + s1 + "d" + s2 + year + timePattern;
            }
        }
    }
}
