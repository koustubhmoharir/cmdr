using System.Globalization;

namespace Shared.Tui.Files;

/// <summary>
/// Formats a byte count for a file list: whole bytes below 1 KB, then one decimal in the largest binary unit that keeps the number under
/// 1,024. Binary units (powers of 1,024) are used, as file managers show them.
/// </summary>
public static class ByteSize
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB", "EB"];

    // The size of one unit in bytes, and so the least size that is not in bytes.
    private const long Kilobyte = 1024;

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

        if (bytes < Kilobyte)
        {
            return bytes.ToString("N0", culture) + " B";
        }

        int unit = UnitOf(bytes, out double value);
        return Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.0", culture) + " " + Units[unit];
    }

    /// <summary>
    /// The unit that <see cref="Format"/> shows a size in, as a fixed unit: bytes below 1 KB, then KB, MB and GB. A size of a terabyte or more is GB,
    /// so that the largest files have one colour. The unit is the same one that rounding gives, so 1,023.95 KB is MB.
    /// </summary>
    /// <param name="bytes">The size in bytes. Not negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is negative.</exception>
    public static SizeFormat Magnitude(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        if (bytes < Kilobyte)
        {
            return SizeFormat.Bytes;
        }

        return UnitOf(bytes, out _) switch
        {
            0 => SizeFormat.Kilobytes,
            1 => SizeFormat.Megabytes,
            _ => SizeFormat.Gigabytes,
        };
    }

    // The index in Units of the unit a size of at least 1 KB is shown in, and its number in that unit. A number that would round to 1,024 moves
    // to the next unit, so it is never shown as 1,024.0 of a unit.
    private static int UnitOf(long bytes, out double value)
    {
        value = bytes / (double)Kilobyte;
        int unit = 0;
        while (unit < Units.Length - 1 && Math.Round(value, 1, MidpointRounding.AwayFromZero) >= 1024)
        {
            value /= 1024;
            unit++;
        }

        return unit;
    }

    /// <summary>
    /// The size as a number in a fixed unit, with no unit after it, for a column whose header names the unit. The digits are grouped in the
    /// culture's way, and bytes have no decimals, kilobytes one and megabytes or gigabytes two. A size that is not zero but would round to zero
    /// shows as "&lt;0.1" or "&lt;0.01", so that a small file does not read as empty. Zero shows "0".
    /// </summary>
    /// <param name="bytes">The size in bytes. Not negative.</param>
    /// <param name="unit">The unit. <see cref="SizeFormat.Automatic"/> has no fixed unit and is rejected (use <see cref="Format"/>).</param>
    /// <param name="culture">The culture of the digit grouping and the decimal separator.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is negative, or <paramref name="unit"/> is Automatic.</exception>
    public static string Number(long bytes, SizeFormat unit, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        (double divisor, int decimals) = unit switch
        {
            SizeFormat.Bytes => (1.0, 0),
            SizeFormat.Kilobytes => (1024.0, 1),
            SizeFormat.Megabytes => (1024.0 * 1024, 2),
            SizeFormat.Gigabytes => (1024.0 * 1024 * 1024, 2),
            _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Automatic has no fixed unit; use Format."),
        };

        if (bytes == 0)
        {
            return "0";
        }

        double value = bytes / divisor;
        if (Math.Round(value, decimals, MidpointRounding.AwayFromZero) == 0)
        {
            return "<" + (1.0 / Math.Pow(10, decimals)).ToString("N" + decimals, culture);
        }

        return value.ToString("N" + decimals, culture);
    }
}
