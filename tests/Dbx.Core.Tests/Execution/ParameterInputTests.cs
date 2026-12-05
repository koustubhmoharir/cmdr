using System.Globalization;
using Dbx.Core;
using Dbx.Core.Config;
using Dbx.Core.Execution;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// Tests of the dialog text conversions: exact expected values, the exact error messages for invalid text, and the round trip of
/// <see cref="ParameterInput.Format"/> and <see cref="ParameterInput.Parse"/>.
/// </summary>
public sealed class ParameterInputTests
{
    // ---- Text ----

    [Fact]
    public void Text_is_kept_as_it_is_including_empty_and_spaces()
    {
        Assert.Equal(string.Empty, ParameterInput.Parse(ParameterType.Text, string.Empty));
        Assert.Equal("  a b  ", ParameterInput.Parse(ParameterType.Text, "  a b  "));
        Assert.Equal("O'Brien", ParameterInput.Parse(ParameterType.Text, "O'Brien"));
    }

    // ---- Int ----

    [Theory]
    [InlineData("42", 42L)]
    [InlineData("-7", -7L)]
    [InlineData("+5", 5L)]
    [InlineData(" 12 ", 12L)]
    [InlineData("0", 0L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    [InlineData("-9223372036854775808", long.MinValue)]
    public void Int_accepts_a_whole_number_with_sign_and_surrounding_spaces(string text, long expected)
    {
        Assert.Equal(expected, ParameterInput.Parse(ParameterType.Int, text));
    }

    [Theory]
    [InlineData("1,000", "'1,000' is not a whole number")]
    [InlineData("1.5", "'1.5' is not a whole number")]
    [InlineData("1e3", "'1e3' is not a whole number")]
    [InlineData("", "'' is not a whole number")]
    [InlineData("   ", "'   ' is not a whole number")]
    [InlineData("abc", "'abc' is not a whole number")]
    [InlineData("9223372036854775808", "'9223372036854775808' is not a whole number")]
    [InlineData("1 2", "'1 2' is not a whole number")]
    public void Int_rejects_anything_else_and_names_the_text(string text, string message)
    {
        Assert.Equal(message, Error(ParameterType.Int, text));
    }

    // ---- Decimal ----

    [Fact]
    public void Decimal_keeps_its_scale_and_accepts_sign_and_leading_point()
    {
        object? value = ParameterInput.Parse(ParameterType.Decimal, "12.50");
        Assert.Equal(12.50m, Assert.IsType<decimal>(value));
        Assert.Equal("12.50", ((decimal)value).ToString(CultureInfo.InvariantCulture));
        Assert.Equal(-0.5m, ParameterInput.Parse(ParameterType.Decimal, "-0.5"));
        Assert.Equal(0.5m, ParameterInput.Parse(ParameterType.Decimal, ".5"));
        Assert.Equal(3m, ParameterInput.Parse(ParameterType.Decimal, "+3"));
        Assert.Equal(7m, ParameterInput.Parse(ParameterType.Decimal, "7"));
    }

    [Theory]
    [InlineData("1,5", "'1,5' is not a decimal number")]
    [InlineData("1e3", "'1e3' is not a decimal number")]
    [InlineData("1E3", "'1E3' is not a decimal number")]
    [InlineData("", "'' is not a decimal number")]
    [InlineData("abc", "'abc' is not a decimal number")]
    [InlineData("1.2.3", "'1.2.3' is not a decimal number")]
    [InlineData(" 1", "' 1' is not a decimal number")]
    [InlineData("NaN", "'NaN' is not a decimal number")]
    public void Decimal_rejects_other_forms_and_names_the_text(string text, string message)
    {
        Assert.Equal(message, Error(ParameterType.Decimal, text));
    }

    // ---- Bool ----

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("True", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    [InlineData("0", false)]
    public void Bool_accepts_true_false_1_and_0_ignoring_case(string text, bool expected)
    {
        Assert.Equal(expected, ParameterInput.Parse(ParameterType.Bool, text));
    }

    [Theory]
    [InlineData("yes", "'yes' is not true or false")]
    [InlineData("", "'' is not true or false")]
    [InlineData(" true", "' true' is not true or false")]
    [InlineData("2", "'2' is not true or false")]
    public void Bool_rejects_other_text_and_names_it(string text, string message)
    {
        Assert.Equal(message, Error(ParameterType.Bool, text));
    }

    // ---- Date ----

    [Theory]
    [InlineData("2024-03-05", 2024, 3, 5)]
    [InlineData("0001-01-01", 1, 1, 1)]
    [InlineData("9999-12-31", 9999, 12, 31)]
    [InlineData("2024-02-29", 2024, 2, 29)]
    public void Date_accepts_yyyy_MM_dd(string text, int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), ParameterInput.Parse(ParameterType.Date, text));
    }

    [Theory]
    [InlineData("2024-3-5", "'2024-3-5' is not a date (yyyy-MM-dd)")]
    [InlineData("2024-02-30", "'2024-02-30' is not a date (yyyy-MM-dd)")]
    [InlineData("2023-02-29", "'2023-02-29' is not a date (yyyy-MM-dd)")]
    [InlineData("2024/03/05", "'2024/03/05' is not a date (yyyy-MM-dd)")]
    [InlineData("2024-03-05 ", "'2024-03-05 ' is not a date (yyyy-MM-dd)")]
    [InlineData("0000-01-01", "'0000-01-01' is not a date (yyyy-MM-dd)")]
    [InlineData("2024-03-05 10:00", "'2024-03-05 10:00' is not a date (yyyy-MM-dd)")]
    [InlineData("", "'' is not a date (yyyy-MM-dd)")]
    public void Date_rejects_other_forms_and_names_the_text(string text, string message)
    {
        Assert.Equal(message, Error(ParameterType.Date, text));
    }

    // ---- DateTime ----

    [Theory]
    [InlineData("2024-03-05 14:07", 2024, 3, 5, 14, 7, 0, 0L)]
    [InlineData("2024-03-05T14:07", 2024, 3, 5, 14, 7, 0, 0L)]
    [InlineData("2024-03-05 14:07:09", 2024, 3, 5, 14, 7, 9, 0L)]
    [InlineData("2024-03-05T14:07:09", 2024, 3, 5, 14, 7, 9, 0L)]
    [InlineData("2024-03-05 14:07:09.5", 2024, 3, 5, 14, 7, 9, 5_000_000L)]
    [InlineData("2024-03-05 14:07:09.1234567", 2024, 3, 5, 14, 7, 9, 1_234_567L)]
    [InlineData("2024-03-05T14:07:09.12", 2024, 3, 5, 14, 7, 9, 1_200_000L)]
    public void DateTime_accepts_the_forms_and_is_unspecified(string text, int y, int mo, int d, int h, int mi, int s, long fractionTicks)
    {
        object? value = ParameterInput.Parse(ParameterType.DateTime, text);
        DateTime moment = Assert.IsType<DateTime>(value);
        Assert.Equal(DateTimeKind.Unspecified, moment.Kind);
        Assert.Equal(new DateTime(y, mo, d, h, mi, s, DateTimeKind.Unspecified).AddTicks(fractionTicks), moment);
    }

    [Theory]
    [InlineData("2024-03-05", "'2024-03-05' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 14:07:09.12345678", "'2024-03-05 14:07:09.12345678' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 14", "'2024-03-05 14' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 14:07:09.", "'2024-03-05 14:07:09.' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05  14:07", "'2024-03-05  14:07' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-02-30 10:00", "'2024-02-30 10:00' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 25:00", "'2024-03-05 25:00' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 14:07 ", "'2024-03-05 14:07 ' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("2024-03-05 14:07:09Z", "'2024-03-05 14:07:09Z' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    [InlineData("", "'' is not a date and time (yyyy-MM-dd HH:mm:ss)")]
    public void DateTime_rejects_other_forms_and_names_the_text(string text, string message)
    {
        Assert.Equal(message, Error(ParameterType.DateTime, text));
    }

    // ---- Format ----

    [Fact]
    public void Format_of_null_is_the_empty_text_for_every_type()
    {
        foreach (ParameterType type in Enum.GetValues<ParameterType>())
        {
            Assert.Equal(string.Empty, ParameterInput.Format(type, null));
        }
    }

    [Fact]
    public void Format_gives_the_canonical_text_of_each_type()
    {
        Assert.Equal("a b", ParameterInput.Format(ParameterType.Text, "a b"));
        Assert.Equal("-3", ParameterInput.Format(ParameterType.Int, -3L));
        Assert.Equal("12.50", ParameterInput.Format(ParameterType.Decimal, 12.50m));
        Assert.Equal("true", ParameterInput.Format(ParameterType.Bool, true));
        Assert.Equal("false", ParameterInput.Format(ParameterType.Bool, false));
        Assert.Equal("2024-03-05", ParameterInput.Format(ParameterType.Date, new DateOnly(2024, 3, 5)));
        Assert.Equal("0001-01-01", ParameterInput.Format(ParameterType.Date, new DateOnly(1, 1, 1)));
        Assert.Equal("2024-03-05 14:07:00", ParameterInput.Format(ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 0)));
        Assert.Equal("2024-03-05 14:07:09.5", ParameterInput.Format(ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 9).AddMilliseconds(500)));
        Assert.Equal("2024-03-05 14:07:09.1234567", ParameterInput.Format(ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 9).AddTicks(1_234_567)));
        Assert.Equal("2024-03-05 14:07:09", ParameterInput.Format(ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 9)));
    }

    [Fact]
    public void Format_of_a_value_of_the_wrong_type_is_an_argument_error()
    {
        Assert.Throws<ArgumentException>(() => ParameterInput.Format(ParameterType.Int, "42"));
        Assert.Throws<ArgumentException>(() => ParameterInput.Format(ParameterType.Date, new DateTime(2024, 3, 5)));
    }

    [Fact]
    public void Format_then_Parse_gives_the_same_value_for_every_type()
    {
        var cases = new (ParameterType Type, object Value)[]
        {
            (ParameterType.Text, "line one\nline two '"),
            (ParameterType.Text, string.Empty),
            (ParameterType.Int, long.MinValue),
            (ParameterType.Int, long.MaxValue),
            (ParameterType.Int, 0L),
            (ParameterType.Decimal, 12.50m),
            (ParameterType.Decimal, -0.0001m),
            (ParameterType.Decimal, 79228162514264337593543950335m),
            (ParameterType.Bool, true),
            (ParameterType.Bool, false),
            (ParameterType.Date, new DateOnly(1, 1, 1)),
            (ParameterType.Date, new DateOnly(9999, 12, 31)),
            (ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 0)),
            (ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 9).AddTicks(1)),
            (ParameterType.DateTime, new DateTime(2024, 3, 5, 14, 7, 9).AddTicks(1_000)),
            (ParameterType.DateTime, DateTime.MinValue),
            (ParameterType.DateTime, DateTime.MaxValue),
        };

        foreach ((ParameterType type, object value) in cases)
        {
            string text = ParameterInput.Format(type, value);
            Assert.Equal(value, ParameterInput.Parse(type, text));
        }
    }

    private static string Error(ParameterType type, string text)
    {
        return Assert.Throws<DbxException>(() => ParameterInput.Parse(type, text)).Message;
    }
}
