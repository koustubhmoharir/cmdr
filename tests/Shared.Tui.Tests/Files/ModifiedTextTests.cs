using System.Globalization;
using Shared.Core;
using Shared.Tui.Files;

namespace Shared.Tui.Tests.Files;

/// <summary>The text of the Modified column: the format string, its runs, its problems and its width.</summary>
public sealed class ModifiedTextTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly CultureInfo EnUs = new("en-US");
    private static readonly DateTime When = new(2026, 12, 13, 16, 5, 0);

    // The text of a time in a format, the way the column shows it.
    private static string Show(DateTime when, string? format, CultureInfo culture) =>
        ModifiedText.Format(when, ModifiedText.Split(ModifiedText.Pattern(format, culture)), culture);

    [Fact]
    public void Automatic_without_a_locale_is_the_iso_date_and_the_24_hour_time()
    {
        Assert.Equal("2026-12-13 16:05", Show(When, null, Invariant));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("en-GB")]
    [InlineData("de-DE")]
    public void Automatic_with_a_locale_is_the_short_date_and_time_with_two_digit_hours(string name)
    {
        CultureInfo culture = new(name);

        // The short time's hour is written with two digits, as the times of a column align.
        string time = culture.DateTimeFormat.ShortTimePattern.Replace("h:", "hh:", StringComparison.Ordinal);
        Assert.Equal(When.ToString(culture.DateTimeFormat.ShortDatePattern + " " + time, culture), Show(When, null, culture));
    }

    [Fact]
    public void Automatic_in_en_US_and_the_g_format_show_the_hour_with_two_digits()
    {
        // The short time of the culture has its own space before AM and PM, so the expected text is built from the culture's patterns.
        CultureInfo culture = new("en-US");
        string pattern = culture.DateTimeFormat.ShortDatePattern + " " + culture.DateTimeFormat.ShortTimePattern.Replace("h:", "hh:", StringComparison.Ordinal);

        Assert.Equal(pattern, ModifiedText.Pattern(null, culture));
        Assert.Equal(pattern, ModifiedText.Pattern("g", culture));
        Assert.Equal(When.ToString(pattern, culture), Show(When, null, culture));
        Assert.Equal(When.ToString(pattern, culture), Show(When, "g", culture));
        Assert.Contains("04:05", Show(When, null, culture), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("h:mm", "hh:mm")]
    [InlineData("H:mm", "HH:mm")]
    [InlineData("hh:mm", "hh:mm")]
    [InlineData("HH:mm", "HH:mm")]
    [InlineData("hhh:mm", "hhh:mm")]
    [InlineData("'h' h:mm", "'h' hh:mm")]
    [InlineData("\"H\"H:mm", "\"H\"HH:mm")]
    [InlineData("HH\\h", "HH\\h")]
    [InlineData("\\h h", "\\h hh")]
    [InlineData("%h:mm", "hh:mm")]
    [InlineData("dd MMM yyyy h:mm tt", "dd MMM yyyy hh:mm tt")]
    public void A_single_hour_letter_is_doubled_and_the_quoted_escaped_and_doubled_ones_stay(string format, string pattern)
    {
        Assert.Equal(pattern, ModifiedText.Pattern(format, Invariant));
    }

    [Fact]
    public void A_24_hour_culture_keeps_its_hours_and_a_single_custom_H_is_doubled()
    {
        CultureInfo culture = new("de-DE");

        Assert.Equal("dd.MM.yyyy HH:mm", ModifiedText.Pattern(null, culture));
        Assert.Equal("HH:mm", ModifiedText.Pattern("t", culture));
        Assert.Equal("HH:mm", ModifiedText.Pattern("H:mm", culture));
        Assert.Equal("16:05", Show(When, "H:mm", culture));
        Assert.Equal("09:05", Show(new DateTime(2026, 12, 13, 9, 5, 0), "H:mm", culture));
    }

    [Fact]
    public void A_one_digit_hour_in_a_12_hour_format_shows_two_digits_so_the_times_align()
    {
        Assert.Equal("13/12/2026 09:05 AM", Show(new DateTime(2026, 12, 13, 9, 5, 0), "dd/MM/yyyy h:mm tt", Invariant));
        Assert.Equal("13/12/2026 04:05 PM", Show(When, "dd/MM/yyyy h:mm tt", Invariant));
        Assert.Equal("09:05 AM", Show(new DateTime(2026, 12, 13, 9, 5, 0), "h:mm tt", Invariant));
    }

    [Fact]
    public void A_format_saved_with_one_digit_hours_is_the_same_pattern_as_the_preset_with_two()
    {
        Assert.True(ModifiedText.SamePattern("dd/MM/yyyy h:mm tt", "dd/MM/yyyy hh:mm tt", Invariant));
        Assert.True(ModifiedText.SamePattern("MM/dd/yyyy h:mm tt", ModifiedText.Presets[3], Invariant));
        Assert.False(ModifiedText.SamePattern("dd/MM/yyyy HH:mm", "dd/MM/yyyy hh:mm tt", Invariant));
    }

    [Theory]
    [InlineData("yyyy-MM-dd HH:mm", "2026-12-13 16:05")]
    [InlineData("dd/MM/yyyy HH:mm", "13/12/2026 16:05")]
    [InlineData("dd/MM/yyyy hh:mm tt", "13/12/2026 04:05 PM")]
    [InlineData("MM/dd/yyyy hh:mm tt", "12/13/2026 04:05 PM")]
    [InlineData("dd MMM yyyy HH:mm", "13 Dec 2026 16:05")]
    [InlineData("dd-MMM-yyyy HH:mm", "13-Dec-2026 16:05")]
    public void Each_preset_gives_its_text_in_the_invariant_culture(string format, string expected)
    {
        Assert.Equal(expected, Show(When, format, Invariant));
    }

    [Fact]
    public void A_pattern_of_one_date_run_is_one_part()
    {
        Assert.Equal([new ModifiedRun("dd-MMM-yyyy", ModifiedRunKind.Date)], ModifiedText.Split("dd-MMM-yyyy"));
    }

    [Fact]
    public void A_time_before_the_date_is_split_into_its_own_run_in_the_order_given()
    {
        Assert.Equal(
            [new ModifiedRun("HH:mm ", ModifiedRunKind.Time), new ModifiedRun("dd/MM", ModifiedRunKind.Date)],
            ModifiedText.Split("HH:mm dd/MM"));
        Assert.Equal("16:05 13/12", Show(When, "HH:mm dd/MM", Invariant));
    }

    [Fact]
    public void Quoted_text_belongs_to_the_run_before_it()
    {
        Assert.Equal(
            [new ModifiedRun("yyyy 'at' ", ModifiedRunKind.Date), new ModifiedRun("HH:mm", ModifiedRunKind.Time)],
            ModifiedText.Split("yyyy 'at' HH:mm"));
        Assert.Equal("2026 at 16:05", Show(When, "yyyy 'at' HH:mm", Invariant));
    }

    [Fact]
    public void An_escaped_letter_is_literal_text_in_its_run()
    {
        Assert.Equal("16h", Show(When, "HH\\h", Invariant));
    }

    [Fact]
    public void A_run_of_one_character_is_formatted_as_a_custom_format_not_a_standard_one()
    {
        // "d" alone would be the standard short date, so the day is written as "%d".
        Assert.Equal([new ModifiedRun("HH:mm ", ModifiedRunKind.Time), new ModifiedRun("d", ModifiedRunKind.Date)], ModifiedText.Split("HH:mm d"));
        Assert.Equal("16:05 13", Show(When, "HH:mm d", Invariant));
        Assert.Equal("13", Show(When, "%d", Invariant));
    }

    [Fact]
    public void A_single_standard_format_letter_is_expanded_to_the_pattern_of_the_culture()
    {
        Assert.Equal(When.ToString(ModifiedText.Pattern("g", EnUs), EnUs), Show(When, "g", EnUs));
    }

    [Fact]
    public void A_blank_format_is_a_problem()
    {
        Assert.Equal("The format is blank.", ModifiedText.Problem("  ", Invariant));
    }

    [Fact]
    public void A_format_that_NET_refuses_is_a_problem()
    {
        // "q" is no standard date format letter, so the culture cannot expand it.
        Assert.Equal("Not a date format.", ModifiedText.Problem("q", Invariant));
    }

    [Fact]
    public void A_format_with_no_date_or_time_is_a_problem()
    {
        Assert.Equal("The format has no date or time.", ModifiedText.Problem("'just text'", Invariant));
    }

    [Theory]
    [InlineData("dd-MMM-yyyy")]
    [InlineData("HH:mm")]
    [InlineData("g")]
    public void A_usable_format_is_not_a_problem(string format)
    {
        Assert.Null(ModifiedText.Problem(format, EnUs));
    }

    [Fact]
    public void An_unusable_format_gives_the_automatic_text_in_the_column()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        string automatic = ModifiedText.Format(When, ModifiedText.Split(ModifiedText.Pattern(null, culture)), culture);
        var entry = new FolderEntry("a", "/x/a", false, false, 0, When);

        Assert.Equal(automatic, FileListColumns.Modified(() => When, "'just text'").Text(entry));
        Assert.Equal(automatic, FileListColumns.Modified(() => When, "  ").Text(entry));
    }

    [Fact]
    public void The_sample_is_31_december_at_1605_in_the_format()
    {
        Assert.Equal("2026-12-31 16:05", ModifiedText.Sample("yyyy-MM-dd HH:mm", 2026, Invariant));
        Assert.Equal("2030-12-31 16:05", ModifiedText.Sample(null, 2030, Invariant));
    }

    [Fact]
    public void The_width_is_the_widest_text_of_the_format()
    {
        Assert.Equal(17, ModifiedText.Width("dd-MMM-yyyy HH:mm", Invariant));
        Assert.Equal(16, ModifiedText.Width(null, Invariant));
    }

    [Fact]
    public void The_width_is_never_narrower_than_the_header_with_its_arrow()
    {
        Assert.Equal(10, ModifiedText.Width("HH", Invariant));
    }

    [Fact]
    public void The_width_is_capped_at_forty_columns()
    {
        string format = "'" + new string('x', 45) + "' HH";

        Assert.Equal(40, ModifiedText.Width(format, Invariant));
    }

    [Fact]
    public void The_parts_are_the_date_run_and_the_time_run_and_join_to_the_text()
    {
        IReadOnlyList<ModifiedRun> runs = ModifiedText.Split("dd/MM/yyyy HH:mm");

        IReadOnlyList<(string Text, ModifiedRunKind Kind)> parts = ModifiedText.Parts(When, runs, Invariant);

        Assert.Equal([("13/12/2026 ", ModifiedRunKind.Date), ("16:05", ModifiedRunKind.Time)], parts);
        Assert.Equal("13/12/2026 16:05", ModifiedText.Format(When, runs, Invariant));
    }
}
