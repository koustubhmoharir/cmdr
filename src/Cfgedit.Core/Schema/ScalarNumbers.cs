using System.Globalization;
using System.Numerics;

namespace Cfgedit.Core.Schema;

/// <summary>
/// Converts the source text of a YAML or TOML number to an exact <see cref="JsonNumber"/>. The text is the one the document model already
/// accepted as that kind (the YAML core schema's integer or float, or a TOML integer or float), so the grammar is not checked again here.
/// The conversion reads what <see cref="JsonNumber.TryParse"/> refuses: leading zeros, a leading <c>+</c> on a YAML float, <c>0o</c>, <c>0b</c>,
/// underscores, and the non-finite spellings (<c>.inf</c>, <c>+inf</c>, <c>nan</c>). Every finite value is exact: the digits are kept, not
/// a binary float.
/// </summary>
internal static class ScalarNumbers
{
    /// <summary>
    /// A YAML number, as the YAML core schema spells it: an optionally signed decimal (with an optional fraction and exponent), <c>0o</c> octal,
    /// <c>0x</c> hexadecimal, <c>.inf</c> and <c>.nan</c> in their three letter cases. The sign goes before a decimal only.
    /// </summary>
    /// <returns>False when the text is not one of these, or its exponent is out of the range that <see cref="JsonNumber"/> holds.</returns>
    internal static bool TryYaml(string text, out JsonNumber value)
    {
        ArgumentNullException.ThrowIfNull(text);
        switch (text)
        {
            case ".inf" or ".Inf" or ".INF" or "+.inf" or "+.Inf" or "+.INF":
                value = JsonNumber.PositiveInfinity;
                return true;
            case "-.inf" or "-.Inf" or "-.INF":
                value = JsonNumber.NegativeInfinity;
                return true;
            case ".nan" or ".NaN" or ".NAN":
                value = JsonNumber.NaN;
                return true;
        }

        if (text.StartsWith("0o", StringComparison.Ordinal))
        {
            return TryRadix(text.AsSpan(2), 8, negative: false, out value);
        }

        if (text.StartsWith("0x", StringComparison.Ordinal))
        {
            return TryRadix(text.AsSpan(2), 16, negative: false, out value);
        }

        return TryDecimal(text, out value);
    }

    /// <summary>
    /// A TOML integer or float: underscores are removed; a sign is allowed on a decimal and on <c>inf</c> and <c>nan</c>; <c>0x</c>, <c>0o</c> and
    /// <c>0b</c> are unsigned integers.
    /// </summary>
    /// <returns>False when the text is not a number of these forms, or its exponent is out of range.</returns>
    internal static bool TryToml(string text, out JsonNumber value)
    {
        ArgumentNullException.ThrowIfNull(text);
        string body = text.Replace("_", string.Empty, StringComparison.Ordinal);
        bool negative = body.StartsWith('-');
        if (body.StartsWith('+') || body.StartsWith('-'))
        {
            body = body[1..];
        }

        switch (body)
        {
            case "inf":
                value = negative ? JsonNumber.NegativeInfinity : JsonNumber.PositiveInfinity;
                return true;
            case "nan":
                value = JsonNumber.NaN;
                return true;
        }

        if (body.StartsWith("0x", StringComparison.Ordinal))
        {
            return TryRadix(body.AsSpan(2), 16, negative, out value);
        }

        if (body.StartsWith("0o", StringComparison.Ordinal))
        {
            return TryRadix(body.AsSpan(2), 8, negative, out value);
        }

        if (body.StartsWith("0b", StringComparison.Ordinal))
        {
            return TryRadix(body.AsSpan(2), 2, negative, out value);
        }

        return TryDecimal((negative ? "-" : string.Empty) + body, out value);
    }

    /// <summary>
    /// A signed decimal with an optional fraction and exponent, such as <c>-007.50e+3</c>, <c>+.5</c> or <c>1.</c>. The integer digits lose their
    /// leading zeros (an empty integer part is 0), and the rest is passed on unchanged, so the value is exact.
    /// </summary>
    private static bool TryDecimal(string text, out JsonNumber value)
    {
        value = default;
        int index = 0;
        bool negative = false;
        if (text.Length > 0 && (text[0] == '+' || text[0] == '-'))
        {
            negative = text[0] == '-';
            index = 1;
        }

        int integerStart = index;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
        }

        string integer = text[integerStart..index].TrimStart('0');
        if (integer.Length == 0)
        {
            integer = "0";
        }

        string canonical = (negative ? "-" : string.Empty) + integer + text[index..];
        return JsonNumber.TryParse(canonical, out value);
    }

    /// <summary>
    /// The digits of an integer in a radix (2, 8 or 16), as an exact integer. The digits are added in chunks, so a long literal costs fewer
    /// multiplications of the growing value. A digit out of the radix is refused.
    /// </summary>
    private static bool TryRadix(ReadOnlySpan<char> digits, int radix, bool negative, out JsonNumber value)
    {
        value = default;
        if (digits.Length == 0)
        {
            return false;
        }

        // The most digits whose value is below 2^60, so each chunk fits in a long.
        int chunkLength = radix switch
        {
            2 => 60,
            8 => 20,
            _ => 15,
        };
        BigInteger total = BigInteger.Zero;
        for (int start = 0; start < digits.Length; start += chunkLength)
        {
            int count = Math.Min(chunkLength, digits.Length - start);
            long part = 0;
            long scale = 1;
            for (int offset = 0; offset < count; offset++)
            {
                int digit = DigitValue(digits[start + offset]);
                if (digit < 0 || digit >= radix)
                {
                    return false;
                }

                part = (part * radix) + digit;
                scale *= radix;
            }

            total = (total * scale) + part;
        }

        if (negative)
        {
            total = -total;
        }

        return JsonNumber.TryParse(total.ToString(CultureInfo.InvariantCulture), out value);
    }

    private static int DigitValue(char c)
    {
        if (c is >= '0' and <= '9')
        {
            return c - '0';
        }

        if (c is >= 'a' and <= 'f')
        {
            return c - 'a' + 10;
        }

        if (c is >= 'A' and <= 'F')
        {
            return c - 'A' + 10;
        }

        return -1;
    }
}
