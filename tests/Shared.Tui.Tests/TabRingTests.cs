using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The Tab ring of the dialogs: Tab and Shift+Tab move through the content controls and then the buttons, wrapping, and a dialog that
/// is not attached to the ring throws when it is first run. The keys are sent as the application receives them.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TabRingTests
{
    private const int Width = 80;
    private const int Height = 30;

    [Fact]
    public void Tab_and_Shift_Tab_go_through_two_fields_and_both_buttons_for_two_laps_each_way()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var second = new TextField { Width = 10, Y = 1 };
        var cancel = new Button { Text = "_Cancel" };
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([first, second], [cancel, ok]);
        View[] stops = [first, second, cancel, ok];

        Run(app, dialog,
            () => first.SetFocus(),
            () =>
            {
                // Forward: field, field, Cancel, OK, field, ... The second lap restores the button focused last before the first.
                foreach (int expected in new[] { 1, 2, 3, 0, 1, 2, 3, 0 })
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                    Assert.True(stops[expected].HasFocus, $"Tab did not reach stop {expected}");
                }
            },
            () =>
            {
                foreach (int expected in new[] { 3, 2, 1, 0, 3, 2, 1, 0 })
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Tab.WithShift);
                    Assert.True(stops[expected].HasFocus, $"Shift+Tab did not reach stop {expected}");
                }
            });
    }

    [Fact]
    public void Tab_moves_one_stop_when_the_dialog_is_attached_twice()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var second = new TextField { Width = 10, Y = 1 };
        var dialog = new TestDialog([first, second], [new Button { Text = "_OK" }]);

        Run(app, dialog,
            () =>
            {
                TabRing.Attach(dialog);
                first.SetFocus();
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(second.HasFocus);
            });
    }

    [Fact]
    public void A_field_in_a_tab_group_is_part_of_the_ring()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var inGroup = new TextField { Width = 10 };
        var last = new TextField { Width = 10, Y = 2 };
        var group = new View { CanFocus = true, TabStop = TabBehavior.TabGroup, Y = 1, Width = 10, Height = 1 };
        group.Add(inGroup);
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([first, group, last], [ok]);
        View[] stops = [first, inGroup, last, ok];

        Run(app, dialog,
            () => first.SetFocus(),
            () =>
            {
                foreach (int expected in new[] { 1, 2, 3, 0 })
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                    Assert.True(stops[expected].HasFocus, $"Tab did not reach stop {expected}");
                }
            });
    }

    [Fact]
    public void A_hidden_or_disabled_field_is_skipped_and_a_field_shown_again_is_included()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var hidden = new TextField { Width = 10, Y = 1, Visible = false };
        var disabled = new TextField { Width = 10, Y = 2, Enabled = false };
        var last = new TextField { Width = 10, Y = 3 };
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([first, hidden, disabled, last], [ok]);

        Run(app, dialog,
            () => first.SetFocus(),
            () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(last.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(ok.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(first.HasFocus);

                hidden.Visible = true;
            },
            () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(hidden.HasFocus);
            });
    }

    [Fact]
    public void An_option_selector_is_one_stop()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var selector = new OptionSelector { Labels = ["One", "Two", "Three"], Y = 1 };
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([first, selector], [ok]);

        Run(app, dialog,
            () => first.SetFocus(),
            () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(selector.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(ok.HasFocus);
            });
    }

    [Fact]
    public void A_choice_box_is_one_stop()
    {
        using IApplication app = NewApp();
        var first = new TextField { Width = 10 };
        var choice = new ChoiceBox(["x", "y"], 0) { Y = 1 };
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([first, choice], [ok]);

        Run(app, dialog,
            () => first.SetFocus(),
            () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(choice.HasFocus);
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(ok.HasFocus);
            });
    }

    [Fact]
    public void A_text_area_that_inserts_tabs_keeps_the_Tab_key()
    {
        using IApplication app = NewApp();
        var area = new TextArea { Width = 20, Height = 3, TabInserts = true };
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([area], [ok]);

        Run(app, dialog,
            () => area.SetFocus(),
            () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                Assert.True(area.HasFocus);
                Assert.Contains('\t', area.Text);
            });
    }

    [Fact]
    public void Left_and_Right_move_between_three_buttons_and_wrap_at_both_ends()
    {
        using IApplication app = NewApp();
        var one = new Button { Text = "_One" };
        var two = new Button { Text = "_Two" };
        var three = new Button { Text = "_Three" };
        var dialog = new TestDialog([], [one, two, three]);

        Run(app, dialog,
            () => one.SetFocus(),
            () => Press(app, Key.CursorRight),
            () => Assert.True(two.HasFocus),
            () => Press(app, Key.CursorRight),
            () => Assert.True(three.HasFocus),
            () => Press(app, Key.CursorRight),
            () => Assert.True(one.HasFocus),
            () => Press(app, Key.CursorLeft),
            () => Assert.True(three.HasFocus),
            () => Press(app, Key.CursorLeft),
            () => Assert.True(two.HasFocus));
    }

    [Fact]
    public void Left_and_Right_in_a_field_keep_the_focus_in_the_field()
    {
        using IApplication app = NewApp();
        var field = new TextField { Width = 10, Text = "abc" };
        var ok = new Button { Text = "_OK" };
        var cancel = new Button { Text = "_Cancel" };
        var dialog = new TestDialog([field], [cancel, ok]);

        Run(app, dialog,
            () => field.SetFocus(),
            () =>
            {
                Press(app, Key.CursorRight);
                Assert.True(field.HasFocus);
                Press(app, Key.CursorLeft);
                Assert.True(field.HasFocus);
            });
    }

    [Fact]
    public void Left_and_Right_with_one_button_keep_the_focus_on_it()
    {
        using IApplication app = NewApp();
        var ok = new Button { Text = "_OK" };
        var dialog = new TestDialog([], [ok]);

        Run(app, dialog,
            () => ok.SetFocus(),
            () =>
            {
                Press(app, Key.CursorRight);
                Press(app, Key.CursorLeft);
                Assert.True(ok.HasFocus);
            });
    }

    [Fact]
    public void A_dialog_that_is_not_attached_throws_naming_its_type_when_it_is_initialized()
    {
        using IApplication app = NewApp();
        var dialog = new UnattachedDialog();

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
        {
            dialog.BeginInit();
            dialog.EndInit();
        });

        Assert.Contains(typeof(UnattachedDialog).FullName!, ex.Message);
        Assert.Contains("TabRing.Attach(this)", ex.Message);
    }

    [Fact]
    public void A_dialog_that_attaches_itself_in_its_constructor_initializes_without_throwing()
    {
        using IApplication app = NewApp();
        var dialog = new AttachedDialog();

        dialog.BeginInit();
        dialog.EndInit();
    }

    [Fact]
    public void A_dialog_of_Terminal_Gui_is_not_checked()
    {
        using IApplication app = NewApp();
        var dialog = new Dialog();

        dialog.BeginInit();
        dialog.EndInit();
    }

    [Fact]
    public void A_dialog_derived_from_a_Terminal_Gui_dialog_other_than_Dialog_is_not_checked()
    {
        using IApplication app = NewApp();
        using var dialog = new DerivedOpenDialog();

        dialog.BeginInit();
        dialog.EndInit();
    }

    private static IApplication NewApp()
    {
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);

        return app;
    }

    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    // A dialog with the given content views and buttons, attached to the ring as the dialogs of the applications are.
    private sealed class TestDialog : Dialog<bool>
    {
        public TestDialog(View[] content, Button[] buttons)
        {
            Title = "Test";

            foreach (View view in content)
            {
                Add(view);
            }

            foreach (Button button in buttons)
            {
                AddButton(button);
            }

            TabRing.Attach(this);
        }
    }

    private sealed class UnattachedDialog : Dialog
    {
    }

    private sealed class AttachedDialog : Dialog
    {
        public AttachedDialog() => TabRing.Attach(this);
    }

    // A file dialog of the application: OpenDialog moves the focus itself, so it is not attached.
    private sealed class DerivedOpenDialog : OpenDialog
    {
    }

    // Runs the steps in order, each in its own timer, then stops the dialog. A failing step stops the later ones, and its exception is
    // rethrown after the application has stopped.
    private static void Run(IApplication app, Dialog<bool> top, params Action[] steps)
    {
        Exception? failure = null;
        for (int i = 0; i < steps.Length; i++)
        {
            Action step = steps[i];
            app.AddTimeout(TimeSpan.FromMilliseconds(150 + (150 * i)), () =>
            {
                try
                {
                    if (failure is null)
                    {
                        app.LayoutAndDraw();
                        step();
                    }
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                return false;
            });
        }

        app.AddTimeout(TimeSpan.FromMilliseconds(150 + (150 * steps.Length)), () =>
        {
            app.RequestStop(top);

            return false;
        });
        app.Run(top);

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
