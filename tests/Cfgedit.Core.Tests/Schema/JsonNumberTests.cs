using System.Globalization;
using System.Numerics;
using Cfgedit.Core.Schema;

namespace Cfgedit.Core.Tests.Schema;

/// <summary>The exact number type: parsing (JSON and JSON5 forms), normalisation, order, integers, multiples and text.</summary>
public sealed class JsonNumberTests
{
    private static JsonNumber Num(string text)
    {
        Assert.True(JsonNumber.TryParse(text, out JsonNumber value), "should parse: " + text);
        return value;
    }

    private static BigInteger Big(string text)
    {
        return BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    // ----- Parsing -----

    [Theory]
    [InlineData("0", "0", 0)]
    [InlineData("-0", "0", 0)]
    [InlineData("+0", "0", 0)]
    [InlineData("0.0", "0", 0)]
    [InlineData("1", "1", 0)]
    [InlineData("-1", "-1", 0)]
    [InlineData("1.0", "1", 0)]
    [InlineData("100", "1", 2)]
    [InlineData("1e2", "1", 2)]
    [InlineData("1E+3", "1", 3)]
    [InlineData("0.001", "1", -3)]
    [InlineData("0.10", "1", -1)]
    [InlineData("12.5", "125", -1)]
    [InlineData("-12.50e1", "-125", 0)]
    [InlineData("0e5", "0", 0)]
    [InlineData("0.5", "5", -1)]
    [InlineData("-0.5", "-5", -1)]
    [InlineData("+.5e1", "5", 0)]
    [InlineData(".5", "5", -1)]
    [InlineData("-.5", "-5", -1)]
    [InlineData("5.", "5", 0)]
    [InlineData("10e-1", "1", 0)]
    [InlineData("0x1F", "31", 0)]
    [InlineData("0X1f", "31", 0)]
    [InlineData("-0x1f", "-31", 0)]
    [InlineData("+0x10", "16", 0)]
    [InlineData("0xA0", "16", 1)]
    [InlineData("0x0", "0", 0)]
    [InlineData("-0x0", "0", 0)]
    [InlineData("1e1000000000", "1", 1000000000)]
    [InlineData("1e-1000000000", "1", -1000000000)]
    [InlineData("0.1e1000000001", "1", 1000000000)]
    [InlineData("10e999999999", "1", 1000000000)]
    public void Valid_text_parses_to_the_normalised_mantissa_and_exponent(string text, string mantissa, int exponent)
    {
        JsonNumber value = Num(text);

        Assert.True(value.IsFinite);
        Assert.Equal(Big(mantissa), value.Mantissa);
        Assert.Equal(exponent, value.Exponent);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("+")]
    [InlineData("-")]
    [InlineData(".")]
    [InlineData("-.")]
    [InlineData("e5")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("1e-")]
    [InlineData("01")]
    [InlineData("00")]
    [InlineData("-01")]
    [InlineData("+01")]
    [InlineData("00.5")]
    [InlineData("1.2.3")]
    [InlineData("1_000")]
    [InlineData("1,0")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    [InlineData("--1")]
    [InlineData("+-1")]
    [InlineData("1x")]
    [InlineData("0x")]
    [InlineData("0x.1")]
    [InlineData("0x1G")]
    [InlineData("-0x")]
    [InlineData("0b101")]
    [InlineData("0o7")]
    [InlineData("infinity")]
    [InlineData("nan")]
    [InlineData("INFINITY")]
    [InlineData("Infinit")]
    [InlineData("Infinity1")]
    [InlineData("+ Infinity")]
    [InlineData("NaN1")]
    [InlineData("1e1000000001")]
    [InlineData("1.0e1000000001")]
    [InlineData("1e-1000000001")]
    [InlineData("0.1e1000000002")]
    public void Invalid_text_is_refused(string text)
    {
        Assert.False(JsonNumber.TryParse(text, out _), "should be refused: [" + text + "]");
    }

    [Fact]
    public void Null_text_throws_argument_null()
    {
        Assert.Throws<ArgumentNullException>(() => JsonNumber.TryParse(null!, out _));
    }

    [Theory]
    [InlineData("Infinity", true, false)]
    [InlineData("+Infinity", true, false)]
    [InlineData("-Infinity", false, true)]
    public void Infinities_parse_with_their_sign(string text, bool positive, bool negative)
    {
        JsonNumber value = Num(text);

        Assert.False(value.IsFinite);
        Assert.Equal(positive, value.Equals(JsonNumber.PositiveInfinity));
        Assert.Equal(negative, value.Equals(JsonNumber.NegativeInfinity));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("+NaN")]
    [InlineData("-NaN")]
    public void NaN_parses_with_or_without_a_sign(string text)
    {
        JsonNumber value = Num(text);

        Assert.False(value.IsFinite);
        Assert.Equal(JsonNumber.NaN, value);
    }

    [Fact]
    public void Exponent_limit_is_inclusive_and_applies_after_normalisation()
    {
        Assert.True(JsonNumber.TryParse("1e1000000000", out _));
        Assert.False(JsonNumber.TryParse("1e1000000001", out _));
        // The text has an exponent of 1 000 000 001, but the normalised value is 1 × 10^1 000 000 000.
        Assert.True(JsonNumber.TryParse("0.1e1000000001", out _));
        // Zero has no exponent to check, so it parses whatever the exponent says, and it is zero.
        Assert.True(JsonNumber.TryParse("0e2000000000", out JsonNumber zero));
        Assert.Equal(Num("0"), zero);
    }

    // ----- Normalisation -----

    [Fact]
    public void Equal_values_with_different_spellings_are_equal()
    {
        Assert.Equal(Num("1"), Num("1.0"));
        Assert.Equal(Num("1"), Num("1e0"));
        Assert.Equal(Num("100"), Num("1e2"));
        Assert.Equal(Num("0"), Num("-0"));
        Assert.Equal(Num("0"), Num("0.000"));
        Assert.Equal(Num("1.5"), Num("15e-1"));
    }

    [Fact]
    public void A_hundred_is_mantissa_one_exponent_two()
    {
        JsonNumber value = Num("100");

        Assert.Equal(BigInteger.One, value.Mantissa);
        Assert.Equal(2, value.Exponent);
    }

    [Fact]
    public void Zero_is_zero_with_exponent_zero_whatever_its_spelling()
    {
        Assert.Equal(BigInteger.Zero, Num("-0.00e5").Mantissa);
        Assert.Equal(0, Num("-0.00e5").Exponent);
        Assert.Equal(default(JsonNumber), Num("0"));
    }

    [Fact]
    public void A_long_run_of_trailing_zeros_after_a_point_is_normalised_away()
    {
        // The value is 1, written with 10 000 zeros after the point.
        string text = "1." + new string('0', 10000);

        Assert.Equal(Num("1"), Num(text));
        Assert.Equal(0, Num(text).Exponent);
    }

    // ----- Comparison -----

    [Theory]
    [InlineData("1", "2", -1)]
    [InlineData("2", "1", 1)]
    [InlineData("1", "1.0", 0)]
    [InlineData("-1", "1", -1)]
    [InlineData("1", "-1", 1)]
    [InlineData("-2", "-1", -1)]
    [InlineData("-1", "-2", 1)]
    [InlineData("0", "-0", 0)]
    [InlineData("-0.001", "0", -1)]
    [InlineData("0", "0.001", -1)]
    [InlineData("0.1", "0.10", 0)]
    [InlineData("9", "10", -1)]
    [InlineData("10", "9", 1)]
    [InlineData("0.0999", "0.1", -1)]
    [InlineData("0.1", "0.0999", 1)]
    [InlineData("1.5", "1.25", 1)]
    [InlineData("1.25", "1.5", -1)]
    [InlineData("12.5", "125", -1)]
    [InlineData("1.0000000000000001", "1", 1)]
    [InlineData("1", "1.0000000000000001", -1)]
    [InlineData("0.30000000000000004", "0.3", 1)]
    [InlineData("123456789012345678901234567890", "123456789012345678901234567891", -1)]
    [InlineData("1e20000", "2e20000", -1)]
    [InlineData("2e20000", "1e20000", 1)]
    [InlineData("1e20000", "1e20000", 0)]
    [InlineData("1e-20000", "0", 1)]
    [InlineData("-1e-20000", "0", -1)]
    [InlineData("1e20000", "1e-20000", 1)]
    [InlineData("1e-20000", "1e-20001", 1)]
    [InlineData("123e5000", "1e5002", 1)]
    [InlineData("1e5002", "123e5000", -1)]
    [InlineData("1e20000", "9.99e20000", -1)]
    [InlineData("-123e5000", "-1e5002", -1)]
    public void Comparison_is_exact(string a, string b, int expected)
    {
        int? comparison = Num(a).CompareTo(Num(b));

        Assert.Equal(expected, comparison);
    }

    [Fact]
    public void A_tie_across_a_gap_above_10000_is_decided_by_the_digits_without_a_power_of_ten()
    {
        // 1.000…0001 with 10 000 zeros has 10 002 digits and an exponent of -10 001, so its digit count plus exponent is 1, the same
        // as 2's (1 digit, exponent 0). The gap is 10 001. The digit strings decide it: 2 followed by 10 001 zeros against 1000…01.
        string nearlyOne = "1." + new string('0', 10000) + "1";

        Assert.Equal(-1, Num(nearlyOne).CompareTo(Num("2")));
        Assert.Equal(1, Num("2").CompareTo(Num(nearlyOne)));
        Assert.Equal(1, Num(nearlyOne).CompareTo(Num("1")));
        Assert.Equal(-1, Num("1").CompareTo(Num(nearlyOne)));
    }

    [Fact]
    public void A_gap_above_10000_with_different_magnitudes_is_decided_by_the_order_of_magnitude()
    {
        // 1.000…0001 with 10 000 zeros has digit count plus exponent 1, and 1e-10001 has -10000. The orders differ, so no
        // exponents are aligned.
        string nearlyOne = "1." + new string('0', 10000) + "1";

        Assert.Equal(1, Num(nearlyOne).CompareTo(Num("1e-10001")));
        Assert.Equal(-1, Num("1e-10001").CompareTo(Num(nearlyOne)));
    }

    [Theory]
    [InlineData("Infinity", "1")]
    [InlineData("1", "-Infinity")]
    [InlineData("NaN", "1")]
    [InlineData("1", "NaN")]
    [InlineData("NaN", "NaN")]
    [InlineData("Infinity", "Infinity")]
    public void Non_finite_values_are_not_ordered(string a, string b)
    {
        Assert.Null(Num(a).CompareTo(Num(b)));
    }

    // ----- Integers -----

    [Theory]
    [InlineData("1.0", true)]
    [InlineData("1.5", false)]
    [InlineData("1e2", true)]
    [InlineData("1e-2", false)]
    [InlineData("0", true)]
    [InlineData("-0.0", true)]
    [InlineData("12.5e1", true)]
    [InlineData("-7", true)]
    [InlineData("1e-1", false)]
    [InlineData("123456789012345678901234567890", true)]
    [InlineData("Infinity", false)]
    [InlineData("NaN", false)]
    public void IsInteger_follows_the_normalised_exponent(string text, bool expected)
    {
        Assert.Equal(expected, Num(text).IsInteger);
    }

    // ----- Multiples -----

    [Theory]
    [InlineData("0.3", "0.1", MultipleOfResult.Yes)]
    [InlineData("0.31", "0.1", MultipleOfResult.No)]
    [InlineData("1e308", "0.5", MultipleOfResult.Yes)]
    [InlineData("1e20000", "1e-1", MultipleOfResult.TooLarge)]
    [InlineData("7", "2.5", MultipleOfResult.No)]
    [InlineData("5", "2.5", MultipleOfResult.Yes)]
    [InlineData("0", "0.3", MultipleOfResult.Yes)]
    [InlineData("-0.3", "0.1", MultipleOfResult.Yes)]
    [InlineData("1.2", "0.4", MultipleOfResult.Yes)]
    [InlineData("0.1", "0.3", MultipleOfResult.No)]
    [InlineData("0.5", "1", MultipleOfResult.No)]
    [InlineData("10", "3", MultipleOfResult.No)]
    [InlineData("100", "0.00001", MultipleOfResult.Yes)]
    [InlineData("1e10000", "1", MultipleOfResult.Yes)]
    [InlineData("1e10001", "1", MultipleOfResult.TooLarge)]
    [InlineData("1e-20000", "1e20000", MultipleOfResult.TooLarge)]
    [InlineData("Infinity", "0.1", MultipleOfResult.No)]
    [InlineData("-Infinity", "0.1", MultipleOfResult.No)]
    [InlineData("NaN", "1", MultipleOfResult.No)]
    [InlineData("0.12", "0.04", MultipleOfResult.Yes)]
    [InlineData("0.13", "0.04", MultipleOfResult.No)]
    public void IsMultipleOf_reports_yes_no_or_too_large(string value, string divisor, MultipleOfResult expected)
    {
        Assert.Equal(expected, Num(value).IsMultipleOf(Num(divisor)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("-0.1")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("NaN")]
    public void A_divisor_that_is_zero_negative_or_not_finite_throws(string divisor)
    {
        JsonNumber value = Num("1");

        Assert.Throws<ArgumentOutOfRangeException>(() => value.IsMultipleOf(Num(divisor)));
    }

    // ----- Text -----

    [Theory]
    [InlineData("100", "100")]
    [InlineData("-5", "-5")]
    [InlineData("0", "0")]
    [InlineData("-0", "0")]
    [InlineData("1.0", "1")]
    [InlineData("0x1F", "31")]
    [InlineData("1e20", "100000000000000000000")]
    [InlineData("123456789012345678901", "123456789012345678901")]
    [InlineData("1e21", "1e+21")]
    [InlineData("1234567890123456789012", "1.234567890123456789012e+21")]
    [InlineData("1.5e25", "1.5e+25")]
    [InlineData("123e5000", "1.23e+5002")]
    [InlineData("1e20000", "1e+20000")]
    [InlineData("0.001", "0.001")]
    [InlineData("12.5", "12.5")]
    [InlineData("-0.0000123", "-0.0000123")]
    [InlineData("1e-6", "0.000001")]
    [InlineData("1e-7", "1e-7")]
    [InlineData("1.25e-7", "1.25e-7")]
    [InlineData("1e-20000", "1e-20000")]
    [InlineData("0.5", "0.5")]
    [InlineData("Infinity", "Infinity")]
    [InlineData("-Infinity", "-Infinity")]
    [InlineData("NaN", "NaN")]
    public void ToString_gives_the_shortest_exact_text(string input, string expected)
    {
        Assert.Equal(expected, Num(input).ToString());
    }

    // ----- Equality -----

    [Fact]
    public void Equality_and_hash_code_agree_for_equal_values()
    {
        JsonNumber one = Num("1");
        JsonNumber oneWithZeros = Num("1.000");
        JsonNumber hundred = Num("100");
        JsonNumber hundredInExponent = Num("1e2");

        Assert.True(one.Equals(oneWithZeros));
        Assert.True(one.Equals((object)oneWithZeros));
        Assert.Equal(one.GetHashCode(), oneWithZeros.GetHashCode());
        Assert.Equal(hundred.GetHashCode(), hundredInExponent.GetHashCode());
        Assert.Equal(Num("0").GetHashCode(), Num("-0").GetHashCode());
    }

    [Fact]
    public void Unequal_values_are_not_equal()
    {
        Assert.False(Num("1").Equals(Num("-1")));
        Assert.False(Num("0.1").Equals(Num("0.10000000000000001")));
        Assert.False(Num("1").Equals(Num("1.5")));
        Assert.False(Num("1").Equals(Num("1e-1")));
        Assert.False(Num("1").Equals((object)"1"));
    }

    [Fact]
    public void NaN_equals_NaN_and_the_infinities_are_distinct()
    {
        Assert.True(JsonNumber.NaN.Equals(Num("NaN")));
        Assert.Equal(JsonNumber.NaN.GetHashCode(), Num("-NaN").GetHashCode());
        Assert.True(JsonNumber.PositiveInfinity.Equals(Num("Infinity")));
        Assert.False(JsonNumber.PositiveInfinity.Equals(JsonNumber.NegativeInfinity));
        Assert.False(JsonNumber.PositiveInfinity.Equals(JsonNumber.NaN));
        Assert.False(JsonNumber.PositiveInfinity.Equals(Num("1e308")));
    }
}
