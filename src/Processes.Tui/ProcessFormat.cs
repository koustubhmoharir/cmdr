using System.Globalization;
using Shared.Tui;
using Shared.Tui.Files;

namespace Processes.Tui;

/// <summary>The texts of the values of a process.</summary>
internal static class ProcessFormat
{
    private const double Kilobyte = 1024;

    /// <summary>A size in the compact form of a narrow column: <c>410 MB</c>, <c>2.3 GB</c>. The unit is the one that <see cref="SizeColors"/> colours by.</summary>
    public static string Size(long bytes)
    {
        var culture = CultureInfo.CurrentCulture;
        var unit = ByteSize.Magnitude(bytes);
        if (unit == SizeFormat.Bytes) return bytes.ToString(culture) + " B";
        if (unit == SizeFormat.Gigabytes) return (bytes / (Kilobyte * Kilobyte * Kilobyte)).ToString("0.0", culture) + " GB";
        double value = bytes / (unit == SizeFormat.Kilobytes ? Kilobyte : Kilobyte * Kilobyte);
        // A whole number never reads 1024 of a unit.
        return Math.Min(1023, Math.Round(value, MidpointRounding.AwayFromZero)).ToString("0", culture)
            + (unit == SizeFormat.Kilobytes ? " KB" : " MB");
    }

    public static string Percent(double share) => share.ToString("0.0", CultureInfo.CurrentCulture);

    /// <summary>A rate, <c>–</c> for none and <c>—</c> when it is withheld.</summary>
    public static string Rate(double? rate) => rate switch
    {
        null => "—",
        < 1 => "–",
        { } value => Size((long)value) + "/s",
    };

    /// <summary>The used memory of the whole: <c>21.4 of 32 GB</c>.</summary>
    public static string Memory(long used, long total)
    {
        const double giga = Kilobyte * Kilobyte * Kilobyte;
        var culture = CultureInfo.CurrentCulture;
        return $"{(used / giga).ToString("0.0", culture)} of {(total / giga).ToString("0.#", culture)} GB";
    }

    /// <summary>The arguments on one line, with those that contain blanks in quotes.</summary>
    public static string Command(IReadOnlyList<string> arguments) => TextWidth.Clean(string.Join(' ', arguments.Select(Quoted)));

    private static string Quoted(string argument) =>
        argument.Length > 0 && !argument.Any(char.IsWhiteSpace) ? argument : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
