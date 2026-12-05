using System.Globalization;
using System.Text;

namespace Dbx.Core.Execution;

/// <summary>
/// Formats a cell value as text, culture-invariantly, for the result grid (<see cref="Format"/>) and for the value viewer
/// (<see cref="Full"/>). Pure: no state, no UI.
/// </summary>
public static class ValueText
{
    /// <summary>The number of bytes of a binary value the grid shows.</summary>
    public const int GridBinaryBytes = 64;

    /// <summary>The number of bytes on one line of the value viewer's binary text.</summary>
    public const int FullBinaryBytesPerLine = 32;

    private const string Ellipsis = "…";
    private const string LineBreakMark = "↵";
    private const string TabMark = "→";
    private const string ControlMark = "·";

    /// <summary>
    /// The text of a value in the grid. Null gives null (the grid styles NULL itself). A string has its control characters
    /// replaced by visible marks; a binary value shows its first 64 bytes as <c>0x</c> hex and <c>…</c> when it is longer.
    /// Numbers, dates and GUIDs are invariant; an array (a PostgreSQL array) is <c>{a,b,c}</c> with its elements formatted the
    /// same way.
    /// </summary>
    /// <param name="value">The value as the reader returns it. DBNull is treated as null.</param>
    /// <returns>The text for the grid, or null for NULL.</returns>
    public static string? Format(object? value)
    {
        switch (value)
        {
            case null:
            case DBNull:
                return null;
            case string text:
                return ReplaceControls(text);
            case byte[] bytes:
                return GridBinary(bytes);
            case bool flag:
                return flag ? "true" : "false";
            case byte or sbyte or short or ushort or int or uint or long or ulong:
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            case decimal number:
                return number.ToString(CultureInfo.InvariantCulture);
            case double number:
                return number.ToString("R", CultureInfo.InvariantCulture);
            case float number:
                return number.ToString("R", CultureInfo.InvariantCulture);
            case DateTime dateTime:
                return DateTimeText(dateTime);
            case DateTimeOffset dateTimeOffset:
                return DateTimeText(dateTimeOffset.DateTime) + OffsetText(dateTimeOffset.Offset);
            case DateOnly date:
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            case TimeOnly time:
                return TimeOfDayText(time.Ticks);
            case TimeSpan span:
                return SpanText(span);
            case Guid guid:
                return guid.ToString("D", CultureInfo.InvariantCulture);
            case Array array:
                return ArrayText(array);
            default:
                return ReplaceControls(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
        }
    }

    /// <summary>
    /// The text of a value in the value viewer. A string is returned unchanged, real line breaks included. A binary value shows
    /// all its bytes as uppercase hex, 32 bytes to a line, the first line with the <c>0x</c> prefix. Other values are as
    /// <see cref="Format"/> gives them.
    /// </summary>
    /// <param name="value">The value as the reader returns it. DBNull is treated as null.</param>
    /// <returns>The full text, or null for NULL.</returns>
    public static string? Full(object? value)
    {
        return value switch
        {
            null or DBNull => null,
            string text => text,
            byte[] bytes => FullBinary(bytes),
            _ => Format(value),
        };
    }

    private static string? GridBinary(byte[] bytes)
    {
        int shown = Math.Min(bytes.Length, GridBinaryBytes);
        string hex = "0x" + Convert.ToHexString(bytes, 0, shown);
        return bytes.Length > GridBinaryBytes ? hex + Ellipsis : hex;
    }

    private static string FullBinary(byte[] bytes)
    {
        var text = new StringBuilder("0x");
        for (int start = 0; start < bytes.Length; start += FullBinaryBytesPerLine)
        {
            if (start > 0)
            {
                text.Append('\n');
            }

            int count = Math.Min(FullBinaryBytesPerLine, bytes.Length - start);
            text.Append(Convert.ToHexString(bytes, start, count));
        }

        return text.ToString();
    }

    // Replaces the control characters of a string. A carriage return that precedes a line feed is dropped, so CRLF shows as one mark.
    private static string ReplaceControls(string text)
    {
        if (!text.Any(IsControl))
        {
            return text;
        }

        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case '\n':
                    result.Append(LineBreakMark);
                    break;
                case '\r':
                    if (i + 1 >= text.Length || text[i + 1] != '\n')
                    {
                        result.Append(LineBreakMark);
                    }

                    break;
                case '\t':
                    result.Append(TabMark);
                    break;
                default:
                    result.Append(IsControl(c) ? ControlMark : c.ToString());
                    break;
            }
        }

        return result.ToString();
    }

    // The C0 and C1 controls, and DEL (0x7F), which terminals draw as nothing useful.
    private static bool IsControl(char c) => c < 0x20 || (c >= 0x7F && c <= 0x9F);

    private static string DateTimeText(DateTime value)
    {
        return value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + FractionText(value.Ticks);
    }

    private static string OffsetText(TimeSpan offset)
    {
        TimeSpan magnitude = offset.Duration();
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        return " " + sign + TwoDigits(magnitude.Hours) + ":" + TwoDigits(magnitude.Minutes);
    }

    private static string TimeOfDayText(long ticks)
    {
        var time = new TimeSpan(ticks);
        return TwoDigits(time.Hours) + ":" + TwoDigits(time.Minutes) + ":" + TwoDigits(time.Seconds) + FractionText(ticks);
    }

    // A TimeSpan with days is d.HH:mm:ss; a negative span has a leading minus. The arithmetic is unsigned so TimeSpan.MinValue is safe.
    private static string SpanText(TimeSpan span)
    {
        long ticks = span.Ticks;
        string sign = ticks < 0 ? "-" : string.Empty;
        ulong magnitude = ticks < 0 ? (ulong)(-(ticks + 1)) + 1UL : (ulong)ticks;
        const ulong ticksPerSecond = (ulong)TimeSpan.TicksPerSecond;
        const ulong ticksPerDay = (ulong)TimeSpan.TicksPerDay;
        ulong days = magnitude / ticksPerDay;
        ulong dayRest = magnitude % ticksPerDay;
        int hours = (int)(dayRest / (ticksPerSecond * 3600UL));
        int minutes = (int)(dayRest / (ticksPerSecond * 60UL) % 60UL);
        int seconds = (int)(dayRest / ticksPerSecond % 60UL);
        string daysText = days > 0 ? days.ToString(CultureInfo.InvariantCulture) + "." : string.Empty;
        long fractionTicks = (long)(magnitude % ticksPerSecond);
        return sign + daysText + TwoDigits(hours) + ":" + TwoDigits(minutes) + ":" + TwoDigits(seconds) + FractionText(fractionTicks);
    }

    // The fraction of a second in 100 ns ticks: nothing when zero, else "." and the seven digits without trailing zeros.
    private static string FractionText(long ticks)
    {
        long fraction = ticks % TimeSpan.TicksPerSecond;
        if (fraction == 0)
        {
            return string.Empty;
        }

        return "." + fraction.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    private static string TwoDigits(int value) => value.ToString("D2", CultureInfo.InvariantCulture);

    // {a,b,c}, one level per dimension: a jagged array nests through its element values.
    private static string ArrayText(Array array)
    {
        var text = new StringBuilder();
        AppendDimension(text, array, 0, new int[array.Rank]);
        return text.ToString();
    }

    private static void AppendDimension(StringBuilder text, Array array, int dimension, int[] index)
    {
        text.Append('{');
        int lower = array.GetLowerBound(dimension);
        int length = array.GetLength(dimension);
        for (int i = 0; i < length; i++)
        {
            if (i > 0)
            {
                text.Append(',');
            }

            index[dimension] = lower + i;
            if (dimension + 1 < array.Rank)
            {
                AppendDimension(text, array, dimension + 1, index);
            }
            else
            {
                text.Append(Format(array.GetValue(index)) ?? "NULL");
            }
        }

        text.Append('}');
    }
}
