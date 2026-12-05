using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>The divider row as exact strings: the tabs, the rule, the status at the right end, the highlighted tab and the clicks.</summary>
public sealed class ResultsBarTests
{
    private static readonly string[] ResultAndMessages = ["Result 1", "Messages"];

    [Fact]
    public void Before_the_first_run_the_divider_is_Results_and_a_rule()
    {
        ResultsBarRow row = ResultsBar.Layout([], -1, string.Empty, 80);

        Assert.Equal(" Results " + new string('─', 71), row.Text);
        Assert.Empty(row.Tabs);
    }

    [Fact]
    public void The_tabs_are_separated_by_a_divider_and_the_status_is_at_the_right_end()
    {
        ResultsBarRow row = ResultsBar.Layout(ResultAndMessages, 0, "1 row · 0.12 s", 60);

        Assert.Equal(" Result 1 │ Messages " + new string('─', 60 - 21 - 16) + " 1 row · 0.12 s ", row.Text);
        Assert.Equal(60, TextWidthOf(row.Text));
    }

    [Fact]
    public void The_selected_tab_is_its_own_part_and_the_others_are_normal()
    {
        ResultsBarRow row = ResultsBar.Layout(ResultAndMessages, 1, string.Empty, 40);

        Assert.Equal(" Messages ", row.Parts.Single(part => part.Selected).Text);
        Assert.Contains(row.Parts, part => part.Text == " Result 1 " && !part.Selected);
    }

    [Fact]
    public void A_click_on_a_tab_finds_its_index_and_a_click_on_the_divider_or_the_rule_finds_none()
    {
        ResultsBarRow row = ResultsBar.Layout(ResultAndMessages, 0, string.Empty, 60);

        Assert.Equal(0, row.TabAt(0));
        Assert.Equal(0, row.TabAt(9));
        Assert.Equal(-1, row.TabAt(10));
        Assert.Equal(1, row.TabAt(11));
        Assert.Equal(1, row.TabAt(20));
        Assert.Equal(-1, row.TabAt(21));
    }

    [Fact]
    public void A_narrow_row_cuts_the_tabs_and_drops_the_status()
    {
        ResultsBarRow row = ResultsBar.Layout(ResultAndMessages, 0, "1 row · 0.12 s", 12);

        Assert.Equal(" Result 1 │…", row.Text);
        Assert.Equal(1, row.TabAt(11));
    }

    [Fact]
    public void A_status_too_long_for_the_row_is_cut_and_a_rule_column_stays()
    {
        ResultsBarRow row = ResultsBar.Layout(ResultAndMessages, 0, "first 10 000 of 12 345 rows · 0.50 s", 40);

        Assert.Equal(40, TextWidthOf(row.Text));
        Assert.EndsWith("…", row.Text, StringComparison.Ordinal);
        Assert.Contains("─", row.Text, StringComparison.Ordinal);
    }

    private static int TextWidthOf(string text) => Shared.Tui.TextWidth.Columns(text);
}
