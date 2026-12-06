using Dbx.Core.Language;
using Dbx.Tui;

namespace Dbx.Tests;

/// <summary>
/// The completion popup's state, without views: opening, refiltering (keeping the selected item when it is still offered), the moves that clamp
/// and switch to committing, the scrolling of the rows, and the closing.
/// </summary>
public sealed class CompletionSessionTests
{
    [Fact]
    public void A_new_session_is_closed_with_nothing_offered()
    {
        var session = new CompletionSession();

        Assert.False(session.IsOpen);
        Assert.Null(session.Result);
        Assert.Null(session.SelectedItem);
        Assert.Equal(0, session.VisibleRows);
    }

    [Fact]
    public void Open_selects_the_first_item_in_the_mode_it_is_given()
    {
        var session = new CompletionSession();

        session.Open(Result("SELECT", "SESSION_USER", "SET"), CompletionMode.Suggesting);

        Assert.True(session.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, session.Mode);
        Assert.Equal("SELECT", session.SelectedItem);
        Assert.Equal(0, session.Selected);
        Assert.Equal(3, session.VisibleRows);
    }

    [Fact]
    public void Refilter_keeps_the_selected_item_when_the_new_result_still_offers_its_text()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SESSION_USER", "SET"), CompletionMode.Committing);
        session.Move(1);

        session.Refilter(Result("SESSION_USER", "SET"));

        Assert.Equal("SESSION_USER", session.SelectedItem);
        Assert.Equal(0, session.Selected);
        Assert.Equal(CompletionMode.Committing, session.Mode);
    }

    [Fact]
    public void Refilter_selects_the_first_item_when_the_selected_one_is_no_longer_offered()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SESSION_USER", "SET"), CompletionMode.Committing);
        session.Move(2);
        Assert.Equal("SET", session.SelectedItem);

        session.Refilter(Result("SELECT", "SESSION_USER"));

        Assert.Equal("SELECT", session.SelectedItem);
        Assert.Equal(0, session.Selected);
    }

    [Fact]
    public void Refilter_with_no_result_closes_the_popup()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SET"), CompletionMode.Committing);

        session.Refilter(null);

        Assert.False(session.IsOpen);
        Assert.Null(session.Result);
        Assert.Equal(CompletionMode.Suggesting, session.Mode);
    }

    [Fact]
    public void Refilter_of_a_closed_popup_is_an_error_because_only_an_open_popup_is_refiltered()
    {
        var session = new CompletionSession();

        Assert.Throws<InvalidOperationException>(() => session.Refilter(Result("SELECT", "SET")));
    }

    [Fact]
    public void Moving_down_switches_a_suggesting_popup_to_committing_and_moves_one_item()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SET", "SHUTDOWN"), CompletionMode.Suggesting);

        session.Move(1);

        Assert.Equal(CompletionMode.Committing, session.Mode);
        Assert.Equal(1, session.Selected);
        Assert.Equal("SET", session.SelectedItem);
    }

    [Fact]
    public void Moves_clamp_at_the_first_and_the_last_item_and_do_not_wrap()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SET", "SHUTDOWN"), CompletionMode.Suggesting);

        session.Move(-1);
        Assert.Equal(0, session.Selected);

        session.Move(10);
        Assert.Equal(2, session.Selected);

        session.Move(1);
        Assert.Equal(2, session.Selected);
    }

    [Fact]
    public void A_page_move_goes_as_many_items_as_the_popup_has_rows_and_clamps()
    {
        var session = new CompletionSession();
        session.Open(Items(25), CompletionMode.Suggesting);

        session.MovePage(1);
        Assert.Equal(10, session.Selected);
        Assert.Equal(CompletionMode.Committing, session.Mode);

        session.MovePage(1);
        Assert.Equal(20, session.Selected);

        session.MovePage(1);
        Assert.Equal(24, session.Selected);

        session.MovePage(-1);
        Assert.Equal(14, session.Selected);
    }

    [Fact]
    public void The_moves_do_nothing_on_a_closed_popup()
    {
        var session = new CompletionSession();

        session.Move(1);
        session.MovePage(1);
        session.Scroll(1);
        session.Commit();

        Assert.False(session.IsOpen);
        Assert.Equal(CompletionMode.Suggesting, session.Mode);
        Assert.Equal(0, session.Selected);
    }

    [Fact]
    public void Commit_makes_an_open_popup_committing_and_keeps_its_selection()
    {
        var session = new CompletionSession();
        session.Open(Result("SELECT", "SET"), CompletionMode.Suggesting);
        session.Refilter(Result("SELECT", "SET"));

        session.Commit();

        Assert.Equal(CompletionMode.Committing, session.Mode);
        Assert.Equal("SELECT", session.SelectedItem);
    }

    [Fact]
    public void With_more_than_ten_items_the_rows_show_ten_and_follow_the_selection_down_and_up()
    {
        var session = new CompletionSession();
        session.Open(Items(15), CompletionMode.Suggesting);
        Assert.Equal(10, session.VisibleRows);
        Assert.Equal(0, session.FirstVisible);

        session.Move(9);
        Assert.Equal(9, session.Selected);
        Assert.Equal(0, session.FirstVisible);

        session.Move(3);
        Assert.Equal(12, session.Selected);
        Assert.Equal(3, session.FirstVisible);

        session.Move(-10);
        Assert.Equal(2, session.Selected);
        Assert.Equal(2, session.FirstVisible);

        session.Move(-5);
        Assert.Equal(0, session.Selected);
        Assert.Equal(0, session.FirstVisible);
    }

    [Fact]
    public void A_wheel_scroll_moves_the_rows_within_the_items_and_keeps_the_selection_among_them()
    {
        var session = new CompletionSession();
        session.Open(Items(15), CompletionMode.Suggesting);

        session.Scroll(3);
        Assert.Equal(CompletionMode.Committing, session.Mode);
        Assert.Equal(3, session.FirstVisible);
        Assert.Equal(3, session.Selected);

        session.Scroll(100);
        Assert.Equal(5, session.FirstVisible);
        Assert.Equal(5, session.Selected);

        session.Scroll(-100);
        Assert.Equal(0, session.FirstVisible);
        Assert.Equal(5, session.Selected);
    }

    [Fact]
    public void A_refilter_that_drops_the_selected_item_brings_the_rows_back_to_the_first_item()
    {
        var session = new CompletionSession();
        session.Open(Items(15), CompletionMode.Committing);
        session.Move(14);
        Assert.Equal(5, session.FirstVisible);

        session.Refilter(Items(12));

        Assert.Equal("item00", session.SelectedItem);
        Assert.Equal(0, session.Selected);
        Assert.Equal(0, session.FirstVisible);
        Assert.Equal(10, session.VisibleRows);
    }

    [Fact]
    public void A_refilter_that_keeps_the_selected_item_keeps_its_row_in_view()
    {
        var session = new CompletionSession();
        session.Open(Items(15), CompletionMode.Committing);
        session.Move(14);

        session.Refilter(Result("item14", "item15"));

        Assert.Equal("item14", session.SelectedItem);
        Assert.Equal(0, session.Selected);
        Assert.Equal(0, session.FirstVisible);
    }

    [Fact]
    public void Close_clears_the_result_selection_and_rows()
    {
        var session = new CompletionSession();
        session.Open(Items(15), CompletionMode.Committing);
        session.Move(12);

        session.Close();

        Assert.False(session.IsOpen);
        Assert.Equal(0, session.Selected);
        Assert.Equal(0, session.FirstVisible);
        Assert.Equal(CompletionMode.Suggesting, session.Mode);
    }

    /// <summary>A result of the given items, with an empty replaced range at offset zero. The session does not read the range.</summary>
    /// <param name="items">The items.</param>
    private static CompletionResult Result(params string[] items) =>
        new(0, 0, items.Select(text => new CompletionItem(text, CompletionItemKind.Keyword)).ToList(), OpensAutomatically: true);

    /// <summary>A result of count items, named item00, item01 and so on.</summary>
    /// <param name="count">The number of items.</param>
    private static CompletionResult Items(int count) => Result(Enumerable.Range(0, count).Select(i => $"item{i:00}").ToArray());
}
