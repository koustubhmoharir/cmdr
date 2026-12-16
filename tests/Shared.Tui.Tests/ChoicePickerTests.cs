using System.Runtime.ExceptionServices;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The choice popup in both modes. Text mode: typing filters the values and highlights the first match, Down opens all of them, Up and Down
/// move, Enter and Tab accept (the text is put in, the cursor at its end, and the index in the full list is raised), Esc closes, losing the focus
/// closes, a click on a row accepts, and the popup goes below the field or above it when there is more room there. List mode: Down opens all
/// the values with the current one highlighted, Enter accepts without changing any text, and a click on the anchor opens and closes the popup.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ChoicePickerTests
{
    private static readonly string[] Values = { "alpha", "beta", "Gamma-BETA" };

    [Fact]
    public void Typing_filters_the_values_and_highlights_the_first_match()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);

            fields[0].Text = "BET";

            Assert.True(picker.IsOpen);
            Assert.Equal(new[] { "beta", "Gamma-BETA" }, picker.Shown);
            Assert.Equal("beta", picker.Highlighted);

            // Nothing matches: the popup closes.
            fields[0].Text = "zeta";

            Assert.False(picker.IsOpen);
            Assert.Empty(picker.Shown);
            Assert.Null(picker.Highlighted);
        });
    }

    [Fact]
    public void Down_on_an_empty_field_opens_all_the_values_and_Up_and_Down_move_in_them()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);

            Assert.True(fields[0].NewKeyDownEvent(Key.CursorDown));
            Assert.Equal(Values, picker.Shown);
            Assert.Equal("alpha", picker.Highlighted);

            fields[0].NewKeyDownEvent(Key.CursorDown);
            Assert.Equal("beta", picker.Highlighted);
            fields[0].NewKeyDownEvent(Key.CursorUp);
            Assert.Equal("alpha", picker.Highlighted);
            Assert.Equal(string.Empty, fields[0].Text);
        });
    }

    [Fact]
    public void Enter_puts_the_highlighted_value_in_the_field_with_the_cursor_at_its_end_and_raises_its_index_in_the_full_list()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;

            // The matches are beta (index 1) and Gamma-BETA (index 2); Down highlights the second.
            fields[0].Text = "BET";
            fields[0].NewKeyDownEvent(Key.CursorDown);
            Assert.True(fields[0].NewKeyDownEvent(Key.Enter));

            Assert.Equal("Gamma-BETA", fields[0].Text);
            Assert.Equal(fields[0].Text.Length, fields[0].InsertionPoint);
            Assert.False(picker.IsOpen);
            Assert.Equal(new[] { 2 }, accepted);
        });
    }

    [Fact]
    public void Tab_in_the_popup_puts_the_highlighted_value_in_the_field()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "al";

            Assert.True(fields[0].NewKeyDownEvent(Key.Tab));

            Assert.Equal("alpha", fields[0].Text);
            Assert.Equal(fields[0].Text.Length, fields[0].InsertionPoint);
            Assert.False(picker.IsOpen);
            Assert.Equal(new[] { 0 }, accepted);
        });
    }

    [Fact]
    public void Esc_closes_the_popup_and_keeps_the_text()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "gam";
            Assert.True(picker.IsOpen);

            Assert.True(fields[0].NewKeyDownEvent(Key.Esc));

            Assert.False(picker.IsOpen);
            Assert.Equal("gam", fields[0].Text);
            Assert.Empty(accepted);
        });
    }

    [Fact]
    public void Losing_the_focus_closes_the_popup()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            fields[0].SetFocus();
            Assert.True(fields[0].HasFocus);
            fields[0].NewKeyDownEvent(Key.CursorDown);
            Assert.True(picker.IsOpen);

            fields[1].SetFocus();

            Assert.False(picker.IsOpen);
            Assert.Empty(picker.Shown);
        });
    }

    [Fact]
    public void A_click_on_a_row_of_the_popup_accepts_that_row()
    {
        Run(20, new[] { 0, 5 }, (app, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].SetFocus();
            fields[0].NewKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();

            // The second row of the popup, through the application's mouse routing: a press, then the click on release.
            ListView popup = Popup(window);
            System.Drawing.Rectangle screen = popup.FrameToScreen();
            Click(app, new System.Drawing.Point(screen.X + 1, screen.Y + 1 - popup.Viewport.Y));

            Assert.Equal("beta", fields[0].Text);
            Assert.Equal(fields[0].Text.Length, fields[0].InsertionPoint);
            Assert.False(picker.IsOpen);
            Assert.Equal(new[] { 1 }, accepted);
        });
    }

    [Fact]
    public void The_popup_is_placed_below_the_field_by_default()
    {
        Run(20, new[] { 0, 5 }, (app, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values);
            fields[0].NewKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();

            ListView popup = Popup(window);
            Assert.True(picker.IsOpen);
            Assert.Equal(1, popup.Frame.Y);
            Assert.Equal(Values.Length, popup.Frame.Height);
            Assert.Equal(fields[0].Frame.X, popup.Frame.X);
            Assert.Equal(fields[0].Frame.Width, popup.Frame.Width);
        });
    }

    [Fact]
    public void The_popup_is_placed_above_the_field_when_there_is_more_room_there()
    {
        // The field is on row 8 of 10: one row below it, eight above, so the eight-row popup goes above and ends on the field's row.
        Run(10, new[] { 8 }, (app, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Twenty());
            fields[0].NewKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();

            ListView popup = Popup(window);
            Assert.True(picker.IsOpen);
            Assert.Equal(ChoicePicker.MaxRows, popup.Frame.Height);
            Assert.Equal(0, popup.Frame.Y);
            Assert.Equal(fields[0].Frame.Y, popup.Frame.Y + popup.Frame.Height);
        });
    }

    [Fact]
    public void In_list_mode_Down_opens_all_the_values_with_the_current_one_highlighted()
    {
        Run(20, new[] { 0 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 1);

            Assert.True(fields[0].NewKeyDownEvent(Key.CursorDown));

            Assert.Equal(Values, picker.Shown);
            Assert.Equal("beta", picker.Highlighted);
        });
    }

    [Fact]
    public void In_list_mode_a_current_index_out_of_range_highlights_the_first_value()
    {
        Run(20, new[] { 0 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 9);

            Assert.True(picker.Open());

            Assert.Equal("alpha", picker.Highlighted);
        });
    }

    [Fact]
    public void In_list_mode_Enter_raises_the_index_and_changes_no_text()
    {
        Run(20, new[] { 0 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 0);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "keep";
            fields[0].NewKeyDownEvent(Key.CursorDown);
            fields[0].NewKeyDownEvent(Key.CursorDown);

            Assert.True(fields[0].NewKeyDownEvent(Key.Enter));

            Assert.Equal(new[] { 1 }, accepted);
            Assert.Equal("keep", fields[0].Text);
            Assert.False(picker.IsOpen);
        });
    }

    [Fact]
    public void In_list_mode_Enter_while_the_popup_is_closed_is_not_taken()
    {
        Run(20, new[] { 0 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 0);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "keep";

            fields[0].NewKeyDownEvent(Key.Enter);

            Assert.False(picker.IsOpen);
            Assert.Empty(accepted);
            Assert.Equal("keep", fields[0].Text);
        });
    }

    [Fact]
    public void In_list_mode_a_click_on_the_anchor_opens_the_popup_and_a_second_click_closes_it()
    {
        Run(20, new[] { 0 }, (_, window, fields) =>
        {
            // A plain view: a text field handles the click in its own OnMouseEvent, so the picker's MouseEvent never sees it.
            var anchor = new View { X = 0, Y = 5, Width = 30, Height = 1, CanFocus = true };
            window.Add(anchor);
            ChoicePicker picker = ChoicePicker.ForList(window, anchor, Values, () => 0);

            ClickView(anchor, new System.Drawing.Point(1, 0));

            Assert.True(picker.IsOpen);
            Assert.Equal(Values, picker.Shown);

            ClickView(anchor, new System.Drawing.Point(1, 0));

            Assert.False(picker.IsOpen);
        });
    }

    [Fact]
    public void In_list_mode_a_click_on_a_row_accepts_that_row_and_changes_no_text()
    {
        Run(20, new[] { 0 }, (app, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 0);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "keep";
            fields[0].NewKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();

            ListView popup = Popup(window);
            System.Drawing.Rectangle screen = popup.FrameToScreen();
            Click(app, new System.Drawing.Point(screen.X + 1, screen.Y + 2 - popup.Viewport.Y));

            Assert.Equal(new[] { 2 }, accepted);
            Assert.Equal("keep", fields[0].Text);
            Assert.False(picker.IsOpen);
        });
    }

    [Fact]
    public void Hover_in_a_scrolled_filtered_popup_highlights_without_accepting_and_Enter_accepts_the_full_list_index()
    {
        Run(20, new[] { 0 }, (app, window, fields) =>
        {
            string[] values = Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? $"match{i:00}" : $"other{i:00}").ToArray();
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], values);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].SetFocus();
            fields[0].Text = "match";
            for (int i = 0; i < 10; i++) fields[0].NewKeyDownEvent(Key.CursorDown);
            app.LayoutAndDraw();

            ListView popup = Popup(window);
            Assert.True(popup.Viewport.Y > 0);
            int row = popup.Viewport.Y + 1;
            System.Drawing.Rectangle screen = popup.ViewportToScreen();
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new(screen.X + 1, screen.Y + 1) });
            Assert.Equal(values[row * 2], picker.Highlighted);
            Assert.Equal("match", fields[0].Text);
            Assert.True(fields[0].HasFocus);
            Assert.True(picker.IsOpen);
            Assert.Empty(accepted);

            fields[0].NewKeyDownEvent(Key.Enter);
            Assert.Equal(values[row * 2], fields[0].Text);
            Assert.Equal(new[] { row * 2 }, accepted);
            Assert.False(picker.IsOpen);
        });
    }

    [Fact]
    public void Hover_in_list_mode_highlights_and_Tab_accepts_without_changing_the_anchor_text()
    {
        Run(20, new[] { 0 }, (app, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForList(window, fields[0], Values, () => 0);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "keep";
            fields[0].SetFocus();
            picker.Open();
            app.LayoutAndDraw();
            ListView popup = Popup(window);
            System.Drawing.Rectangle screen = popup.ViewportToScreen();
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.PositionReport, ScreenPosition = new(screen.X + 1, screen.Y + 2) });

            Assert.Equal("Gamma-BETA", picker.Highlighted);
            Assert.True(fields[0].HasFocus);
            Assert.Equal("keep", fields[0].Text);
            Assert.True(picker.IsOpen);
            Assert.Empty(accepted);
            fields[0].NewKeyDownEvent(Key.Tab);
            Assert.Equal(new[] { 2 }, accepted);
            Assert.Equal("keep", fields[0].Text);
            Assert.False(picker.IsOpen);
        });
    }

    [Fact]
    public void Suggest_typing_opens_the_popup_with_nothing_highlighted()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);

            fields[0].Text = "BET";

            Assert.True(picker.IsOpen);
            Assert.Equal(new[] { "beta", "Gamma-BETA" }, picker.Shown);
            Assert.Null(picker.Highlighted);
        });
    }

    [Fact]
    public void Suggest_Down_highlights_the_first_value_and_Up_from_nothing_the_last()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);
            fields[0].Text = "BET";

            Assert.True(fields[0].NewKeyDownEvent(Key.CursorDown));
            Assert.Equal("beta", picker.Highlighted);

            // Typing again refreshes the popup with nothing highlighted, so Up highlights the last one.
            fields[0].Text = "BETA";
            Assert.Null(picker.Highlighted);
            Assert.True(fields[0].NewKeyDownEvent(Key.CursorUp));
            Assert.Equal("Gamma-BETA", picker.Highlighted);
        });
    }

    [Fact]
    public void Suggest_Down_on_an_empty_closed_field_opens_all_values_with_the_first_highlighted()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);

            Assert.True(fields[0].NewKeyDownEvent(Key.CursorDown));

            Assert.Equal(Values, picker.Shown);
            Assert.Equal("alpha", picker.Highlighted);
        });
    }

    [Fact]
    public void Suggest_Enter_with_nothing_highlighted_closes_the_popup_and_is_not_taken()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "BET";

            Assert.False(fields[0].NewKeyDownEvent(Key.Enter));

            Assert.False(picker.IsOpen);
            Assert.Equal("BET", fields[0].Text);
            Assert.Empty(accepted);
        });
    }

    [Fact]
    public void Suggest_Tab_with_nothing_highlighted_closes_the_popup_and_is_not_taken()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "al";

            Assert.False(fields[0].NewKeyDownEvent(Key.Tab));

            Assert.False(picker.IsOpen);
            Assert.Equal("al", fields[0].Text);
            Assert.Empty(accepted);
        });
    }

    [Fact]
    public void Suggest_Enter_after_Down_accepts_the_highlighted_value()
    {
        Run(20, new[] { 0, 5 }, (_, window, fields) =>
        {
            ChoicePicker picker = ChoicePicker.ForField(window, fields[0], Values, suggest: true);
            var accepted = new List<int>();
            picker.Accepted += accepted.Add;
            fields[0].Text = "BET";
            fields[0].NewKeyDownEvent(Key.CursorDown);

            Assert.True(fields[0].NewKeyDownEvent(Key.Enter));

            Assert.Equal("beta", fields[0].Text);
            Assert.False(picker.IsOpen);
            Assert.Equal(new[] { 1 }, accepted);
        });
    }

    private static string[] Twenty() => Enumerable.Range(1, 20).Select(i => $"value{i:00}").ToArray();

    /// <summary>The popup of the window: the only list the picker adds to its host.</summary>
    private static ListView Popup(Window window) => window.SubViews.OfType<ListView>().Single();

    /// <summary>A press, then the click on release, raised on the view itself at a position in its viewport.</summary>
    private static void ClickView(View view, System.Drawing.Point position)
    {
        view.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, Position = position });
        view.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, Position = position });
    }

    /// <summary>A press, then the click on release, through the application's mouse routing, then a layout and draw.</summary>
    private static void Click(IApplication app, System.Drawing.Point position)
    {
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = position });
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = position });
        app.LayoutAndDraw();
    }

    /// <summary>
    /// Runs a window of text fields, one at each of the rows given, in an application of the height given and 60 columns, and runs the test
    /// on the application's thread after a layout and draw. The window is the host of the picker a test makes. A failure is rethrown after the
    /// application has stopped.
    /// </summary>
    private static void Run(int height, int[] rows, Action<IApplication, Window, TextField[]> test)
    {
        const int width = 60;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var window = new Window { X = 0, Y = 0, Width = width, Height = height, BorderStyle = LineStyle.None };
        TextField[] fields = rows.Select(row => new TextField { X = 0, Y = row, Width = 30 }).ToArray();
        window.Add(fields);

        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                test(app, window, fields);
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
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
