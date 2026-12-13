using System.Globalization;
using Shared.Tui.Files;

namespace Shared.Tui.Tests;

/// <summary>
/// The width of the Modified column of the Open file dialog: the widest short date and time (the "g" format) of the culture, measured over every
/// month and the times of day that the format's longest texts come from. The width is <see cref="ModifiedText.Width"/> for Automatic.
/// </summary>
public sealed class ModifiedColumnWidthTests
{
    [Fact]
    public void The_width_is_the_length_of_the_longest_sample_in_en_US()
    {
        // "12/28/2026 11:59 PM": two-digit month, AM/PM and a two-digit hour.
        Assert.Equal(19, ModifiedText.Width(null, new CultureInfo("en-US")));
    }

    [Fact]
    public void The_width_is_the_length_of_the_longest_sample_in_de_DE()
    {
        // "28.12.2026 23:59": the German short time has no AM/PM.
        Assert.Equal(16, ModifiedText.Width(null, new CultureInfo("de-DE")));
    }

    [Fact]
    public void The_width_is_the_length_of_the_longest_sample_in_the_invariant_culture()
    {
        Assert.Equal(16, ModifiedText.Width(null, CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    [InlineData("")]
    public void The_width_equals_the_longest_formatted_sample(string name)
    {
        CultureInfo culture = name.Length == 0 ? CultureInfo.InvariantCulture : new CultureInfo(name);

        int longest = 0;
        for (int month = 1; month <= 12; month++)
        {
            foreach (TimeSpan time in new[] { new TimeSpan(0, 0, 0), new TimeSpan(12, 0, 0), new TimeSpan(23, 59, 0) })
            {
                longest = Math.Max(longest, (new DateTime(2026, month, 28) + time).ToString("g", culture).Length);
            }
        }

        Assert.Equal(longest, ModifiedText.Width(null, culture));
    }

    [Fact]
    public void A_null_culture_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => ModifiedText.Width(null, null!));
    }
}
