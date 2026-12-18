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
    public void CenterCaretRow_is_dropped_when_the_caret_moves_before_the_draw()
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
                // The caret moved on, so no middle was asked for: the caret is on the bottom row, as the scroll to it leaves it.
                Assert.NotEqual(2, f.Area.CaretVisibleRow - f.Area.Viewport.Y);
                Assert.Equal(8 * 30, f.Area.CaretOffset);
            });
    }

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
        public Fixture(string text, int height = 6)
        {
            _width = 60;
            _height = height;
            _app = Application.Create();
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(_width, _height);

            Area = new TextArea { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(1), Text = text };
            Area.CaretOffset = 0;
            _window = new Host { X = 0, Y = 0, Width = _width, Height = _height, BorderStyle = LineStyle.None };
            Search = new TextAreaSearch(() => Area, open => Bar.Visible = open);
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

        /// <summary>Runs the window with the steps on the application's loop.</summary>
        public void Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, _width, _height, steps);

        public void Dispose() => _app.Dispose();
    }
}
