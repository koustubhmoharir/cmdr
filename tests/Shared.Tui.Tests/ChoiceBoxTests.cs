using System.Runtime.ExceptionServices;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The choice box: one row with the label shown and a ▾ in the last column, drawn with the focus role when it has the focus. Down or a click
/// opens its drop-down with the current label highlighted, Enter or a click on a row picks it and raises Changed, Esc closes the drop-down, and
/// Left, Right and Space do nothing. The constructor and Attach check their arguments.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ChoiceBoxTests
{
    private static readonly string[] Labels = { "Alpha", "Beta", "Gamma" };

    [Fact]
    public void It_draws_the_label_and_the_arrow_in_the_last_column()
    {
        var box = new ChoiceBox(Labels, 1);

        TerminalScreen screen = TerminalHarness.Run(box, 12, 1)[0];

        Assert.Equal("Beta".PadRight(11) + "▾", screen.Text(0));
        Assert.Equal("▾", screen.Cells[0][11].Grapheme);
    }

    [Fact]
    public void A_narrow_box_cuts_the_label_and_keeps_the_arrow_last()
    {
        var box = new ChoiceBox(["Alphabet"], 0);

        TerminalScreen screen = TerminalHarness.Run(box, 5, 1)[0];

        Assert.Equal(TextWidth.Truncate("Alphabet", 4) + "▾", screen.Text(0));
        Assert.Equal("▾", screen.Cells[0][4].Grapheme);
    }

    [Fact]
    public void The_label_is_drawn_with_the_focus_role_while_the_box_has_the_focus()
    {
        // The box is the only focusable view, so it has the focus from the first draw. The roles are read in the step, while the application
        // runs; the harness's screens carry the host's roles, not the box's.
        var box = new ChoiceBox(Labels, 1);
        Terminal.Gui.Drawing.Attribute? focus = null;
        Terminal.Gui.Drawing.Attribute? normal = null;

        List<TerminalScreen> screens = TerminalHarness.Run(box, 12, 1, () =>
        {
            focus = box.GetAttributeForRole(VisualRole.Focus);
            normal = box.GetAttributeForRole(VisualRole.Normal);
        });

        Assert.NotEqual(focus, normal);
        Assert.Equal(focus, screens[0].At("Beta"));
        Assert.Equal(focus, screens[1].At("Beta"));
    }

    [Fact]
    public void The_label_is_drawn_with_the_normal_role_while_the_box_has_no_focus()
    {
        // A field above the box takes the focus first, so the box starts unfocused.
        var field = new TextField { X = 0, Y = 0, Width = 12 };
        var box = new ChoiceBox(Labels, 1) { X = 0, Y = 1, Width = 12 };
        var host = new View();
        host.Add(field, box);
        Terminal.Gui.Drawing.Attribute? normal = null;

        List<TerminalScreen> screens = TerminalHarness.Run(host, 12, 2, () => normal = box.GetAttributeForRole(VisualRole.Normal));

        Assert.False(box.HasFocus);
        Assert.Equal(normal, screens[0].At("Beta"));
    }

    [Fact]
    public void The_constructor_refuses_an_empty_list_an_index_out_of_range_and_no_list()
    {
        Assert.Throws<ArgumentNullException>(() => new ChoiceBox(null!, 0));
        Assert.Throws<ArgumentException>(() => new ChoiceBox(Array.Empty<string>(), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChoiceBox(Labels, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChoiceBox(Labels, Labels.Length));
    }

    [Fact]
    public void Attach_refuses_a_second_call_and_a_null_host()
    {
        Run(10, (_, window, box) =>
        {
            Assert.Throws<ArgumentNullException>(() => box.Attach(null!));
            Assert.NotNull(box.Picker);

            Assert.Throws<InvalidOperationException>(() => box.Attach(window));
        });
    }

    [Fact]
    public void Down_opens_the_drop_down_with_the_current_label_highlighted()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();

            Assert.True(box.NewKeyDownEvent(Key.CursorDown));

            Assert.True(box.Picker!.IsOpen);
            Assert.Equal(Labels, box.Picker.Shown);
            Assert.Equal("Beta", box.Picker.Highlighted);
        });
    }

    [Fact]
    public void Enter_picks_the_highlighted_label_sets_the_index_and_raises_Changed()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();
            int changed = 0;
            box.Changed += () => changed++;
            box.NewKeyDownEvent(Key.CursorDown);
            box.NewKeyDownEvent(Key.CursorDown);

            Assert.True(box.NewKeyDownEvent(Key.Enter));

            Assert.Equal(2, box.Index);
            Assert.Equal("Gamma", box.Label);
            Assert.Equal(1, changed);
            Assert.False(box.Picker!.IsOpen);
        });
    }

    [Fact]
    public void Enter_with_the_drop_down_closed_is_not_taken()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();
            int changed = 0;
            box.Changed += () => changed++;

            box.NewKeyDownEvent(Key.Enter);

            Assert.Equal(1, box.Index);
            Assert.Equal(0, changed);
        });
    }

    [Fact]
    public void Picking_the_label_already_shown_still_raises_Changed()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();
            int changed = 0;
            box.Changed += () => changed++;
            box.NewKeyDownEvent(Key.CursorDown);

            box.NewKeyDownEvent(Key.Enter);

            Assert.Equal(1, box.Index);
            Assert.Equal(1, changed);
        });
    }

    [Fact]
    public void Esc_closes_the_drop_down_and_changes_nothing()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();
            int changed = 0;
            box.Changed += () => changed++;
            box.NewKeyDownEvent(Key.CursorDown);

            Assert.True(box.NewKeyDownEvent(Key.Esc));

            Assert.False(box.Picker!.IsOpen);
            Assert.Equal(1, box.Index);
            Assert.Equal(0, changed);
        });
    }

    [Fact]
    public void Left_Right_and_Space_do_nothing()
    {
        Run(10, (_, window, box) =>
        {
            box.SetFocus();
            int changed = 0;
            box.Changed += () => changed++;

            box.NewKeyDownEvent(Key.CursorLeft);
            box.NewKeyDownEvent(Key.CursorRight);
            box.NewKeyDownEvent(Key.Space);

            Assert.Equal(1, box.Index);
            Assert.False(box.Picker!.IsOpen);
            Assert.Equal(0, changed);
        });
    }

    [Fact]
    public void A_click_on_the_box_opens_the_drop_down_and_a_click_on_a_row_picks_it()
    {
        Run(10, (app, window, box) =>
        {
            int changed = 0;
            box.Changed += () => changed++;
            ClickView(box, new System.Drawing.Point(1, 0));

            Assert.True(box.Picker!.IsOpen);
            Assert.Equal("Beta", box.Picker.Highlighted);

            // The third row of the drop-down, through the application's mouse routing: a press, then the click on release.
            app.LayoutAndDraw();
            ListView popup = window.SubViews.OfType<ListView>().Single();
            System.Drawing.Rectangle screen = popup.FrameToScreen();
            Click(app, new System.Drawing.Point(screen.X + 1, screen.Y + 2 - popup.Viewport.Y));

            Assert.Equal(2, box.Index);
            Assert.Equal(1, changed);
            Assert.False(box.Picker.IsOpen);
        });
    }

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
    /// Runs a window with a choice box at its top left, attached to the window after the window's other subviews, in an application of the
    /// height given and 60 columns, and runs the test on the application's thread after a layout and draw. A failure is rethrown after the
    /// application has stopped.
    /// </summary>
    private static void Run(int height, Action<IApplication, Window, ChoiceBox> test)
    {
        const int width = 60;
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var window = new Window { X = 0, Y = 0, Width = width, Height = height, BorderStyle = LineStyle.None };
        var box = new ChoiceBox(Labels, 1) { X = 0, Y = 0, Width = 20 };
        window.Add(box);
        box.Attach(window);

        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                test(app, window, box);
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
