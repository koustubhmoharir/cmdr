using System.Runtime.ExceptionServices;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

/// <summary>
/// The hints line as drawn and as clicked: a left click performs the key under it, through the application's keyboard, and the view takes
/// no focus. A press alone performs nothing, and a click on text with no target does nothing.
/// </summary>
[Collection("Terminal GUI")]
public sealed class HintsLineTests
{
    // Three targets and a plain run, as a row of key hints: "f filter  -/+ level  ^Q quit".
    private static readonly Hint Sample = KeyHints.Join(
        KeyHints.Bound('f', "f filter"),
        KeyHints.Concat(KeyHints.Bound('-', "-"), KeyHints.Plain("/"), KeyHints.Bound('+', "+"), KeyHints.Plain(" level")),
        KeyHints.Bound(Key.Q.WithCtrl, "^Q quit"));

    private static readonly Hint DeleteRows = KeyHints.Bound(Key.Delete, "Delete rows");

    [Fact]
    public void Keys_actions_plain_text_and_spaced_arrows_have_distinct_colours_and_keep_targets()
    {
        var line = new HintsLine();
        Hint hint = KeyHints.Join(KeyHints.Bound(Key.CursorLeft.WithAlt, "Alt+← → Scope"),
            KeyHints.Bound(Key.Enter, "Open"), KeyHints.Plain("plain"), KeyHints.Bound(Key.Esc, "Esc"));
        line.Show(hint, KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));
        TerminalScreen screen = TerminalHarness.Run(line, 50, 1)[0];

        AssertKey(screen, 0, "Alt");
        AssertKey(screen, 6, "second arrow");
        AssertButton(screen, 8, "Scope");
        AssertButton(screen, 15, "action-only label");
        AssertBar(screen, hint.Text.IndexOf("plain", StringComparison.Ordinal), "plain text");
        AssertKey(screen, hint.Text.IndexOf("Esc", StringComparison.Ordinal), "standalone key");
        AssertKey(screen, 43, "right key");
        AssertButton(screen, 46, "right action");
        Assert.Equal((Key)Key.CursorLeft.WithAlt, line.KeyAt(8, 50));
        Assert.Equal((Key)Key.Enter, line.KeyAt(15, 50));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(46, 50));
    }

    [Fact]
    public void Dialog_shortcuts_stand_out_without_adding_click_targets()
    {
        var line = new HintsLine();
        line.Show("Enter Open  Ins Add", message: false);
        var screen = TerminalHarness.Run(line, 30, 1)[0];
        Assert.NotEqual(screen.Cells[0][0].Attribute.Foreground, screen.Cells[0][6].Attribute.Foreground);
        Assert.Equal(screen.Cells[0][0].Attribute.Foreground, screen.Cells[0][12].Attribute.Foreground);
        Assert.Null(line.KeyAt(12, 30));
    }

    [Fact]
    public void The_line_cannot_take_the_focus()
    {
        Assert.False(new HintsLine().CanFocus);
    }

    [Fact]
    public void Columns_are_display_columns_so_a_wide_glyph_takes_the_columns_it_is_drawn_in()
    {
        // Two wide characters take four columns, so the plain space is column 4 and the key after it is column 5.
        Assert.Equal(4, TextWidth.Columns("文件"));
        var line = new HintsLine();
        line.Show(KeyHints.Concat(KeyHints.Bound('f', "文件"), KeyHints.Plain(" "), KeyHints.Bound('x', "x")));

        Assert.Equal((Key)'f', line.KeyAt(0, 200));
        Assert.Equal((Key)'f', line.KeyAt(3, 200));
        Assert.Null(line.KeyAt(4, 200));
        Assert.Equal((Key)'x', line.KeyAt(5, 200));
        Assert.Null(line.KeyAt(6, 200));
    }

    [Fact]
    public void A_left_click_on_text_without_a_target_is_consumed_and_performs_nothing()
    {
        var line = new HintsLine();
        line.Show(Sample);

        // "level" has no target.
        int column = Sample.Text.IndexOf("level", StringComparison.Ordinal);
        Assert.True(line.HandleMouse(At(column, MouseFlags.LeftButtonClicked)));
        Assert.Null(line.KeyAt(column, 200));
        Assert.Empty(KeysRaisedBy(Sample, column, MouseFlags.LeftButtonClicked));
    }

    [Fact]
    public void A_press_alone_does_not_perform_the_key_but_is_handled()
    {
        var line = new HintsLine();
        line.Show(Sample);

        Assert.True(line.HandleMouse(At(0, MouseFlags.LeftButtonPressed)));
        Assert.Empty(KeysRaisedBy(Sample, 0, MouseFlags.LeftButtonPressed));
    }

    [Fact]
    public void A_press_and_release_on_the_line_are_handled_and_a_press_past_the_text_performs_nothing()
    {
        var line = new HintsLine();
        line.Show(Sample);

        Assert.True(line.HandleMouse(At(200, MouseFlags.LeftButtonPressed)));
        Assert.True(line.HandleMouse(At(0, MouseFlags.LeftButtonReleased)));
        Assert.Empty(KeysRaisedBy(Sample, 0, MouseFlags.LeftButtonReleased));
    }

    [Fact]
    public void A_press_release_and_click_perform_the_key_exactly_once()
    {
        var raised = KeysRaisedBy(Sample, 0, MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonReleased, MouseFlags.LeftButtonClicked);

        Assert.Equal(new[] { ((Key)'f', false) }, raised);
    }

    [Fact]
    public void A_quick_second_click_reported_as_a_double_click_performs_the_key_for_that_click()
    {
        var raised = KeysRaisedBy(
            Sample,
            0,
            MouseFlags.LeftButtonPressed,
            MouseFlags.LeftButtonReleased,
            MouseFlags.LeftButtonClicked,
            MouseFlags.LeftButtonPressed,
            MouseFlags.LeftButtonReleased,
            MouseFlags.LeftButtonDoubleClicked);

        Assert.Equal(new[] { ((Key)'f', false), ((Key)'f', false) }, raised);
    }

    [Fact]
    public void The_target_cells_are_drawn_as_buttons_and_the_rest_of_the_row_on_the_bar_colours()
    {
        var line = new HintsLine();
        line.Show(Sample);

        TerminalScreen screen = TerminalHarness.Run(line, 120, 1)[0];
        string text = Sample.Text;

        Assert.Equal(text, screen.Text(0));
        AssertKey(screen, 0, "f filter");
        AssertKey(screen, text.IndexOf("-", StringComparison.Ordinal), "-");
        AssertKey(screen, text.IndexOf("+", StringComparison.Ordinal), "+");
        AssertBar(screen, text.IndexOf("level", StringComparison.Ordinal), "level");
        AssertBar(screen, text.IndexOf("/", StringComparison.Ordinal), "/");
        AssertBar(screen, text.IndexOf("  ", StringComparison.Ordinal), "separator");
        AssertBar(screen, 119, "the empty end of the row");
    }

    [Fact]
    public void A_too_long_hint_is_cut_at_the_right_edge_with_an_ellipsis_as_logvu_draws_it()
    {
        // Pinned before HintsLine takes the cmdr layout: the cut text, the ellipsis in the last column, and the colours of the cells.
        var line = new HintsLine();
        line.Show(Sample);

        TerminalScreen wide = TerminalHarness.Run(line, 20, 1)[0];
        Assert.Equal("f filter  -/+ level…", wide.Text(0));
        AssertKey(wide, 0, "f filter");
        AssertKey(wide, 10, "-");
        AssertBar(wide, 11, "/");
        AssertKey(wide, 12, "+");
        AssertBar(wide, 19, "the ellipsis, on a plain space of the text");

        // The ellipsis takes the colours of its index in the text: index 4 is a letter of "f filter", so the ellipsis is a button.
        TerminalScreen narrow = TerminalHarness.Run(line, 5, 1)[0];
        Assert.Equal("f fi…", narrow.Text(0));
        AssertButton(narrow, 4, "the ellipsis, on a letter of a target");
    }

    // The right part of the cmdr bar: the quit key, drawn at the right edge.
    private static readonly Hint Quit = KeyHints.Concat(KeyHints.Plain(KeyHints.Separator), KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));

    [Fact]
    public void The_right_part_stays_at_the_right_edge_and_its_quit_key_is_at_its_columns()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Join(KeyHints.Bound(Key.Enter, "Enter Start"), KeyHints.Bound(Key.F5, "F5 Restart")), Quit);

        // The right part is "  ^Q Quit" (9 columns), so it starts at column 51 of a 60-column line.
        Assert.Null(line.KeyAt(51, 60));
        Assert.Null(line.KeyAt(52, 60));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(53, 60));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(59, 60));
        Assert.Null(line.KeyAt(60, 60));
    }

    [Fact]
    public void The_left_text_is_cut_to_make_room_for_the_right_part_and_its_targets_keep_their_columns()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Join(KeyHints.Bound(Key.Enter, "Enter Start"), KeyHints.Bound(Key.F5, "F5 Restart")), Quit);

        // At 20 columns the right part starts at column 11, and the left text has 9 columns before its gap: "Enter Start" is cut inside
        // its target, so the Enter target still covers column 0.
        Assert.Equal((Key)Key.Enter, line.KeyAt(0, 20));
        Assert.Null(line.KeyAt(9, 20));
        Assert.Null(line.KeyAt(10, 20));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(13, 20));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(19, 20));
    }

    [Fact]
    public void The_left_text_keeps_a_gap_of_two_columns_before_a_right_part_that_it_is_cut_for()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Bound(Key.Delete, "Delete rows"), KeyHints.Bound(CommandPalette.OpenKey, "^F1 Commands"));

        // Twenty columns: the right part takes 12, so the left text has 6 columns, "Delet…", and two gap columns (6 and 7) before the right part.
        TerminalScreen screen = TerminalHarness.Run(line, 20, 1)[0];

        Assert.Equal("Delet…  ^F1 Commands", screen.Text(0));
        Assert.Equal((Key)Key.Delete, line.KeyAt(0, 20));
        Assert.Equal((Key)Key.Delete, line.KeyAt(5, 20));
        Assert.Null(line.KeyAt(6, 20));
        Assert.Null(line.KeyAt(7, 20));
        Assert.Equal((Key)CommandPalette.OpenKey, line.KeyAt(8, 20));
        AssertBar(screen, 6, "the first gap column");
        AssertBar(screen, 7, "the second gap column");
        AssertKey(screen, 5, "the ellipsis of the cut key");
    }

    [Fact]
    public void Clicking_the_gap_before_the_right_part_performs_nothing()
    {
        var line = new HintsLine();
        line.Show(DeleteRows, KeyHints.Bound(CommandPalette.OpenKey, "^F1 Commands"));

        Assert.True(line.HandleMouse(At(6, MouseFlags.LeftButtonClicked)));
        Assert.True(line.HandleMouse(At(7, MouseFlags.LeftButtonClicked)));
        Assert.Null(line.KeyAt(6, 20));
        Assert.Null(line.KeyAt(7, 20));
    }

    [Fact]
    public void Left_text_that_just_fits_beside_the_gap_is_not_cut()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Bound(Key.Delete, "Delete rows"), KeyHints.Bound(CommandPalette.OpenKey, "^F1 Commands"));

        // Twenty-five columns: the right part starts at 13, and "Delete rows" (11 columns) fills the columns before the gap.
        TerminalScreen screen = TerminalHarness.Run(line, 25, 1)[0];

        Assert.Equal("Delete rows  ^F1 Commands", screen.Text(0));
        Assert.Equal((Key)Key.Delete, line.KeyAt(10, 25));
        Assert.Null(line.KeyAt(11, 25));
        Assert.Null(line.KeyAt(12, 25));
        Assert.Equal((Key)CommandPalette.OpenKey, line.KeyAt(13, 25));
    }

    [Fact]
    public void A_line_so_narrow_that_no_left_text_fits_beside_the_gap_cuts_the_left_text_as_before()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Bound(Key.Delete, "Delete rows"), KeyHints.Bound(CommandPalette.OpenKey, "^F1 Commands"));

        // Thirteen columns: the right part starts at column 1, so no left text fits with its gap. The left text is cut to that column, with no gap.
        TerminalScreen screen = TerminalHarness.Run(line, 13, 1)[0];

        Assert.Equal(13, screen.Text(0).Length);
        Assert.EndsWith("^F1 Commands", screen.Text(0), StringComparison.Ordinal);
        Assert.Equal((Key)CommandPalette.OpenKey, line.KeyAt(1, 13));
    }

    [Fact]
    public void A_line_narrower_than_the_right_part_shows_the_start_of_it_at_column_zero()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Bound(Key.Enter, "Enter Start"), Quit);

        // Five columns of "  ^Q Quit" are "  ^Q…": the quit key is on the ^ at column 2.
        Assert.Null(line.KeyAt(0, 5));
        Assert.Null(line.KeyAt(1, 5));
        Assert.Equal((Key)Key.Q.WithCtrl, line.KeyAt(2, 5));
    }

    [Fact]
    public void The_right_part_is_drawn_as_buttons_at_the_right_edge_and_the_left_text_is_cut_before_it()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Join(KeyHints.Bound(Key.Enter, "Enter Start"), KeyHints.Bound(Key.F5, "F5 Restart")), Quit);

        TerminalScreen screen = TerminalHarness.Run(line, 20, 1)[0];

        // The left part has 9 columns before its gap: "Enter St" and an ellipsis. The ellipsis takes the colours of the character at its
        // index, which is the "a" of "Enter Start", so it is a button too. The two gap columns and the right part's own two spaces are the bar.
        Assert.Equal("Enter St…    ^Q Quit", screen.Text(0));
        AssertKey(screen, 0, "Enter");
        AssertButton(screen, 8, "the ellipsis");
        AssertBar(screen, 9, "the first gap column");
        AssertBar(screen, 10, "the second gap column");
        AssertBar(screen, 11, "the spaces before the right part");
        AssertKey(screen, 13, "^");
        AssertButton(screen, 19, "the end of the quit key");
    }

    [Fact]
    public void A_line_narrower_than_the_right_part_draws_its_start_only()
    {
        var line = new HintsLine();
        line.Show(KeyHints.Bound(Key.Enter, "Enter Start"), Quit);

        TerminalScreen screen = TerminalHarness.Run(line, 5, 1)[0];

        Assert.Equal("  ^Q…", screen.Text(0));
        AssertKey(screen, 2, "^");
    }

    [Fact]
    public void The_text_of_the_row_is_drawn_on_the_view_normal_colours_and_not_the_bar_colours()
    {
        var line = new HintsLine();
        line.Show(Sample);

        TerminalScreen screen = TerminalHarness.Run(line, 120, 1)[0];

        // The check is meaningful only when the normal colours differ from the bar's, so that is asserted first.
        Assert.False(screen.Normal.Background.Equals(BarColors.Background));
        Assert.False(screen.Normal.Foreground.Equals(BarColors.Text));
        Attribute level = screen.Cells[0][Sample.Text.IndexOf("level", StringComparison.Ordinal)].Attribute;
        Assert.True(level.Background.Equals(screen.Normal.Background), "level background");
        Assert.True(level.Foreground.Equals(screen.Normal.Foreground), "level text");
    }

    [Fact]
    public void A_message_is_bold_on_the_normal_colours_and_has_no_targets()
    {
        var line = new HintsLine();
        line.Show("Saved ~/cmdr.json", message: true, right: "  ^Q Quit");

        Assert.Empty(line.Shown.Targets);
        Assert.Empty(line.ShownRight.Targets);
        TerminalScreen screen = TerminalHarness.Run(line, 40, 1)[0];

        Assert.Equal("Saved ~/cmdr.json", screen.Text(0).Substring(0, 17));
        Assert.Equal("^Q Quit", screen.Text(0).Substring(33, 7));
        for (int column = 0; column < 17; column++)
        {
            Attribute cell = screen.Cells[0][column].Attribute;
            Assert.Equal(TextStyle.Bold, cell.Style);
            Assert.True(cell.Background.Equals(screen.Normal.Background), $"column {column} background");
            Assert.True(cell.Foreground.Equals(screen.Normal.Foreground), $"column {column} text");
        }

        for (int column = 0; column < 40; column++)
        {
            Assert.Null(line.KeyAt(column, 40));
        }
    }

    [Fact]
    public void Showing_hints_keeps_their_text_and_targets_for_the_next_draw()
    {
        var line = new HintsLine();
        Hint hint = KeyHints.Join(KeyHints.Bound(Key.Space, "Space Mark"));
        line.Show(hint, Quit);

        Assert.Equal(hint.Text, line.Shown.Text);
        Assert.Equal(hint.Targets, line.Shown.Targets);
        Assert.Equal(Quit.Text, line.ShownRight.Text);
    }

    /// <summary>
    /// A subscriber that handles the key on the first click must not make the second click's key handled on arrival: each click raises
    /// its own copy of the key. Each delivery is recorded with the Handled flag it arrives with.
    /// </summary>
    [Fact]
    public void Each_click_on_a_target_delivers_its_key_unhandled_even_after_a_subscriber_handled_the_previous_one()
    {
        var raised = KeysRaisedBy(Sample, 0, MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonClicked, MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonClicked);

        Assert.Equal(new[] { ((Key)'f', false), ((Key)'f', false) }, raised);
    }

    /// <summary>
    /// Shows <paramref name="hint"/> on a 60-column line in an application, raises the flags of a mouse event at display column
    /// <paramref name="column"/> of the line, one after another, and returns each key the application's keyboard raised, with the Handled flag
    /// it arrived with. The subscriber handles every key, as a key handler does.
    /// </summary>
    private static List<(Key Key, bool HandledOnArrival)> KeysRaisedBy(Hint hint, int column, params MouseFlags[] flags)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(60, 1);
        var window = new Window { X = 0, Y = 0, Width = 60, Height = 1, BorderStyle = LineStyle.None };
        var line = new HintsLine { X = 0, Y = 0, Width = 60, Height = 1 };
        line.Show(hint);
        window.Add(line);

        var raised = new List<(Key Key, bool HandledOnArrival)>();
        app.Keyboard.KeyDown += (_, key) =>
        {
            raised.Add((key, key.Handled));
            key.Handled = true;
        };

        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                var screen = line.FrameToScreen();
                var position = new System.Drawing.Point(screen.X + column, screen.Y);
                foreach (MouseFlags flag in flags)
                {
                    app.Mouse.RaiseMouseEvent(new Mouse { Flags = flag, ScreenPosition = position });
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                app.RequestStop(window);
            }

            return false;
        });
        app.Run(window);
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        return raised;
    }

    [Fact]
    public void A_followed_bar_with_the_focus_shows_the_search_keys_and_the_hint_comes_back_when_the_focus_leaves()
    {
        using IApplication app = NewApp();
        Window window = FollowingWindow(out View other, out SearchBar bar, out HintsLine line);

        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, Width, Height,
            () => bar.FocusField(selectAll: false),
            () => Assert.Equal(SearchHint.Build(hasText: false).Text, line.Shown.Text),
            () => other.SetFocus(),
            () => Assert.Equal(Sample.Text, line.Shown.Text));

        Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", screens[1].Text(2), StringComparison.Ordinal);
        Assert.Contains("Enter Pane  Esc Close", screens[1].Text(2), StringComparison.Ordinal);
        Assert.StartsWith(Sample.Text, screens[^1].Text(2), StringComparison.Ordinal);
    }

    [Fact]
    public void The_Esc_label_follows_the_text_of_the_field_including_a_change_by_SetQuery()
    {
        using IApplication app = NewApp();
        Window window = FollowingWindow(out _, out SearchBar bar, out HintsLine line);

        TerminalHarness.RunWindow(app, window, Width, Height,
            () => bar.FocusField(selectAll: false),
            () => bar.SetQuery(new SearchQuery("x", false, false, false)),
            () => Assert.Contains("Esc Clear", line.Shown.Text, StringComparison.Ordinal),
            () => bar.SetQuery(new SearchQuery(string.Empty, false, false, false)),
            () => Assert.Contains("Esc Close", line.Shown.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_message_is_shown_in_place_of_the_search_keys_and_a_hint_shown_meanwhile_comes_back_when_the_focus_leaves()
    {
        using IApplication app = NewApp();
        Window window = FollowingWindow(out View other, out SearchBar bar, out HintsLine line);

        TerminalHarness.RunWindow(app, window, Width, Height,
            () => bar.FocusField(selectAll: false),
            () => line.Show("Saved", message: true),
            () => Assert.Equal("Saved", line.Shown.Text),
            () => line.Show(Sample),
            () => Assert.Equal(SearchHint.Build(hasText: false).Text, line.Shown.Text),
            () => other.SetFocus(),
            () => Assert.Equal(Sample.Text, line.Shown.Text));
    }

    [Fact]
    public void Unfollowing_the_bar_shows_the_hint_last_shown_even_while_its_field_has_the_focus()
    {
        using IApplication app = NewApp();
        Window window = FollowingWindow(out _, out SearchBar bar, out HintsLine line);

        TerminalHarness.RunWindow(app, window, Width, Height,
            () => bar.FocusField(selectAll: false),
            () => line.Unfollow(bar),
            () => Assert.Equal(Sample.Text, line.Shown.Text));
    }

    [Fact]
    public void A_left_click_on_Alt_C_Case_while_the_field_has_the_focus_performs_Alt_C()
    {
        using IApplication app = NewApp();
        Window window = FollowingWindow(out _, out SearchBar bar, out HintsLine line);
        var raised = new List<Key>();
        app.Keyboard.KeyDown += (_, key) =>
        {
            raised.Add(key);
            key.Handled = true;
        };

        TerminalHarness.RunWindow(app, window, Width, Height,
            () => bar.FocusField(selectAll: false),
            () =>
            {
                System.Drawing.Rectangle screen = line.FrameToScreen();
                var position = new System.Drawing.Point(screen.X + 2, screen.Y);
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = position });
                app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = position });
            });

        Assert.Equal(new[] { Key.C.WithAlt }, raised);
    }

    private const int Width = 80;
    private const int Height = 3;

    private static IApplication NewApp()
    {
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);

        return app;
    }

    // Three rows: a focusable view, the search bar and the line, which follows the bar. The line shows Sample.
    private static Window FollowingWindow(out View other, out SearchBar bar, out HintsLine line)
    {
        other = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, CanFocus = true };
        bar = new SearchBar { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 };
        line = new HintsLine { X = 0, Y = 2, Width = Dim.Fill(), Height = 1 };
        line.Show(Sample);
        line.Follow(bar);

        var window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = LineStyle.None };
        window.Add(other, bar, line);

        return window;
    }

    private static Mouse At(int x, MouseFlags flags) => new() { Flags = flags, Position = new(x, 0) };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Buttons_use_the_palette_for_the_normal_background(bool light)
    {
        var line = new HintsLine();
        line.SetScheme(new Scheme(new Attribute(new Color(128, 128, 128), light ? new Color(255, 255, 255) : new Color(0, 0, 0))));
        line.Show(KeyHints.Bound(Key.Enter, "Enter Start"));
        TerminalScreen screen = TerminalHarness.Run(line, 20, 1)[0];
        Attribute key = screen.Cells[0][0].Attribute;
        Attribute label = screen.Cells[0][6].Attribute;
        Assert.Equal(light ? new Color(0xDE, 0xE4, 0xED) : new Color(0x34, 0x3C, 0x49), key.Background);
        Assert.Equal(key.Background, label.Background);
        Assert.Equal(light ? new Color(0x80, 0x50, 0x0B) : new Color(0xE0, 0xBE, 0x7E), key.Foreground);
        Assert.Equal(light ? new Color(0x37, 0x41, 0x51) : new Color(0xD8, 0xDE, 0xE9), label.Foreground);
        Assert.Equal(TextStyle.None, key.Style);
        Assert.Equal(TextStyle.None, label.Style);
    }

    private static void AssertButton(TerminalScreen screen, int column, string what)
    {
        Attribute cell = screen.Cells[0][column].Attribute;
        Assert.True(cell.Background.Equals(HintColors.Dark.Background), $"{what} background");
        Assert.True(cell.Foreground.Equals(HintColors.Dark.Text), $"{what} text");
    }

    private static void AssertKey(TerminalScreen screen, int column, string what)
    {
        Attribute cell = screen.Cells[0][column].Attribute;
        Assert.True(cell.Background.Equals(HintColors.Dark.Background), $"{what} background");
        Assert.True(cell.Foreground.Equals(HintColors.Dark.Key), $"{what} text");
    }

    private static void AssertBar(TerminalScreen screen, int column, string what)
    {
        Attribute cell = screen.Cells[0][column].Attribute;
        Assert.True(cell.Background.Equals(screen.Normal.Background), $"{what} background");
        Assert.True(cell.Foreground.Equals(screen.Normal.Foreground), $"{what} text");
    }
}
