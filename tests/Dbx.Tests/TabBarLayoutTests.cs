using Dbx.Tui;
using Shared.Tui;

namespace Dbx.Tests;

/// <summary>
/// The tab row's layout with exact expected strings: the separators, the modified mark, cut titles, scrolling to the selected tab with the
/// marks at the cut ends, and wide graphemes. The expected strings are written out column by column in the tests.
/// </summary>
public sealed class TabBarLayoutTests
{
    [Fact]
    public void Tabs_that_fit_are_drawn_with_separators_and_padded_to_the_width()
    {
        TabBarLayoutResult layout = TabBarLayout.Layout([new("a", false), new("bb", true)], 12, 0);

        Assert.Equal(" a │ bb* │  ", layout.Text);
        Assert.Equal(12, TextWidth.Columns(layout.Text));
        Assert.Equal([new TabBarRange(0, 0, 3), new TabBarRange(1, 4, 9)], layout.Ranges);
        Assert.Equal(0, layout.ScrollOffset);
    }

    [Fact]
    public void Tabs_exactly_as_wide_as_the_bar_are_not_scrolled_or_marked()
    {
        TabBarLayoutResult layout = TabBarLayout.Layout([new("a", false), new("bb", true)], 10, 1);

        Assert.Equal(" a │ bb* │", layout.Text);
        Assert.Equal(0, layout.ScrollOffset);
    }

    [Fact]
    public void A_bar_with_no_tabs_is_blank_and_a_bar_of_no_width_is_empty()
    {
        TabBarLayoutResult blank = TabBarLayout.Layout([], 5, -1);
        TabBarLayoutResult none = TabBarLayout.Layout([new("a", false)], 0, 0);

        Assert.Equal("     ", blank.Text);
        Assert.Empty(blank.Ranges);
        Assert.Empty(none.Cells);
        Assert.Equal(string.Empty, none.Text);
    }

    [Fact]
    public void A_title_of_exactly_the_maximum_width_is_not_cut()
    {
        string title = new('x', TabBarLayout.MaxTitleWidth);

        TabBarLayoutResult layout = TabBarLayout.Layout([new(title, false)], 40, 0);

        Assert.Equal(" " + title + " │" + new string(' ', 40 - 27), layout.Text);
    }

    [Fact]
    public void A_longer_title_is_cut_to_the_maximum_width_with_an_ellipsis()
    {
        string title = new('x', 30);

        TabBarLayoutResult layout = TabBarLayout.Layout([new(title, false)], 40, 0);

        string expectedLabel = new string('x', 23) + "…";
        Assert.Equal(" " + expectedLabel + " │" + new string(' ', 13), layout.Text);
        Assert.Equal([new TabBarRange(0, 0, 26)], layout.Ranges);
    }

    [Fact]
    public void A_cut_modified_title_keeps_the_mark_after_the_ellipsis()
    {
        string title = new('x', 30);

        TabBarLayoutResult layout = TabBarLayout.Layout([new(title, true)], 40, 0);

        // The label is 23 x, the ellipsis and the mark (25 columns), so the row is " " + label + " │" (28 columns) and 12 spaces of padding.
        Assert.Equal(" " + new string('x', 23) + "…* │" + new string(' ', 12), layout.Text);
    }

    [Fact]
    public void A_title_of_one_column_more_than_the_maximum_is_cut()
    {
        string title = new('x', TabBarLayout.MaxTitleWidth + 1);

        TabBarLayoutResult layout = TabBarLayout.Layout([new(title, false)], 40, 0);

        Assert.Equal(" " + new string('x', 23) + "… │" + new string(' ', 13), layout.Text);
    }

    [Fact]
    public void Wide_graphemes_take_two_columns_and_the_second_column_is_empty()
    {
        TabBarLayoutResult layout = TabBarLayout.Layout([new("日本", false)], 10, 0);

        Assert.Equal(" 日本 │   ", layout.Text);
        Assert.Equal(10, TextWidth.Columns(layout.Text));
        Assert.Equal("日", layout.Cells[1].Text);
        Assert.Equal(string.Empty, layout.Cells[2].Text);
        Assert.Equal("本", layout.Cells[3].Text);
    }

    [Fact]
    public void A_zero_width_joiner_emoji_is_one_grapheme_of_two_columns()
    {
        // The family is one grapheme of two columns, joined with zero-width joiners.
        const string family = "👨‍👩‍👧";

        TabBarLayoutResult layout = TabBarLayout.Layout([new("a" + family + "b", false)], 12, 0);

        Assert.Equal(" a" + family + "b │" + new string(' ', 5), layout.Text);
        Assert.Equal(12, TextWidth.Columns(layout.Text));
    }

    [Fact]
    public void A_wide_grapheme_cut_at_the_right_edge_is_replaced_by_the_mark()
    {
        // The second tab's first grapheme would be cut by the edge: it is not drawn, and the mark takes its column.
        TabBarLayoutResult layout = TabBarLayout.Layout([new("aaaa", false), new("日本", false)], 9, 0);

        Assert.Equal(" aaaa │ ›", layout.Text);
        Assert.Equal([new TabBarRange(0, 0, 6), new TabBarRange(1, 7, 8)], layout.Ranges);
    }

    [Fact]
    public void A_wide_grapheme_cut_at_the_left_edge_is_shown_as_a_space_after_the_mark()
    {
        // The first tab is scrolled off; the selected tab starts with a wide grapheme after a space.
        TabBarLayoutResult layout = TabBarLayout.Layout([new("aaaaaaaa", false), new("日本", false)], 8, 1);

        Assert.Equal(10, layout.ScrollOffset);
        Assert.Equal("‹ 日本 │", layout.Text);
        Assert.Equal(8, TextWidth.Columns(layout.Text));
        Assert.Equal([new TabBarRange(1, 1, 7)], layout.Ranges);
    }

    [Fact]
    public void A_selected_tab_at_the_end_scrolls_the_strip_so_that_it_is_fully_visible_with_a_mark_on_the_left()
    {
        var tabs = new[] { "t1", "t2", "t3", "t4", "t5" }.Select(title => new TabBarItem(title, false)).ToList();

        TabBarLayoutResult layout = TabBarLayout.Layout(tabs, 12, 4);

        Assert.Equal(13, layout.ScrollOffset);
        Assert.Equal("‹│ t4 │ t5 │", layout.Text);
        Assert.Equal([new TabBarRange(3, 2, 6), new TabBarRange(4, 7, 11)], layout.Ranges);
    }

    [Fact]
    public void A_selected_tab_at_the_start_keeps_the_strip_at_zero_with_a_mark_on_the_right()
    {
        var tabs = new[] { "t1", "t2", "t3", "t4", "t5" }.Select(title => new TabBarItem(title, false)).ToList();

        TabBarLayoutResult layout = TabBarLayout.Layout(tabs, 12, 0);

        Assert.Equal(0, layout.ScrollOffset);
        Assert.Equal(" t1 │ t2 │ ›", layout.Text);
        Assert.Equal([new TabBarRange(0, 0, 4), new TabBarRange(1, 5, 9), new TabBarRange(2, 10, 11)], layout.Ranges);
    }

    [Fact]
    public void The_scroll_is_the_smallest_that_shows_the_selected_tab_with_the_marks_it_needs()
    {
        var tabs = new[] { "t1", "t2", "t3", "t4", "t5" }.Select(title => new TabBarItem(title, false)).ToList();

        TabBarLayoutResult layout = TabBarLayout.Layout(tabs, 12, 2);

        // The strip is " t1 │ t2 │ t3 │ t4 │ t5 │" (25 columns) and the third tab's area is columns 10 to 13. An offset of 2 would
        // cover the separator and leave no room for the right mark, so the smallest offset that shows the area is 3.
        Assert.Equal(3, layout.ScrollOffset);
        Assert.Equal("‹│ t2 │ t3 ›", layout.Text);
        Assert.Equal([new TabBarRange(1, 2, 6), new TabBarRange(2, 7, 11)], layout.Ranges);
    }

    [Fact]
    public void A_modified_tab_inside_a_scrolled_strip_keeps_its_mark_and_its_range_follows_the_scroll()
    {
        var tabs = new List<TabBarItem>
        {
            new("t1", false),
            new("t2", false),
            new("t3", true),
        };

        TabBarLayoutResult layout = TabBarLayout.Layout(tabs, 8, 2);

        // The strip is 16 columns; the modified third tab's area is columns 10 to 14, and the scroll of 8 is the smallest that shows it.
        Assert.Equal(8, layout.ScrollOffset);
        Assert.Equal("‹│ t3* │", layout.Text);
        Assert.Equal([new TabBarRange(2, 2, 7)], layout.Ranges);
    }
}
