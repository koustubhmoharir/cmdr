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
    public void Automatic_with_a_locale_is_the_short_date_and_time_that_g_gives(string name)
    {
        CultureInfo culture = new(name);

        Assert.Equal(When.ToString("g", culture), Show(When, null, culture));
    }

    [Theory]
    [InlineData("yyyy-MM-dd HH:mm", "2026-12-13 16:05")]
    [InlineData("dd/MM/yyyy HH:mm", "13/12/2026 16:05")]
    [InlineData("dd/MM/yyyy h:mm tt", "13/12/2026 4:05 PM")]
    [InlineData("MM/dd/yyyy h:mm tt", "12/13/2026 4:05 PM")]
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
        Assert.Equal(When.ToString("g", EnUs), Show(When, "g", EnUs));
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
