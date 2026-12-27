using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The search of a text area as typed and pressed: the keys go through the application's keyboard to the focused view, and the bar's status and
/// the selection are read after each step.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TextAreaSearchTests
{
    [Fact]
    public void Ctrl_F_opens_the_bar_with_the_field_focused_and_the_last_query_selected()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);

                Assert.True(f.Search.IsOpen);
                Assert.True(f.Bar.Visible);
                Assert.True(f.Bar.HasFieldFocus);
                Assert.Equal(string.Empty, f.Bar.Query.Text);
                Assert.Equal(string.Empty, f.Bar.Status);
            });
    }

    [Fact]
    public void Typing_moves_to_the_first_match_at_or_after_the_caret_when_the_bar_opened()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.CaretOffset = 7;
                f.Press(Key.F.WithCtrl);
                f.Type("o");

                Assert.Equal(8, f.Area.SelectionStart);
                Assert.Equal("3 of 3", f.Bar.Status);
            });
    }

    [Fact]
    public void Typing_letter_by_letter_never_jumps_past_a_match_that_still_fits()
    {
        using var f = new Fixture("lin lion");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("l");
                Assert.Equal(0, f.Area.SelectionStart);
                Assert.Equal("1 of 2", f.Bar.Status);

                f.Type("i");
                Assert.Equal(0, f.Area.SelectionStart);
                Assert.Equal("1 of 2", f.Bar.Status);

                f.Type("n");
                Assert.Equal(0, f.Area.SelectionStart);
                Assert.Equal(3, f.Area.SelectionLength);
                Assert.Equal("1 of 1", f.Bar.Status);
            });
    }

    [Fact]
    public void Typing_past_the_last_match_wraps_to_the_first_and_says_so()
    {
        using var f = new Fixture("ab ab cd");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.CaretOffset = 6;
                f.Press(Key.F.WithCtrl);
                f.Type("a");

                Assert.Equal(0, f.Area.SelectionStart);
                Assert.Equal("1 of 2, wrapped", f.Bar.Status);
            });
    }

    [Fact]
    public void F3_goes_to_the_next_match_and_wraps_at_the_end_and_Shift_F3_wraps_at_the_start()
    {
        using var f = new Fixture("a b a b a");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("a");
                Assert.Equal("1 of 3", f.Bar.Status);

                f.Press(Key.F3);
                Assert.Equal(4, f.Area.SelectionStart);
                Assert.Equal("2 of 3", f.Bar.Status);

                f.Press(Key.F3);
                Assert.Equal(8, f.Area.SelectionStart);
                Assert.Equal("3 of 3", f.Bar.Status);

                f.Press(Key.F3);
                Assert.Equal(0, f.Area.SelectionStart);
                Assert.Equal("1 of 3, wrapped", f.Bar.Status);

                f.Press(Key.F3.WithShift);
                Assert.Equal(8, f.Area.SelectionStart);
                Assert.Equal("3 of 3, wrapped", f.Bar.Status);

                f.Press(Key.F3.WithShift);
                Assert.Equal(4, f.Area.SelectionStart);
                Assert.Equal("2 of 3", f.Bar.Status);
            });
    }

    [Fact]
    public void F3_from_the_text_moves_from_the_caret_when_nothing_is_selected()
    {
        using var f = new Fixture("x a x a");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("a");
                f.Press(Key.Enter);
                Assert.True(f.Area.HasFocus);
                f.Area.CaretOffset = 3;

                f.Press(Key.F3);

                Assert.Equal(6, f.Area.SelectionStart);
                Assert.Equal("2 of 2", f.Bar.Status);
            });
    }

    [Fact]
    public void A_query_with_no_match_says_No_matches_and_selects_nothing()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("zzz");

                Assert.Equal("No matches", f.Bar.Status);
                Assert.False(f.Area.HasSelection);
            });
    }

    [Fact]
    public void A_pattern_that_does_not_compile_says_invalid_pattern_and_has_no_pattern()
    {
        using var f = new Fixture("one (two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Press(Key.R.WithAlt);
                f.Type("(");

                Assert.Equal("invalid pattern", f.Bar.Status);
                Assert.Null(f.Search.Pattern);
                Assert.Equal("invalid pattern", f.Search.Error);
            });
    }

    [Fact]
    public void A_pattern_that_times_out_says_Search_timed_out()
    {
        // A lookahead makes the pattern run on the backtracking engine, which is slow on a long run of letters that ends with a non-letter.
        using var f = new Fixture(new string('a', 40) + "!");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Press(Key.R.WithAlt);
                f.Type("(?=a)(a+)+$");

                Assert.Equal("Search timed out", f.Bar.Status);
                Assert.Empty(f.Search.Matches);
            });
    }

    [Fact]
    public void An_empty_query_shows_no_status_and_finds_nothing()
    {
        using var f = new Fixture("one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("o");
                f.Press(Key.Backspace);

                Assert.Equal(string.Empty, f.Bar.Status);
                Assert.Null(f.Search.Pattern);
            });
    }

    [Fact]
    public void A_selection_on_one_line_seeds_the_field_and_the_bar_shows_its_first_match_when_typed_again()
    {
        using var f = new Fixture("hello world, world");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.SelectRange(6, 5);
                f.Press(Key.F.WithCtrl);

                Assert.Equal("world", f.Bar.Query.Text);
                Assert.True(f.Bar.HasFieldFocus);
                Assert.Equal(2, f.Search.Matches.Count);
            });
    }

    [Fact]
    public void A_selection_over_two_lines_does_not_seed_the_field()
    {
        using var f = new Fixture("one\ntwo");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.SelectRange(2, 4);
                f.Press(Key.F.WithCtrl);

                Assert.Equal(string.Empty, f.Bar.Query.Text);
            });
    }

    [Fact]
    public void Esc_in_the_field_clears_it_and_then_closes_the_bar_and_gives_the_focus_to_the_text()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("two");

                f.Press(Key.Esc);
                Assert.True(f.Search.IsOpen);
                Assert.Equal(string.Empty, f.Bar.Query.Text);

                f.Press(Key.Esc);
                Assert.False(f.Search.IsOpen);
                Assert.False(f.Bar.Visible);
                Assert.True(f.Area.HasFocus);
            });
    }

    [Fact]
    public void Enter_in_the_field_gives_the_focus_to_the_text_and_keeps_the_match()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("two");
                f.Press(Key.Enter);

                Assert.True(f.Area.HasFocus);
                Assert.Equal(4, f.Area.SelectionStart);
                Assert.True(f.Search.IsOpen);
            });
    }

    [Fact]
    public void Esc_in_the_text_closes_an_open_bar_and_returns_true_and_with_no_bar_returns_false()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                Assert.False(f.Search.HandleEscape());

                f.Press(Key.F.WithCtrl);
                f.Press(Key.Enter);
                Assert.True(f.Search.HandleEscape());
                Assert.False(f.Search.IsOpen);
                Assert.False(f.Bar.Visible);
                Assert.False(f.Search.HandleEscape());
            });
    }

    [Fact]
    public void After_a_close_the_bar_keeps_the_last_query_for_the_next_opening_and_for_F3()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("two");
                f.Press(Key.Esc);
                f.Press(Key.Esc);
                Assert.False(f.Search.IsOpen);

                f.Press(Key.F3);
                Assert.True(f.Search.IsOpen);
                Assert.True(f.Bar.Visible);
                Assert.False(f.Bar.HasFieldFocus);
                Assert.Equal("two", f.Bar.Query.Text);
                Assert.Equal(4, f.Area.SelectionStart);
            });
    }

    [Fact]
    public void Ctrl_F_after_a_close_opens_the_bar_with_the_last_query()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("two");
                f.Press(Key.Enter);
                f.Search.HandleEscape();

                f.Press(Key.F.WithCtrl);

                Assert.Equal("two", f.Bar.Query.Text);
                Assert.True(f.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void F3_with_the_bar_closed_and_no_last_query_does_nothing()
    {
        using var f = new Fixture("one two");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F3);

                Assert.False(f.Search.IsOpen);
                Assert.False(f.Bar.Visible);
                Assert.False(f.Area.HasSelection);
            });
    }

    [Fact]
    public void An_edit_makes_the_matches_stale_and_the_next_move_finds_the_new_ones()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");
                f.Press(Key.Enter);
                IReadOnlyList<SearchMatch> before = f.Search.Matches;
                Assert.Equal(2, before.Count);

                f.Area.Text = "one two one one";
                f.Area.CaretOffset = 3;
                f.Press(Key.F3);

                Assert.NotSame(before, f.Search.Matches);
                Assert.Equal(3, f.Search.Matches.Count);
                Assert.Equal(8, f.Area.SelectionStart);
                Assert.Equal("2 of 3", f.Bar.Status);
            });
    }

    [Fact]
    public void Repeated_moves_on_an_unchanged_text_reuse_the_matches()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");
                IReadOnlyList<SearchMatch> first = f.Search.Matches;

                f.Press(Key.F3);
                f.Press(Key.F3);

                Assert.Same(first, f.Search.Matches);
            });
    }

    [Fact]
    public void A_match_reached_by_a_move_is_scrolled_into_view()
    {
        string text = string.Join('\n', Enumerable.Range(0, 60).Select(line => line == 55 ? "target" : "filler"));
        using var f = new Fixture(text, height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("target");
            },
            () =>
            {
                Assert.Equal(text.IndexOf("target", StringComparison.Ordinal), f.Area.SelectionStart);
                Assert.True(f.Area.Viewport.Y > 0);
            });
    }

    [Fact]
    public void Reveal_opens_the_bar_with_the_last_query_without_seeding_from_the_selection_or_focusing()
    {
        using var f = new Fixture("hello world");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.SelectRange(6, 5);
                f.Search.Reveal();

                Assert.True(f.Search.IsOpen);
                Assert.Equal(string.Empty, f.Bar.Query.Text);
                Assert.False(f.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void The_matches_follow_the_options_of_the_bar()
    {
        using var f = new Fixture("ONE one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");

                Assert.NotNull(f.Search.Pattern);
                Assert.Equal(2, f.Search.Matches.Count);

                f.Press(Key.C.WithAlt);
                Assert.Single(f.Search.Matches);
            });
    }

    /// <summary>
    /// The window that holds the text area and the bar. It routes the keys to the search as the owners do (the termex view, the cfgedit and dbx
    /// windows): Ctrl+F opens it, F3 and Shift+F3 move, and Esc in the text closes an open bar.
    /// </summary>
    private sealed class Host : Window
    {
        /// <summary>The search, which is set before the window runs.</summary>
        public TextAreaSearch? Search { get; set; }

        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            if (Search is null)
            {
                return base.OnKeyDown(key);
            }

            if (key == Key.F.WithCtrl)
            {
                Search.Open(focusBar: true);
                return true;
            }

            if (key == Key.F3 || key == Key.F3.WithShift)
            {
                Search.Find(next: key == Key.F3);
                return true;
            }

            if (key == Key.Esc && Search.HandleEscape())
            {
                return true;
            }

            return base.OnKeyDown(key);
        }
    }

    // Sixty lines of eight characters each, so that line n starts at offset 8 * (n - 1). Six rows show five of them.
    private static readonly string Lines = string.Concat(Enumerable.Range(1, 60).Select(n => $"line {n:00}\n"));

    [Fact]
    public void FindAt_selects_the_first_match_at_or_after_the_offset_with_the_caret_at_its_end_and_the_bar_unfocused()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                bool found = f.Search.FindAt(new SearchQuery("one", false, false, false), 1);

                Assert.True(found);
                Assert.Equal(8, f.Area.SelectionStart);
                Assert.Equal(11, f.Area.CaretOffset);
                Assert.Equal("2 of 2", f.Bar.Status);
                Assert.True(f.Search.IsOpen);
                Assert.True(f.Bar.Visible);
                Assert.False(f.Bar.HasFieldFocus);
                Assert.True(f.Area.HasFocus);
                Assert.Equal("one", f.Bar.Query.Text);
            });
    }

    [Fact]
    public void FindAt_selects_nothing_and_does_not_wrap_when_no_match_starts_at_or_after_the_offset()
    {
        using var f = new Fixture("one two one");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                bool found = f.Search.FindAt(new SearchQuery("one", false, false, false), 9);

                Assert.False(found);
                Assert.False(f.Area.HasSelection);
                Assert.Equal(9, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void F3_brings_a_match_that_the_move_scrolls_to_into_the_middle_and_leaves_one_on_the_screen_where_it_is()
    {
        using var f = new Fixture(Lines, height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("line");
                f.Press(Key.F3);
                Assert.Equal(0, f.Area.Viewport.Y);
                Assert.Equal("2 of 60", f.Bar.Status);
            },
            () =>
            {
                // Line 2 is in the second row, on the screen: the view does not move.
                Assert.Equal(0, f.Area.Viewport.Y);

                for (int i = 0; i < 8; i++)
                {
                    f.Press(Key.F3);
                }
            },
            () =>
            {
                // Line 10 is in the tenth row: the move scrolled it in, so it is shown in the middle row of the five the text area has.
                Assert.Equal("10 of 60", f.Bar.Status);
                Assert.Equal(2, f.Area.CaretVisibleRow - f.Area.Viewport.Y);
            });
    }

    [Fact]
    public void CenterCaretRow_shows_the_caret_row_in_the_middle_of_the_rows_when_the_text_allows_it()
    {
        using var f = new Fixture(Lines, height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.CaretOffset = 8 * 29;
                f.Area.CenterCaretRow();
            },
            () =>
            {
                Assert.Equal(2, f.Area.CaretVisibleRow - f.Area.Viewport.Y);
            });
    }

    [Fact]
    public void CenterCaretRow_does_not_move_the_top_past_the_start_of_the_text()
    {
        using var f = new Fixture(Lines, height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.CaretOffset = 8 * 1;
                f.Area.CenterCaretRow();
            },
            () =>
            {
                Assert.Equal(0, f.Area.Viewport.Y);
            });
    }

    [Fact]
    public void CenterCaretRow_is_kept_when_the_caret_moves_before_the_draw_and_the_draw_centres_the_last_caret()
    {
        using var f = new Fixture(Lines, height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.CaretOffset = 8 * 29;
                f.Area.CenterCaretRow();
                f.Area.CaretOffset = 8 * 30;
            },
            () =>
            {
                // The request outlives the move, so the row the caret ends on is the one in the middle.
                Assert.Equal(2, f.Area.CaretVisibleRow - f.Area.Viewport.Y);
                Assert.Equal(8 * 30, f.Area.CaretOffset);
                Assert.False(f.Area.CentreWaiting);
            });
    }

    [Fact]
    public void Two_moves_in_one_batch_centre_the_row_of_the_second_when_it_is_on_the_row_of_the_first()
    {
        // The first move (from the query) scrolls to line 30 and asks for its middle. The second move, to the other "hit" on that line, does not
        // scroll, so it does not ask again: the request of the first move must still be taken at the draw, not dropped for the caret's move.
        using var f = new Fixture(string.Join('\n', Enumerable.Range(0, 40).Select(i => i == 30 ? "hit hit" : $"row {i}")), height: 6);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Search.Open(focusBar: false);
                f.Bar.SetQuery(new SearchQuery("hit", false, false, false));
                f.Search.Find(next: true);
            });

        // Line 30 in a view of 5 rows, centred at the draw: the top is line 28, so the line is the third row.
        Assert.Equal("hit", f.Area.SelectedText);
        Assert.Equal(28, f.Area.Viewport.Y);
    }

    [Fact]
    public void Opening_the_bar_with_a_move_centres_a_match_on_the_row_the_bar_takes()
    {
        using var f = new Fixture(string.Concat(Enumerable.Range(0, 20).Select(n => $"row {n}\n")), height: 6, barTakesRow: true);

        // The last query is "row 5", on line 5, the last row of the six-row view; the bar opens with the move and takes that row.
        f.Run(
            () =>
            {
                f.Search.Open(focusBar: false);
                f.Bar.SetQuery(new SearchQuery("row 5", false, false, false));
                f.Search.Close();
            },
            () => f.Search.Find(next: true));

        // Five rows with the bar: the match is on line 5, which is then the third row, so the top is line 3.
        Assert.True(f.Search.IsOpen);
        Assert.Equal("row 5", f.Area.SelectedText);
        Assert.Equal(3, f.Area.Viewport.Y);
    }

    [Fact]
    public void A_match_on_the_screen_when_the_bar_opens_is_not_scrolled()
    {
        using var f = new Fixture(string.Concat(Enumerable.Range(0, 20).Select(n => $"row {n}\n")), height: 6, barTakesRow: true);

        // The match is on line 1, the top row of the view, and the bar takes the last row: nothing needs to move.
        f.Run(
            () =>
            {
                f.Search.Open(focusBar: false);
                f.Bar.SetQuery(new SearchQuery("row 1", false, false, false));
                f.Search.Close();
            },
            () => f.Search.Find(next: true));

        Assert.Equal(0, f.Area.Viewport.Y);
    }

    [Fact]
    public void Matches_are_painted_in_the_match_colours_and_the_selected_match_in_the_active_colours()
    {
        var area = new TextArea { Text = "one two one" };
        area.MatchSource = () => [new SearchMatch(0, 3), new SearchMatch(8, 3)];

        List<TerminalScreen> screens = TerminalHarness.Run(area, 40, 4, () => area.SelectRange(8, 3));

        TerminalScreen before = screens[0];
        Assert.Equal(SearchColors.Match(before.Normal), before.Cells[0][0].Attribute);
        Assert.Equal(SearchColors.Match(before.Normal), before.Cells[0][8].Attribute);
        Assert.Equal(before.Normal, before.Cells[0][4].Attribute);

        TerminalScreen after = screens[1];
        Assert.Equal(SearchColors.Match(after.Normal), after.Cells[0][0].Attribute);
        // The selection's own style (bold, in the editor) is kept, so the active match is compared by its colours.
        Assert.Equal(Colours(SearchColors.Active(after.Normal)), Colours(after.Cells[0][8].Attribute));
        Assert.Equal(Colours(SearchColors.Active(after.Normal)), Colours(after.Cells[0][10].Attribute));
    }

    [Fact]
    public void A_selection_that_is_not_a_match_keeps_its_colour_where_it_covers_a_match()
    {
        var area = new TextArea { Text = "one two one" };
        area.MatchSource = () => [new SearchMatch(0, 3)];

        // The selection "ne " covers the end of the first match: its two letters keep the selection's colour, the "o" does not.
        List<TerminalScreen> screens = TerminalHarness.Run(area, 40, 4, () => area.SelectRange(1, 3));

        TerminalScreen screen = screens[1];
        Assert.Equal(SearchColors.Match(screen.Normal), screen.Cells[0][0].Attribute);
        Assert.Equal(screen.Cells[0][3].Attribute, screen.Cells[0][1].Attribute);
        Assert.Equal(screen.Cells[0][3].Attribute, screen.Cells[0][2].Attribute);
        Assert.NotEqual(SearchColors.Match(screen.Normal), screen.Cells[0][1].Attribute);
    }

    [Fact]
    public void Clearing_the_match_source_removes_the_highlights_from_a_plain_text_that_was_drawn_before()
    {
        // The editor caches the lines it draws when nothing else changes them. A line drawn plain before the highlights must not keep them.
        var area = new TextArea { Text = "one two one" };

        List<TerminalScreen> screens = TerminalHarness.Run(
            area,
            40,
            4,
            () => area.MatchSource = () => [new SearchMatch(0, 3), new SearchMatch(8, 3)],
            () => area.MatchSource = null,
            () => area.MatchSource = () => [new SearchMatch(4, 3)]);

        Assert.Equal(SearchColors.Match(screens[1].Normal), screens[1].Cells[0][0].Attribute);
        Assert.Equal(screens[0].Cells[0][0].Attribute, screens[2].Cells[0][0].Attribute);
        Assert.Equal(screens[0].Cells[0][8].Attribute, screens[2].Cells[0][8].Attribute);
        Assert.Equal(SearchColors.Match(screens[3].Normal), screens[3].Cells[0][4].Attribute);
        Assert.Equal(screens[0].Cells[0][0].Attribute, screens[3].Cells[0][0].Attribute);
    }

    [Fact]
    public void A_match_across_a_wrapped_line_and_a_line_break_is_painted_on_each_of_its_cells()
    {
        var area = new TextArea { Text = "alpha beta gamma", WordWrap = true };
        area.MatchSource = () => [new SearchMatch(6, 8)];

        List<TerminalScreen> screens = TerminalHarness.Run(area, 8, 5);

        Assert.Equal("betagam", Highlighted(screens[0]));
    }

    [Fact]
    public void A_match_across_two_lines_is_painted_on_both_lines()
    {
        var area = new TextArea { Text = "ab\ncd\nef" };
        area.MatchSource = () => [new SearchMatch(1, 6)];

        List<TerminalScreen> screens = TerminalHarness.Run(area, 20, 5);

        Assert.Equal("bcde", Highlighted(screens[0]));
    }

    [Fact]
    public void A_match_after_a_tab_is_painted_where_the_tab_has_put_it()
    {
        var area = new TextArea { Text = "x\tone" };
        area.MatchSource = () => [new SearchMatch(2, 3)];

        List<TerminalScreen> screens = TerminalHarness.Run(area, 20, 4);

        Assert.Equal("one", Highlighted(screens[0]));
    }

    [Fact]
    public void Every_line_of_a_text_with_many_matches_is_painted_so_the_first_match_is_found_by_its_offset()
    {
        string text = string.Concat(Enumerable.Repeat("hit\n", 30));
        var matches = Enumerable.Range(0, 30).Select(line => new SearchMatch(line * 4, 3)).ToList();
        var area = new TextArea { Text = text };
        area.MatchSource = () => matches;

        List<TerminalScreen> screens = TerminalHarness.Run(area, 20, 30);

        Assert.All(Enumerable.Range(0, 30), row => Assert.Equal(SearchColors.Match(screens[0].Normal), screens[0].Cells[row][0].Attribute));
    }

    [Fact]
    public void Search_matches_are_painted_while_the_bar_is_open_and_removed_when_it_closes()
    {
        using var f = new Fixture("one two one");

        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");
            },
            () =>
            {
                f.Search.Close();
                f.Area.ClearSelection();
            });

        Assert.Equal(Colours(SearchColors.Active(screens[1].Normal)), Colours(screens[1].Cells[0][0].Attribute));
        Assert.Equal(SearchColors.Match(screens[1].Normal), screens[1].Cells[0][8].Attribute);
        Assert.Equal(screens[0].Cells[0][0].Attribute, screens[2].Cells[0][0].Attribute);
        Assert.Equal(screens[0].Cells[0][8].Attribute, screens[2].Cells[0][8].Attribute);
    }

    [Fact]
    public void Changing_the_query_changes_the_painted_matches()
    {
        using var f = new Fixture("one two one");

        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");
            },
            () => f.Type("x"));

        Assert.Equal(SearchColors.Match(screens[1].Normal), screens[1].Cells[0][8].Attribute);

        // "onex" matches nothing, so no move happens and the selection stays on the first match; the other match is drawn plain.
        Assert.Equal(screens[0].Cells[0][8].Attribute, screens[2].Cells[0][8].Attribute);
        Assert.NotEqual(SearchColors.Match(screens[2].Normal).Background, screens[2].Cells[0][8].Attribute.Background);
    }

    [Fact]
    public void Reloading_the_text_with_the_bar_open_neither_throws_nor_paints_offsets_past_the_end()
    {
        using var f = new Fixture("one two one, one more one");

        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Press(Key.F.WithCtrl);
                f.Type("one");
            },
            () => f.Area.LoadText("o"),
            () => f.Search.Find(next: true),
            () => f.Area.LoadText("one again, one"));

        // The reload clears the selection, so the new text's matches are all drawn in the match colour.
        Assert.Equal("No matches", f.Bar.Status);
        Assert.Equal(SearchColors.Match(screens[^1].Normal), screens[^1].Cells[0][0].Attribute);
        Assert.Equal(SearchColors.Match(screens[^1].Normal), screens[^1].Cells[0][11].Attribute);
    }

    [Fact]
    public void Only_the_searched_area_is_painted_and_a_stale_one_gets_no_highlights()
    {
        var first = new TextArea { Text = "one" };
        var second = new TextArea { Text = "one" };
        TextArea current = first;
        var search = new TextAreaSearch(() => current, _ => { });

        search.Open(focusBar: false);
        search.Bar.SetQuery(new SearchQuery("one", false, false, false));
        Assert.NotNull(first.MatchSource);
        Assert.Null(second.MatchSource);

        current = second;
        // Before the search is told, the stale area paints nothing, since it is no longer the searched one.
        Assert.Empty(first.MatchSource!());
        search.Sync();

        Assert.Null(first.MatchSource);
        Assert.NotNull(second.MatchSource);
        Assert.Single(second.MatchSource!());

        search.Close();
        Assert.Null(second.MatchSource);
    }

    /// <summary>The foreground and background of an attribute: the colours a highlight sets, without the style the cell keeps from its selection.</summary>
    private static (Color Foreground, Color Background) Colours(Terminal.Gui.Drawing.Attribute attribute) => (attribute.Foreground, attribute.Background);

    /// <summary>The text of the cells that are painted in a match colour, without the blanks, in reading order.</summary>
    private static string Highlighted(TerminalScreen screen) => string.Concat(
        screen.Cells.SelectMany(row => row)
            .Where(cell => cell.Attribute.Background == SearchColors.Match(screen.Normal).Background
                || cell.Attribute.Background == SearchColors.Active(screen.Normal).Background)
            .Where(cell => !string.IsNullOrWhiteSpace(cell.Grapheme))
            .Select(cell => cell.Grapheme));

    /// <summary>A text area in a window with its search bar on the last row, run on the application's loop.</summary>
    private sealed class Fixture : IDisposable
    {
        private readonly IApplication _app;
        private readonly Host _window;
        private readonly int _width;
        private readonly int _height;

        /// <summary>Creates the fixture with the text in the area.</summary>
        /// <param name="text">The text of the area.</param>
        /// <param name="height">The height of the window, in rows.</param>
        /// <param name="barTakesRow">
        /// True when the area gives its last row to the bar while the bar is open, as the windows do; otherwise the bar's row is always the area's
        /// last row, and the area keeps its height.
        /// </param>
        public Fixture(string text, int height = 6, bool barTakesRow = false)
        {
            _width = 60;
            _height = height;
            _app = Application.Create();
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(_width, _height);

            Area = new TextArea { X = 0, Y = 0, Width = Dim.Fill(), Height = barTakesRow ? Dim.Fill() : Dim.Fill(1), Text = text };
            Area.CaretOffset = 0;
            _window = new Host { X = 0, Y = 0, Width = _width, Height = _height, BorderStyle = LineStyle.None };
            Search = new TextAreaSearch(
                () => Area,
                open =>
                {
                    Bar.Visible = open;
                    if (barTakesRow)
                    {
                        Area.Height = open ? Dim.Fill(1) : Dim.Fill();
                    }
                });
            Search.Bar.X = 0;
            Search.Bar.Y = Pos.AnchorEnd(1);
            Search.Bar.Width = Dim.Fill();
            Search.Bar.Height = 1;
            Search.Bar.Visible = false;
            _window.Search = Search;
            _window.Add(Area, Bar);
        }

        /// <summary>The text area under test.</summary>
        public TextArea Area { get; }

        /// <summary>The search of the text area.</summary>
        public TextAreaSearch Search { get; }

        /// <summary>The search bar, which the search owns.</summary>
        public SearchBar Bar => Search.Bar;

        /// <summary>Sends a key to the application's keyboard, which routes it to the focused view and the application's bindings.</summary>
        public void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

        /// <summary>Types the text, one character as a key each, into the focused view.</summary>
        public void Type(string text)
        {
            foreach (char ch in text)
            {
                _app.Keyboard.RaiseKeyDownEvent(new Key(ch));
            }
        }

        /// <summary>Runs the window with the steps on the application's loop, and returns the screens: the first, then one after each step.</summary>
        public List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, _width, _height, steps);

        public void Dispose() => _app.Dispose();
    }
}
