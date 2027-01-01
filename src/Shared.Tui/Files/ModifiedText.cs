using System.Globalization;
using System.Text;

namespace Shared.Tui.Files;

/// <summary>
/// The text of a modified time in a file list. The format is a .NET custom date and time format string, or null for the Automatic format: the
/// culture's short date and time, or yyyy-MM-dd HH:mm without a locale (the invariant culture). The text is split into runs that are dates or
/// times, so that a column can colour them apart (see <see cref="Split"/> and <see cref="Parts"/>).
/// </summary>
public static class ModifiedText
{
    // The format without a locale: the ISO date and the 24-hour time.
    private const string IsoDateTime = "yyyy-MM-dd HH:mm";

    // The widest the Modified column is, in columns. A longer format is cut with an ellipsis.
    private const int MaxWidth = 40;

    // The header of the column with its sort arrow: the column is never narrower than this.
    private const string Header = "Modified ▲";

    // The times of day measured for the widths: midnight and noon (the AM and PM texts, with the hours written as 12), and 23:59 (a two-digit hour).
    private static readonly TimeSpan[] SampleTimes = [new(0, 0, 0), new(12, 0, 0), new(23, 59, 0)];

    /// <summary>The formats offered to the user, besides Automatic.</summary>
    public static IReadOnlyList<string> Presets { get; } =
    [
        "yyyy-MM-dd HH:mm",
        "dd/MM/yyyy HH:mm",
        "dd/MM/yyyy hh:mm tt",
        "MM/dd/yyyy hh:mm tt",
        "dd MMM yyyy HH:mm",
        "dd-MMM-yyyy HH:mm",
    ];

    /// <summary>
    /// The .NET format string in use. Null gives the Automatic pattern: yyyy-MM-dd HH:mm in the invariant culture, else the culture's short date and
    /// short time. A single standard format letter (such as "g") is expanded to the pattern the culture gives it. A single hour letter is doubled, so
    /// that the hours of a column align (see <see cref="TwoDigitHours"/>).
    /// </summary>
    /// <param name="format">The format, or null for Automatic. Must be usable (see <see cref="Problem"/>).</param>
    /// <param name="culture">The culture of Automatic and of the names in the format.</param>
    public static string Pattern(string? format, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        if (format is null)
        {
            return IsInvariant(culture) ? IsoDateTime : TwoDigitHours(culture.DateTimeFormat.ShortDatePattern + " " + culture.DateTimeFormat.ShortTimePattern);
        }

        return TwoDigitHours(format.Length == 1 ? culture.DateTimeFormat.GetAllDateTimePatterns(format[0])[0] : format);
    }

    /// <summary>
    /// Whether two formats give the same pattern. A format saved with one-digit hours is the preset with two-digit hours, so the menu compares patterns.
    /// </summary>
    /// <param name="format">A format, or null for Automatic.</param>
    /// <param name="other">Another format, or null for Automatic.</param>
    /// <param name="culture">The culture both are applied in.</param>
    public static bool SamePattern(string? format, string? other, CultureInfo culture) => Pattern(format, culture) == Pattern(other, culture);

    /// <summary>
    /// Why a format cannot be used, or null when it can. A format is not usable when it is blank, when .NET refuses it, or when it has no date or time
    /// in it.
    /// </summary>
    /// <param name="format">The format the user typed or the settings give.</param>
    /// <param name="culture">The culture the format is applied in.</param>
    /// <returns>A short message for the user, or null.</returns>
    public static string? Problem(string format, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(culture);

        if (format.Trim().Length == 0)
        {
            return "The format is blank.";
        }

        try
        {
            IReadOnlyList<ModifiedRun> runs = Split(Pattern(format, culture));
            _ = Format(SampleDate(2026), runs, culture);
            return runs.Any(run => run.Kind != ModifiedRunKind.Literal) ? null : "The format has no date or time.";
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            // .NET refuses a format it does not know: a format string with a bad specifier, or a letter that is no standard format.
            return "Not a date format.";
        }
    }

    /// <summary>
    /// Splits a pattern into runs: each stretch of date specifiers (d, M, y, g and /) or time specifiers (h, H, m, s, f, F, t, z, K and :) is a
    /// run, and the literal text, quoted text and escaped characters after it belong to the same run. Literal text before the first specifier
    /// belongs to the first run. A pattern that alternates between dates and times gives one run for each change. Split a format once for a column,
    /// not once for each cell.
    /// </summary>
    /// <param name="pattern">The pattern in use (see <see cref="Pattern"/>).</param>
    public static IReadOnlyList<ModifiedRun> Split(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var runs = new List<ModifiedRun>();
        var text = new StringBuilder();
        ModifiedRunKind kind = ModifiedRunKind.Literal;
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\\' || c is '\'' or '"')
            {
                int end = QuotedEnd(pattern, i);
                text.Append(pattern, i, end - i);
                i = end;
                continue;
            }

            ModifiedRunKind specifier = KindOf(c);
            if (specifier == ModifiedRunKind.Literal)
            {
                text.Append(c);
                i++;
                continue;
            }

            if (kind != ModifiedRunKind.Literal && kind != specifier)
            {
                runs.Add(new ModifiedRun(text.ToString(), kind));
                text.Clear();
            }

            kind = specifier;
            text.Append(c);
            i++;
        }

        if (text.Length > 0)
        {
            runs.Add(new ModifiedRun(text.ToString(), kind));
        }

        return runs;
    }

    /// <summary>
    /// The text of a time in runs, each with its kind, so that a column can colour the date and the time apart. The texts together are
    /// <see cref="Format"/>.
    /// </summary>
    /// <param name="modified">The time shown.</param>
    /// <param name="runs">The runs of the pattern in use (see <see cref="Split"/>).</param>
    /// <param name="culture">The culture the names in the format are written in.</param>
    public static IReadOnlyList<(string Text, ModifiedRunKind Kind)> Parts(DateTime modified, IReadOnlyList<ModifiedRun> runs, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(culture);

        var parts = new List<(string Text, ModifiedRunKind Kind)>(runs.Count);
        foreach (ModifiedRun run in runs)
        {
            // A run of one character would be read as a standard format, so the % makes it a custom one.
            string format = run.Format.Length == 1 ? "%" + run.Format : run.Format;
            parts.Add((modified.ToString(format, culture), run.Kind));
        }

        return parts;
    }

    /// <summary>The time in the runs' format: the parts of <see cref="Parts"/> joined.</summary>
    /// <param name="modified">The time shown.</param>
    /// <param name="runs">The runs of the pattern in use (see <see cref="Split"/>).</param>
    /// <param name="culture">The culture the names in the format are written in.</param>
    public static string Format(DateTime modified, IReadOnlyList<ModifiedRun> runs, CultureInfo culture) =>
        string.Concat(Parts(modified, runs, culture).Select(part => part.Text));

    /// <summary>
    /// The width of the widest text the format gives over the samples: every month, the 28th, and midnight, noon and 23:59. It is at least the
    /// width of the header with its arrow, and at most <see cref="MaxWidth"/>.
    /// </summary>
    /// <param name="format">The format, or null for Automatic. Must be usable (see <see cref="Problem"/>).</param>
    /// <param name="culture">The culture the dates are formatted in.</param>
    /// <returns>The width in terminal columns.</returns>
    public static int Width(string? format, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        IReadOnlyList<ModifiedRun> runs = Split(Pattern(format, culture));
        int width = TextWidth.Columns(Header);
        for (int month = 1; month <= 12; month++)
        {
            foreach (TimeSpan time in SampleTimes)
            {
                width = Math.Max(width, TextWidth.Columns(Format(new DateTime(2026, month, 28) + time, runs, culture)));
            }
        }

        return Math.Min(MaxWidth, width);
    }

    /// <summary>The text of 31 December of a year at 16:05, in a format: what a settings view shows for the format.</summary>
    /// <param name="format">The format, or null for Automatic. Must be usable (see <see cref="Problem"/>).</param>
    /// <param name="year">The year of the sample.</param>
    /// <param name="culture">The culture the format is applied in.</param>
    public static string Sample(string? format, int year, CultureInfo culture) =>
        Format(SampleDate(year), Split(Pattern(format, culture)), culture);

    private static DateTime SampleDate(int year) => new(year, 12, 31, 16, 5, 0);

    // The end of a backslash escape or of a quoted text that starts at the index: the escaped character, or the closing quote. An unclosed quote
    // runs to the end of the pattern.
    private static int QuotedEnd(string pattern, int start)
    {
        if (pattern[start] == '\\')
        {
            return Math.Min(pattern.Length, start + 2);
        }

        int close = pattern.IndexOf(pattern[start], start + 1);
        return close < 0 ? pattern.Length : close + 1;
    }

    // The pattern with each single hour letter doubled, so that a column of times has two digits in every hour and the times align. A letter in quotes
    // or after a backslash is text. A doubled letter stays, and %h is the h that a custom format reads as a standard one, so it becomes hh.
    private static string TwoDigitHours(string pattern)
    {
        var result = new StringBuilder(pattern.Length + 2);
        int i = 0;
        while (i < pattern.Length)
        {
            char c = pattern[i];
            if (c == '\\' || c is '\'' or '"')
            {
                int end = QuotedEnd(pattern, i);
                result.Append(pattern, i, end - i);
                i = end;
                continue;
            }

            bool percent = c == '%' && i + 1 < pattern.Length && pattern[i + 1] is 'h' or 'H';
            int letter = percent ? i + 1 : i;
            if (pattern[letter] is not ('h' or 'H'))
            {
                result.Append(c);
                i++;
                continue;
            }

            int run = 1;
            while (letter + run < pattern.Length && pattern[letter + run] == pattern[letter]) run++;
            if (run == 1)
            {
                result.Append(pattern[letter], 2);
            }
            else
            {
                if (percent) result.Append('%');
                result.Append(pattern, letter, run);
            }

            i = letter + run;
        }

        return result.ToString();
    }

    private static ModifiedRunKind KindOf(char c) => c switch
    {
        'd' or 'M' or 'y' or 'g' or '/' => ModifiedRunKind.Date,
        'h' or 'H' or 'm' or 's' or 'f' or 'F' or 't' or 'z' or 'K' or ':' => ModifiedRunKind.Time,
        _ => ModifiedRunKind.Literal,
    };

    // The invariant culture is the one the environment gives when it sets no locale. Its name is empty.
    private static bool IsInvariant(CultureInfo culture) => culture.Name.Length == 0;
}
