using System.Globalization;

namespace Shared.Tui.Files;

/// <summary>
/// Formats a byte count for a file list: whole bytes below 1 KB, then one decimal in the largest binary unit that keeps the number under
/// 1,024. Binary units (powers of 1,024) are used, as file managers show them.
/// </summary>
public static class ByteSize
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB", "EB"];

    /// <summary>
    /// The size as text, such as "0 B", "1,023 B", "1.5 KB" or "1.0 MB". A value that would round to 1,024.0 in its unit moves to the next
    /// unit, so the text never reads "1024.0 KB".
    /// </summary>
    /// <param name="bytes">The size in bytes. Not negative.</param>
    /// <param name="culture">The culture of the digit grouping and the decimal separator.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is negative.</exception>
    public static string Format(long bytes, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        if (bytes < 1024)
        {
            return bytes.ToString("N0", culture) + " B";
        }

        double value = bytes / 1024.0;
        int unit = 0;
        while (unit < Units.Length - 1 && Math.Round(value, 1, MidpointRounding.AwayFromZero) >= 1024)
        {
            value /= 1024;
            unit++;
        }

        return Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.0", culture) + " " + Units[unit];
    }
}
