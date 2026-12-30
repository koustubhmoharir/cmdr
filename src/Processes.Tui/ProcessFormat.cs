using System.Globalization;
using Shared.Tui;
using Shared.Tui.Files;

namespace Processes.Tui;

/// <summary>The texts of the values of a process.</summary>
internal static class ProcessFormat
{
    private const double Kilobyte = 1024;
    private const double Giga = Kilobyte * Kilobyte * Kilobyte;

    /// <summary>A size in the compact form of a narrow column: <c>410 MB</c>, <c>2.3 GB</c>. The unit is the one that <see cref="SizeColors"/> colours by.</summary>
    public static string Size(long bytes)
    {
        var culture = CultureInfo.CurrentCulture;
        var unit = ByteSize.Magnitude(bytes);
        if (unit == SizeFormat.Bytes) return bytes.ToString(culture) + " B";
        if (unit == SizeFormat.Gigabytes) return (bytes / Giga).ToString("0.0", culture) + " GB";
        double value = bytes / (unit == SizeFormat.Kilobytes ? Kilobyte : Kilobyte * Kilobyte);
        // A whole number never reads 1024 of a unit.
        return Math.Min(1023, Math.Round(value, MidpointRounding.AwayFromZero)).ToString("0", culture)
            + (unit == SizeFormat.Kilobytes ? " KB" : " MB");
    }

    /// <summary>A size in a column: <c>–</c> for none and <c>—</c> when it is withheld.</summary>
    public static string Column(long? bytes) => bytes switch { null => "—", 0 => "–", { } value => Size(value) };

    /// <summary>A count in a column, with <c>–</c> and <c>—</c> as <see cref="Column"/>.</summary>
    public static string Count(int? count) => count switch { null => "—", 0 => "–", { } value => value.ToString(CultureInfo.CurrentCulture) };

    public static string Percent(double share) => share.ToString("0.0", CultureInfo.CurrentCulture);

    /// <summary>A rate, <c>–</c> for none and <c>—</c> when it is withheld.</summary>
    public static string Rate(double? rate) => rate switch
    {
        null => "—",
        < 1 => "–",
        { } value => Size((long)value) + "/s",
    };

    /// <summary>A processor time: <c>4:05</c>, or <c>1:02:03</c> from an hour.</summary>
    public static string Time(TimeSpan time)
    {
        long seconds = (long)Math.Max(0, time.TotalSeconds);
        return seconds >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }

    /// <summary>A start time: <c>14:05</c> today, else <c>28-Dec</c>, with the year when it is another one.</summary>
    public static string Started(DateTimeOffset started, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(started, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone);
        string format = local.Date == today.Date ? "HH:mm" : local.Year == today.Year ? "dd-MMM" : "dd-MMM-yyyy";
        return local.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>The used memory of the whole: <c>21.4 of 32 GB</c>.</summary>
    public static string Memory(long used, long total)
    {
        var culture = CultureInfo.CurrentCulture;
        return $"{(used / Giga).ToString("0.0", culture)} of {(total / Giga).ToString("0.#", culture)} GB";
    }

    /// <summary>The used swap of the whole: <c>0 of 6 GB</c>.</summary>
    public static string Swap(long used, long total)
    {
        var culture = CultureInfo.CurrentCulture;
        return $"{(used / Giga).ToString("0.#", culture)} of {(total / Giga).ToString("0.#", culture)} GB";
    }

    /// <summary>The arguments on one line, with those that contain blanks in quotes.</summary>
    public static string Command(IReadOnlyList<string> arguments) => TextWidth.Clean(string.Join(' ', arguments.Select(Quoted)));

    private static string Quoted(string argument) =>
        argument.Length > 0 && !argument.Any(char.IsWhiteSpace) ? argument : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
