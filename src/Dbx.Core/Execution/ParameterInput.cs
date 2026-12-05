using System.Globalization;
using System.Text.RegularExpressions;
using Dbx.Core.Config;

namespace Dbx.Core.Execution;

/// <summary>
/// Converts the text of a parameter field in the parameters dialog to the value to bind, and back. Parsing is exact and strict,
/// culture-invariant, and never guesses: a text that is not in the form of its type is an error that names the text.
/// </summary>
public static class ParameterInput
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string DateTimeCanonicalFormat = "yyyy-MM-dd HH:mm:ss.FFFFFFF";

    // Only ASCII digits, whatever the culture: the shape is checked before the value is parsed.
    private static readonly Regex DatePattern = new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}\z", RegexOptions.CultureInvariant);

    private static readonly Regex DateTimePattern = new(
        @"^[0-9]{4}-[0-9]{2}-[0-9]{2}[ T][0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,7})?)?\z",
        RegexOptions.CultureInvariant);

    private static readonly string[] DateTimeFormats = ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm:ss.FFFFFFF"];

    /// <summary>
    /// Converts the text of a field to the value of its type. The forms are: text as it is (empty allowed); a whole number with
    /// optional sign and surrounding spaces, as a <see cref="long"/>; a decimal number with optional sign and a point, as a
    /// <see cref="decimal"/>; <c>true</c>, <c>false</c>, <c>1</c> or <c>0</c> ignoring case, as a <see cref="bool"/>; a date
    /// <c>yyyy-MM-dd</c>, as a <see cref="DateOnly"/>; a date and time <c>yyyy-MM-dd HH:mm</c> with optional seconds and up to seven
    /// fraction digits, the space optionally written as <c>T</c>, as a <see cref="DateTime"/> of kind unspecified.
    /// </summary>
    /// <param name="type">The type the field takes.</param>
    /// <param name="text">The text the user typed.</param>
    /// <returns>The value to bind: a string, long, decimal, bool, DateOnly or DateTime.</returns>
    /// <exception cref="DbxException">The text is not in the form of the type.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not a known type.</exception>
    public static object? Parse(ParameterType type, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        switch (type)
        {
            case ParameterType.Text:
                return text;

            case ParameterType.Int:
                if (long.TryParse(text.Trim(' '), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
                {
                    return whole;
                }

                throw new DbxException("'" + text + "' is not a whole number");

            case ParameterType.Decimal:
                if (decimal.TryParse(
                        text,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out decimal number))
                {
                    return number;
                }

                throw new DbxException("'" + text + "' is not a decimal number");

            case ParameterType.Bool:
                if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase) || text == "1")
                {
                    return true;
                }

                if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || text == "0")
                {
                    return false;
                }

                throw new DbxException("'" + text + "' is not true or false");

            case ParameterType.Date:
                if (DatePattern.IsMatch(text)
                    && DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
                {
                    return date;
                }

                throw new DbxException("'" + text + "' is not a date (yyyy-MM-dd)");

            case ParameterType.DateTime:
                if (DateTimePattern.IsMatch(text))
                {
                    string normalized = text.Replace('T', ' ');
                    if (DateTime.TryParseExact(
                            normalized,
                            DateTimeFormats,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.None,
                            out DateTime moment))
                    {
                        return DateTime.SpecifyKind(moment, DateTimeKind.Unspecified);
                    }
                }

                throw new DbxException("'" + text + "' is not a date and time (yyyy-MM-dd HH:mm:ss)");

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "not a known parameter type");
        }
    }

    /// <summary>
    /// The dialog text of a value: the inverse of <see cref="Parse"/> for the canonical forms. A date is <c>yyyy-MM-dd</c>, a
    /// date and time is <c>yyyy-MM-dd HH:mm:ss</c> with the fraction (without trailing zeros) when there is one, a decimal keeps
    /// its scale, and null is the empty text.
    /// </summary>
    /// <param name="type">The type of the field.</param>
    /// <param name="value">The value, of the type's CLR type; null gives the empty text.</param>
    /// <returns>The text of the field.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not of the CLR type of <paramref name="type"/>.</exception>
    public static string Format(ParameterType type, object? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return (type, value) switch
        {
            (ParameterType.Text, string text) => text,
            (ParameterType.Int, long whole) => whole.ToString(CultureInfo.InvariantCulture),
            (ParameterType.Decimal, decimal number) => number.ToString(CultureInfo.InvariantCulture),
            (ParameterType.Bool, bool flag) => flag ? "true" : "false",
            (ParameterType.Date, DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture),
            (ParameterType.DateTime, DateTime moment) => moment.ToString(DateTimeCanonicalFormat, CultureInfo.InvariantCulture),
            _ => throw new ArgumentException(
                "a value of " + value.GetType().Name + " is not a " + type + " value", nameof(value)),
        };
    }
}
