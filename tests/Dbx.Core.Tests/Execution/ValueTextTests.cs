using System.Net;
using Dbx.Core.Execution;

namespace Dbx.Core.Tests.Execution;

/// <summary>
/// Tests of the cell formatting. The expected strings are written out by hand from the rules of the design notes, not computed
/// with the code under test.
/// </summary>
public sealed class ValueTextTests
{
    [Fact]
    public void Null_and_DBNull_are_null()
    {
        Assert.Null(ValueText.Format(null));
        Assert.Null(ValueText.Format(DBNull.Value));
        Assert.Null(ValueText.Full(null));
    }

    [Fact]
    public void String_without_controls_is_unchanged()
    {
        Assert.Equal("plain text, with ünïcode and 😀", ValueText.Format("plain text, with ünïcode and 😀"));
        Assert.Equal(string.Empty, ValueText.Format(string.Empty));
    }

    [Fact]
    public void String_line_breaks_tabs_and_controls_are_marks()
    {
        Assert.Equal("a↵b", ValueText.Format("a\nb"));
        Assert.Equal("a↵b", ValueText.Format("a\r\nb"));
        Assert.Equal("a↵b", ValueText.Format("a\rb"));
        Assert.Equal("a→b", ValueText.Format("a\tb"));
        Assert.Equal("·x", ValueText.Format("\u0001x"));
        Assert.Equal("·", ValueText.Format("\u0085"));
        Assert.Equal("·", ValueText.Format("\u007F"));
        Assert.Equal("x↵↵", ValueText.Format("x\n\n"));
        Assert.Equal("x↵", ValueText.Format("x\r\n"));
    }

    [Fact]
    public void Surrogate_pairs_are_kept_whole_next_to_marks()
    {
        Assert.Equal("\U0001F600↵", ValueText.Format("\U0001F600\n"));
        Assert.Equal("↵\U0001F600", ValueText.Format("\n\U0001F600"));
    }

    [Fact]
    public void Full_string_keeps_its_line_breaks_and_tabs()
    {
        Assert.Equal("a\nb\tc\r\nd", ValueText.Full("a\nb\tc\r\nd"));
    }

    [Fact]
    public void Binary_grid_text_is_uppercase_hex_with_prefix()
    {
        Assert.Equal("0x", ValueText.Format(Array.Empty<byte>()));
        Assert.Equal("0x00FF10", ValueText.Format(new byte[] { 0x00, 0xFF, 0x10 }));
        Assert.Equal("0xABCDEF", ValueText.Format(new byte[] { 0xAB, 0xCD, 0xEF }));
    }

    [Fact]
    public void Binary_grid_text_shows_64_bytes_then_an_ellipsis()
    {
        string sixtyFour = "0x" + string.Concat(Enumerable.Repeat("AB", 64));
        Assert.Equal(sixtyFour, ValueText.Format(Enumerable.Repeat((byte)0xAB, 64).ToArray()));
        Assert.Equal(sixtyFour + "…", ValueText.Format(Enumerable.Repeat((byte)0xAB, 65).ToArray()));
        Assert.Equal(sixtyFour + "…", ValueText.Format(Enumerable.Repeat((byte)0xAB, 1000).ToArray()));
    }

    [Fact]
    public void Full_binary_text_has_32_bytes_to_a_line()
    {
        string line = string.Concat(Enumerable.Repeat("AB", 32));
        Assert.Equal("0x" + line + "\nAB", ValueText.Full(Enumerable.Repeat((byte)0xAB, 33).ToArray()));
        Assert.Equal("0x" + line, ValueText.Full(Enumerable.Repeat((byte)0xAB, 32).ToArray()));
        Assert.Equal("0x", ValueText.Full(Array.Empty<byte>()));
        Assert.Equal("0x0102", ValueText.Full(new byte[] { 0x01, 0x02 }));
    }

    [Fact]
    public void Booleans_are_lowercase_words()
    {
        Assert.Equal("true", ValueText.Format(true));
        Assert.Equal("false", ValueText.Format(false));
    }

    [Fact]
    public void Integers_are_invariant()
    {
        Assert.Equal("42", ValueText.Format((byte)42));
        Assert.Equal("-42", ValueText.Format((sbyte)-42));
        Assert.Equal("-32768", ValueText.Format(short.MinValue));
        Assert.Equal("65535", ValueText.Format(ushort.MaxValue));
        Assert.Equal("-2147483648", ValueText.Format(int.MinValue));
        Assert.Equal("4294967295", ValueText.Format(uint.MaxValue));
        Assert.Equal("9223372036854775807", ValueText.Format(long.MaxValue));
        Assert.Equal("18446744073709551615", ValueText.Format(ulong.MaxValue));
    }

    [Fact]
    public void Decimals_keep_their_scale_and_never_use_an_exponent()
    {
        Assert.Equal("1.50", ValueText.Format(1.50m));
        Assert.Equal("0.0000001", ValueText.Format(0.0000001m));
        Assert.Equal("-12345.6789", ValueText.Format(-12345.6789m));
        Assert.Equal("79228162514264337593543950335", ValueText.Format(decimal.MaxValue));
    }

    [Fact]
    public void Doubles_and_floats_use_round_trip_text()
    {
        Assert.Equal("1.5", ValueText.Format(1.5d));
        Assert.Equal("0.1", ValueText.Format(0.1d));
        Assert.Equal("0.3333333333333333", ValueText.Format(1d / 3d));
        Assert.Equal("1E+20", ValueText.Format(1e20d));
        Assert.Equal("NaN", ValueText.Format(double.NaN));
        Assert.Equal("1.1", ValueText.Format(1.1f));
    }

    [Fact]
    public void DateTime_has_seconds_and_a_trimmed_fraction()
    {
        Assert.Equal("2024-03-05 14:07:09", ValueText.Format(new DateTime(2024, 3, 5, 14, 7, 9)));
        Assert.Equal("2024-03-05 14:07:09.5", ValueText.Format(new DateTime(2024, 3, 5, 14, 7, 9, 500)));
        Assert.Equal("2024-03-05 14:07:09.0000001", ValueText.Format(new DateTime(2024, 3, 5, 14, 7, 9).AddTicks(1)));
        Assert.Equal("2024-03-05 14:07:09.1234567", ValueText.Format(new DateTime(2024, 3, 5, 14, 7, 9).AddTicks(1234567)));
    }

    [Fact]
    public void DateTimeOffset_adds_the_offset()
    {
        Assert.Equal("2024-03-05 14:07:09 +05:30", ValueText.Format(new DateTimeOffset(2024, 3, 5, 14, 7, 9, TimeSpan.FromHours(5.5))));
        Assert.Equal("2024-03-05 14:07:09 -03:00", ValueText.Format(new DateTimeOffset(2024, 3, 5, 14, 7, 9, TimeSpan.FromHours(-3))));
        Assert.Equal("2024-03-05 14:07:09.25 +00:00", ValueText.Format(new DateTimeOffset(2024, 3, 5, 14, 7, 9, 250, TimeSpan.Zero)));
    }

    [Fact]
    public void DateOnly_is_the_date()
    {
        Assert.Equal("2024-01-02", ValueText.Format(new DateOnly(2024, 1, 2)));
    }

    [Fact]
    public void TimeOnly_is_clock_time_with_a_fraction_when_there_is_one()
    {
        Assert.Equal("13:04:05", ValueText.Format(new TimeOnly(13, 4, 5)));
        Assert.Equal("13:04:05.5", ValueText.Format(new TimeOnly(13, 4, 5, 500)));
        Assert.Equal("00:00:00", ValueText.Format(TimeOnly.MinValue));
    }

    [Fact]
    public void TimeSpan_has_days_only_when_it_has_some()
    {
        Assert.Equal("01:02:05", ValueText.Format(TimeSpan.FromSeconds(3725)));
        Assert.Equal("2.03:04:05", ValueText.Format(new TimeSpan(2, 3, 4, 5)));
        Assert.Equal("00:00:01.5", ValueText.Format(TimeSpan.FromMilliseconds(1500)));
        Assert.Equal("-00:00:01", ValueText.Format(-TimeSpan.FromSeconds(1)));
        Assert.Equal("-10675199.02:48:05.4775808", ValueText.Format(TimeSpan.MinValue));
    }

    [Fact]
    public void Guid_is_the_D_format()
    {
        Assert.Equal("12345678-1234-1234-1234-123456789abc", ValueText.Format(Guid.Parse("12345678-1234-1234-1234-123456789ABC")));
    }

    [Fact]
    public void Arrays_are_braced_and_their_elements_formatted()
    {
        Assert.Equal("{1,2,3}", ValueText.Format(new[] { 1, 2, 3 }));
        Assert.Equal("{a,b↵c}", ValueText.Format(new[] { "a", "b\nc" }));
        Assert.Equal("{}", ValueText.Format(Array.Empty<int>()));
        Assert.Equal("{1,NULL}", ValueText.Format(new object?[] { 1, null }));
        Assert.Equal("{{1,2},{3,4}}", ValueText.Format(new[,] { { 1, 2 }, { 3, 4 } }));
        Assert.Equal("{{1},{2,3}}", ValueText.Format(new[] { new[] { 1 }, new[] { 2, 3 } }));
        Assert.Equal("{true,false}", ValueText.Format(new[] { true, false }));
    }

    [Fact]
    public void Other_values_use_invariant_text_with_controls_marked()
    {
        Assert.Equal("10.0.0.1", ValueText.Format(IPAddress.Parse("10.0.0.1")));
        Assert.Equal("2024-01-02↵14:00", ValueText.Format(new ValueWithNewline()));
    }

    [Fact]
    public void Full_of_other_values_is_the_grid_text()
    {
        Assert.Equal("42", ValueText.Full(42));
        Assert.Equal("{1,2}", ValueText.Full(new[] { 1, 2 }));
        Assert.Equal("2024-03-05 14:07:09 +00:00", ValueText.Full(new DateTimeOffset(2024, 3, 5, 14, 7, 9, TimeSpan.Zero)));
    }

    // A value whose text has a line break, to check that the fallback marks it.
    private sealed class ValueWithNewline
    {
        public override string ToString() => "2024-01-02\n14:00";
    }
}
