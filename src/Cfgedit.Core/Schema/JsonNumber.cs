using System.Globalization;
using System.Numerics;

namespace Cfgedit.Core.Schema;

/// <summary>Whether a number is a multiple of a divisor, as far as the check can tell. See <see cref="JsonNumber.IsMultipleOf"/>.</summary>
public enum MultipleOfResult
{
    /// <summary>The number is a multiple of the divisor.</summary>
    Yes,

    /// <summary>The number is not a multiple of the divisor.</summary>
    No,

    /// <summary>The exponents differ by more than <see cref="JsonNumber.MaxExponentGap"/>, so the check is not made.</summary>
    TooLarge,
}

/// <summary>
/// A JSON number with its exact value. A finite number is <c>Mantissa × 10^Exponent</c>, normalised so that the mantissa has
/// no trailing decimal zeros; zero is 0 × 10^0, so <c>-0</c> and <c>0</c> are the same value. The non-finite values that JSON5
/// allows are <see cref="PositiveInfinity"/>, <see cref="NegativeInfinity"/> and <see cref="NaN"/>.
/// </summary>
/// <remarks>
/// The text is never converted to a floating-point number, so <c>0.1</c> and <c>0.10</c> are exact and <c>0.3</c> is a multiple of
/// <c>0.1</c>. No power of ten above <see cref="MaxExponentGap"/> is ever built.
/// </remarks>
public readonly struct JsonNumber : IEquatable<JsonNumber>
{
    /// <summary>The largest magnitude of the normalised exponent that <see cref="TryParse"/> accepts.</summary>
    public const int MaxExponent = 1_000_000_000;

    /// <summary>The largest exponent gap that <see cref="IsMultipleOf"/> checks. A wider gap gives <see cref="MultipleOfResult.TooLarge"/>.</summary>
    public const int MaxExponentGap = 10_000;

    // Past this the exponent is only known to be out of range, so the digits are no longer added up (no overflow).
    private const long ExponentSaturation = 1_000_000_000_000_000;

    private readonly NumberClass _class;
    private readonly BigInteger _mantissa;
    private readonly int _exponent;
    private readonly int _digits;

    private JsonNumber(NumberClass numberClass, BigInteger mantissa, int exponent, int digits)
    {
        _class = numberClass;
        _mantissa = mantissa;
        _exponent = exponent;
        _digits = digits;
    }

    private enum NumberClass
    {
        Finite,
        PositiveInfinity,
        NegativeInfinity,
        NaN,
    }

    /// <summary>The positive infinity that JSON5 writes as <c>Infinity</c> or <c>+Infinity</c>.</summary>
    public static JsonNumber PositiveInfinity { get; } = new(NumberClass.PositiveInfinity, BigInteger.Zero, 0, 0);

    /// <summary>The negative infinity that JSON5 writes as <c>-Infinity</c>.</summary>
    public static JsonNumber NegativeInfinity { get; } = new(NumberClass.NegativeInfinity, BigInteger.Zero, 0, 0);

    /// <summary>The JSON5 <c>NaN</c>. It is also what <c>+NaN</c> and <c>-NaN</c> give.</summary>
    public static JsonNumber NaN { get; } = new(NumberClass.NaN, BigInteger.Zero, 0, 0);

    /// <summary>True for a finite number. False for the infinities and <see cref="NaN"/>.</summary>
    public bool IsFinite => _class == NumberClass.Finite;

    /// <summary>The mantissa of a finite number, normalised so that it has no trailing decimal zeros. Zero for a non-finite value.</summary>
    public BigInteger Mantissa => _mantissa;

    /// <summary>The exponent of a finite number, after normalisation. Zero for zero and for a non-finite value.</summary>
    public int Exponent => _exponent;

    /// <summary>
    /// Parses a number in the JSON grammar, plus the JSON5 additions: a leading <c>+</c>, a leading or trailing decimal point
    /// (<c>.5</c>, <c>5.</c>), hexadecimal integers with an optional sign (<c>0x1F</c>, <c>-0x1f</c>), <c>Infinity</c>,
    /// <c>+Infinity</c>, <c>-Infinity</c>, <c>NaN</c>, <c>+NaN</c> and <c>-NaN</c>. Leading zeros are refused except a single
    /// <c>0</c>, as in JSON5. Surrounding whitespace is refused. The spellings are case-sensitive, except for the <c>e</c> and <c>x</c>.
    /// </summary>
    /// <remarks>
    /// The normalised exponent must be within ±<see cref="MaxExponent"/>. A zero has no exponent to check, so <c>0e2000000000</c>
    /// parses as zero.
    /// </remarks>
    /// <param name="raw">The text to parse.</param>
    /// <param name="value">The number, when the text is valid.</param>
    /// <returns>True when the text is a number of the accepted forms.</returns>
    public static bool TryParse(string raw, out JsonNumber value)
    {
        ArgumentNullException.ThrowIfNull(raw);
        value = default;
        ReadOnlySpan<char> text = raw;
        bool negative = false;
        if (text.Length > 0 && (text[0] == '+' || text[0] == '-'))
        {
            negative = text[0] == '-';
            text = text[1..];
        }

        if (text.SequenceEqual("NaN".AsSpan()))
        {
            value = NaN;
            return true;
        }

        if (text.SequenceEqual("Infinity".AsSpan()))
        {
            value = negative ? NegativeInfinity : PositiveInfinity;
            return true;
        }

        if (text.Length >= 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
        {
            return TryParseHex(text[2..], negative, out value);
        }

        return TryParseDecimal(text, negative, out value);
    }

    /// <summary>Parses the digits after <c>0x</c>. The value is an integer, so it has no fraction and no exponent in its text.</summary>
    private static bool TryParseHex(ReadOnlySpan<char> hex, bool negative, out JsonNumber value)
    {
        value = default;
        if (hex.Length == 0)
        {
            return false;
        }

        foreach (char c in hex)
        {
            if (!IsHexDigit(c))
            {
                return false;
            }
        }

        // A leading 0 keeps the value positive for NumberStyles.HexNumber.
        BigInteger integer = BigInteger.Parse("0" + hex.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return TryFromDigits(integer.ToString(CultureInfo.InvariantCulture), 0, negative, out value);
    }

    /// <summary>Parses the decimal form, after any sign: digits, an optional fraction, an optional exponent.</summary>
    private static bool TryParseDecimal(ReadOnlySpan<char> text, bool negative, out JsonNumber value)
    {
        value = default;
        int length = text.Length;
        int integerLength = 0;
        while (integerLength < length && IsDecimalDigit(text[integerLength]))
        {
            integerLength++;
        }

        int index = integerLength;
        int fractionStart = index;
        int fractionLength = 0;
        if (index < length && text[index] == '.')
        {
            index++;
            fractionStart = index;
            while (index < length && IsDecimalDigit(text[index]))
            {
                index++;
            }

            fractionLength = index - fractionStart;
        }

        if (integerLength + fractionLength == 0)
        {
            return false;
        }

        if (integerLength > 1 && text[0] == '0')
        {
            return false;
        }

        long exponent = 0;
        if (index < length && (text[index] == 'e' || text[index] == 'E'))
        {
            index++;
            bool exponentNegative = false;
            if (index < length && (text[index] == '+' || text[index] == '-'))
            {
                exponentNegative = text[index] == '-';
                index++;
            }

            int exponentStart = index;
            while (index < length && IsDecimalDigit(text[index]))
            {
                if (exponent < ExponentSaturation)
                {
                    exponent = (exponent * 10) + (text[index] - '0');
                }

                index++;
            }

            if (index == exponentStart)
            {
                return false;
            }

            if (exponentNegative)
            {
                exponent = -exponent;
            }
        }

        if (index != length)
        {
            return false;
        }

        string digits = string.Concat(text[..integerLength], text.Slice(fractionStart, fractionLength));
        return TryFromDigits(digits, exponent - fractionLength, negative, out value);
    }

    /// <summary>
    /// Normalises a digit string and an exponent into a number. The string is the mantissa's decimal digits, with the value being
    /// <c>digits × 10^exponent</c>.
    /// </summary>
    private static bool TryFromDigits(string digits, long exponent, bool negative, out JsonNumber value)
    {
        value = default;
        int end = digits.Length;
        while (end > 0 && digits[end - 1] == '0')
        {
            end--;
            exponent++;
        }

        int start = 0;
        while (start < end && digits[start] == '0')
        {
            start++;
        }

        if (start == end)
        {
            return true;
        }

        if (exponent > MaxExponent || exponent < -MaxExponent)
        {
            return false;
        }

        int count = end - start;
        BigInteger mantissa = BigInteger.Parse(digits.AsSpan(start, count), NumberStyles.None, CultureInfo.InvariantCulture);
        if (negative)
        {
            mantissa = -mantissa;
        }

        value = new JsonNumber(NumberClass.Finite, mantissa, (int)exponent, count);
        return true;
    }

    /// <summary>
    /// Compares this number with another, exactly. Returns null when either is not finite, because the infinities and NaN have no
    /// place in the order.
    /// </summary>
    /// <returns>-1, 0 or 1 for finite numbers; null otherwise.</returns>
    public int? CompareTo(JsonNumber other)
    {
        if (!IsFinite || !other.IsFinite)
        {
            return null;
        }

        int signThis = _mantissa.Sign;
        int signOther = other._mantissa.Sign;
        if (signThis != signOther)
        {
            return signThis < signOther ? -1 : 1;
        }

        if (signThis == 0)
        {
            return 0;
        }

        int magnitude = CompareMagnitude(other);
        return signThis > 0 ? magnitude : -magnitude;
    }

    /// <summary>
    /// Compares the absolute values of two non-zero finite numbers. The order of magnitude, the digit count plus the exponent,
    /// decides it unless the two are in the same power of ten. Then the exponents are equal, or they differ by a gap. A gap must
    /// be matched by the other number's digits: with the same magnitude, the number with the larger exponent has
    /// <c>gap</c> fewer digits, so the two digit strings are the same length once the larger one has <c>gap</c> zeros
    /// added, and comparing those strings is exact. No power of ten is built, whatever the gap. A gap above
    /// <see cref="MaxExponentGap"/> needs a mantissa of more than that many digits (for example <c>1.</c> followed by 10 000
    /// zeros and a 1 is a tie with <c>2</c>, with a gap of 10 001), which the input can hold, so the string path is the one
    /// that decides it.
    /// </summary>
    private int CompareMagnitude(JsonNumber other)
    {
        long orderThis = _digits + (long)_exponent;
        long orderOther = other._digits + (long)other._exponent;
        if (orderThis != orderOther)
        {
            return orderThis < orderOther ? -1 : 1;
        }

        if (_exponent == other._exponent)
        {
            return Math.Sign(BigInteger.Abs(_mantissa).CompareTo(BigInteger.Abs(other._mantissa)));
        }

        bool thisHasLargerExponent = _exponent > other._exponent;
        JsonNumber larger = thisHasLargerExponent ? this : other;
        JsonNumber smaller = thisHasLargerExponent ? other : this;
        int gap = larger._exponent - smaller._exponent;
        string largerDigits = BigInteger.Abs(larger._mantissa).ToString(CultureInfo.InvariantCulture) + new string('0', gap);
        string smallerDigits = BigInteger.Abs(smaller._mantissa).ToString(CultureInfo.InvariantCulture);
        int comparison = Math.Sign(string.CompareOrdinal(largerDigits, smallerDigits));
        return thisHasLargerExponent ? comparison : -comparison;
    }

    /// <summary>True for a finite whole number: its normalised exponent is not negative. <c>1.0</c>, <c>1e2</c> and <c>0</c> are integers.</summary>
    public bool IsInteger => IsFinite && _exponent >= 0;

    /// <summary>
    /// Checks whether this number is a multiple of <paramref name="divisor"/>. The check is exact for an exponent gap up to
    /// <see cref="MaxExponentGap"/>. A wider gap gives <see cref="MultipleOfResult.TooLarge"/>, because the check would need a
    /// power of ten that is too large to build.
    /// </summary>
    /// <remarks>
    /// A non-finite number is not a multiple of anything (No), and zero is a multiple of every divisor (Yes). With
    /// <c>x = M_x × 10^E_x</c> and <c>d = M_d × 10^E_d</c>, the quotient is <c>(M_x / M_d) × 10^gap</c> where <c>gap = E_x - E_d</c>.
    /// A negative gap gives No. The normalised mantissa <c>M_x</c> has no trailing zero, so it is not divisible by 10, and a
    /// quotient that is an integer would need <c>10^|gap|</c> to divide it. A non-negative gap is checked as
    /// <c>M_d</c> dividing <c>M_x × 10^gap</c>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The divisor is not finite or is not greater than zero.</exception>
    public MultipleOfResult IsMultipleOf(JsonNumber divisor)
    {
        if (!divisor.IsFinite || divisor._mantissa.Sign <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(divisor), divisor, "A divisor must be finite and greater than zero.");
        }

        if (!IsFinite)
        {
            return MultipleOfResult.No;
        }

        if (_mantissa.IsZero)
        {
            return MultipleOfResult.Yes;
        }

        long gap = (long)_exponent - divisor._exponent;
        if (Math.Abs(gap) > MaxExponentGap)
        {
            return MultipleOfResult.TooLarge;
        }

        if (gap < 0)
        {
            return MultipleOfResult.No;
        }

        BigInteger scaled = _mantissa * BigInteger.Pow(10, (int)gap);
        return BigInteger.Remainder(scaled, divisor._mantissa).IsZero ? MultipleOfResult.Yes : MultipleOfResult.No;
    }

    /// <summary>
    /// The shortest exact JSON text of the value, for messages. An integer of up to 21 digits is written plainly (<c>100</c>,
    /// <c>-5</c>). A fraction whose leading digit has an exponent of -6 or more is written plainly (<c>0.001</c>, <c>12.5</c>).
    /// Anything else is written as <c>d.ddde+N</c> or <c>d.ddde-N</c>, as JavaScript does (<c>1e+25</c>). The non-finite values
    /// are <c>Infinity</c>, <c>-Infinity</c> and <c>NaN</c>.
    /// </summary>
    public override string ToString()
    {
        switch (_class)
        {
            case NumberClass.PositiveInfinity:
                return "Infinity";
            case NumberClass.NegativeInfinity:
                return "-Infinity";
            case NumberClass.NaN:
                return "NaN";
        }

        if (_mantissa.IsZero)
        {
            return "0";
        }

        string digits = BigInteger.Abs(_mantissa).ToString(CultureInfo.InvariantCulture);
        string sign = _mantissa.Sign < 0 ? "-" : string.Empty;
        long leadingExponent = _digits - 1L + _exponent;
        if (_exponent >= 0)
        {
            if (_digits + (long)_exponent <= 21)
            {
                return sign + digits + new string('0', _exponent);
            }

            return sign + Scientific(digits, leadingExponent);
        }

        if (leadingExponent < -6)
        {
            return sign + Scientific(digits, leadingExponent);
        }

        // The decimal point sits this many places from the left of the digits.
        long point = _digits + (long)_exponent;
        if (point > 0)
        {
            return sign + digits[..(int)point] + "." + digits[(int)point..];
        }

        return sign + "0." + new string('0', (int)-point) + digits;
    }

    private static string Scientific(string digits, long exponent)
    {
        string mantissa = digits.Length == 1 ? digits : digits[..1] + "." + digits[1..];
        return mantissa + "e" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Equality by value: <c>1.0</c> equals <c>1</c>, and <c>-0</c> equals <c>0</c>. For this purpose <see cref="NaN"/> equals
    /// <see cref="NaN"/>, so that an equal number is always found by its hash code; a schema's <c>enum</c> and <c>const</c> compare
    /// with <see cref="Instance.JsonEquals"/>, which uses this.
    /// </summary>
    public bool Equals(JsonNumber other)
    {
        return _class == other._class && _exponent == other._exponent && _mantissa == other._mantissa;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj)
    {
        return obj is JsonNumber other && Equals(other);
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        return HashCode.Combine(_class, _mantissa, _exponent);
    }

    private static bool IsDecimalDigit(char c)
    {
        return c is >= '0' and <= '9';
    }

    private static bool IsHexDigit(char c)
    {
        return c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
    }
}
