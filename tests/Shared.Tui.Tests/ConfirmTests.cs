using System.Runtime.ExceptionServices;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

[Collection("Terminal GUI")]
public sealed class ConfirmTests
{
    private const int W = 80;
    private const int H = 24;
    private const int MaxTicks = 500;
    private const string Title = "Question";
    private const string Message = "Remove these files?";

    [Fact]
    public void Hosted_file_question_distinguishes_the_label_directory_name_and_warning()
    {
        using IApplication app = NewApp();
        View content = HostedContent(out Window window);
        var fields = Confirm.FileQuestion(Path.Combine("reports", "draft.txt"), "Save changes?", "Unsaved edits will be lost.");
        var screens = TerminalHarness.RunWindow(app, window, W, H,
            () => Confirm.Choose(app, content, Title, fields, ["Yes", "No"], _ => { }),
            () => { });

        TerminalScreen screen = screens[^1];
        Assert.NotEqual(screen.At("File:").Foreground, screen.At("reports").Foreground);
        Assert.NotEqual(screen.At("reports").Foreground, screen.At("draft.txt").Foreground);
        Assert.NotEqual(screen.At("Unsaved edits").Foreground, screen.At("Save changes?").Foreground);
        Assert.Equal(screen.At("Save changes?").Background, screen.At("draft.txt").Background);
    }

    [Fact]
    public void Hosted_confirm_draws_its_title_and_message_with_the_normal_attribute_and_the_focused_button_with_focus()
    {
        using IApplication app = NewApp();
        View content = HostedContent(out Window window);
        Dialog? dialog = null;
        List<TerminalScreen> screens = TerminalHarness.RunWindow(app, window, W, H,
            () => Confirm.Choose(app, content, Title, Message, ["Yes", "No"], _ => { }),
            () => dialog = (Dialog)DialogScope.Of(content)!.TopDialog!);

        Assert.NotNull(dialog);
        TerminalScreen screen = screens[^1];
        Attribute normal = dialog.GetScheme().Normal;
        Assert.Equal(normal, screen.At(Title));
        Assert.Equal(normal, screen.At(Message));
        Assert.Equal(FocusedButton(dialog).GetAttributeForRole(VisualRole.Focus), screen.At("Yes"));
        Assert.NotEqual(dialog.GetScheme().Focus, screen.At(Title));
    }

    [Fact]
    public void Application_modal_confirm_draws_its_title_and_message_with_the_normal_attribute()
    {
        using IApplication app = NewApp();
        TerminalScreen? screen = null;
        Attribute normal = default;
        Attribute focus = default;

        // The dialog is read while it is open: after it closes it is disposed.
        int? answer = ChooseWhile(app, ["Yes", "No"],
            () =>
            {
                var dialog = (Dialog)app.TopRunnableView!;
                normal = dialog.GetScheme().Normal;
                focus = FocusedButton(dialog).GetAttributeForRole(VisualRole.Focus);
                screen = TerminalHarness.Capture(app, dialog, W, H);
                Press(app, Key.Enter);
            });

        Assert.Equal(0, answer);
        Assert.NotNull(screen);
        Assert.Equal(normal, screen.At(Title));
        Assert.Equal(normal, screen.At(Message));
        Assert.Equal(focus, screen.At("Yes"));
    }

    [Fact]
    public void Application_modal_confirm_returns_the_first_choice_for_Enter_and_null_for_Esc()
    {
        using IApplication app = NewApp();

        int? enter = ChooseWhile(app, ["_Save", "_Discard", "_Cancel"], () => Press(app, Key.Enter));
        int? escape = ChooseWhile(app, ["_Save", "_Discard", "_Cancel"], () => Press(app, Key.Esc));

        Assert.Equal(0, enter);
        Assert.Null(escape);
    }

    [Fact]
    public void Hosted_confirm_moves_the_focus_left_and_right_across_three_buttons_and_wraps()
    {
        using IApplication app = NewApp();
        View content = HostedContent(out Window window);
        Dialog? dialog = null;
        Button[] buttons = [];
        List<string> focused = [];

        TerminalHarness.RunWindow(app, window, W, H,
            () => Confirm.Choose(app, content, Title, Message, ["Yes", "No", "Later"], _ => { }),
            () =>
            {
                dialog = (Dialog)DialogScope.Of(content)!.TopDialog!;
                buttons = dialog.Buttons;
                buttons[0].SetFocus();
            },
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorLeft),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorLeft),
            () => focused.Add(FocusedIndex(dialog!, buttons)));

        Assert.Equal(["0", "1", "2", "0", "2", "1"], focused);
    }

    [Fact]
    public void Application_modal_confirm_moves_the_focus_left_and_right_across_three_buttons_and_wraps()
    {
        using IApplication app = NewApp();
        List<string> focused = [];
        Dialog? dialog = null;
        Button[] buttons = [];

        int? answer = ChooseWhile(app, ["Yes", "No", "Later"],
            () =>
            {
                dialog = (Dialog)app.TopRunnableView!;
                buttons = dialog.Buttons;
                buttons[0].SetFocus();
            },
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorRight),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorLeft),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.CursorLeft),
            () => focused.Add(FocusedIndex(dialog!, buttons)),
            () => Press(app, Key.Enter));

        Assert.Equal(["0", "1", "2", "0", "2", "1"], focused);
        Assert.Equal(1, answer);
    }

    [Fact]
    public void Left_and_Right_in_a_hosted_field_keep_the_focus_in_the_field()
    {
        using IApplication app = NewApp();
        View content = HostedContent(out Window window);
        var field = new TextField { Text = "abc", Width = 10 };
        Dialog? dialog = null;
        List<bool> inField = [];

        TerminalHarness.RunWindow(app, window, W, H,
            () => Confirm.Choose(app, content, Title, Message, ["Yes", "No"], _ => { }),
            () =>
            {
                dialog = (Dialog)DialogScope.Of(content)!.TopDialog!;
                dialog.Add(field);
                field.SetFocus();
            },
            () =>
            {
                Press(app, Key.CursorRight);
                Press(app, Key.CursorLeft);
                inField.Add(field.HasFocus);
            });

        Assert.Equal([true], inField);
    }

    // The content of a tab: a root in a window, marked as a dialog scope, so dialogs shown from it are hosted.
    private static View HostedContent(out Window window)
    {
        var content = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
        window = new Window { X = 0, Y = 0, Width = W, Height = H, BorderStyle = LineStyle.None };
        window.Add(content);
        DialogScope.Mark(content);
        content.SetFocus();

        return content;
    }

    private static IApplication NewApp()
    {
        IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(W, H);

        return app;
    }

    // Runs the application-modal confirmation with the steps and returns its answer. The steps start once the dialog is the top
    // runnable, one a tick of the loop. A step that fails, or a dialog that stays open for too many ticks, stops the dialog, and the
    // exception is rethrown after the dialog has closed.
    private static int? ChooseWhile(IApplication app, string[] choices, params Action[] steps)
    {
        Exception? failure = null;
        int next = 0;
        int ticks = 0;
        object? timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            try
            {
                if (++ticks > MaxTicks) throw new TimeoutException("The confirmation did not close.");

                if (app.TopRunnableView is Dialog && next < steps.Length)
                {
                    app.LayoutAndDraw();
                    steps[next++]();
                }

                return true;
            }
            catch (Exception ex)
            {
                failure = ex;
                app.RequestStop();

                return false;
            }
        });

        int? answer = Confirm.Choose(app, Title, Message, choices);

        // Removed so that it does not run the rest of its steps in a later confirmation.
        app.RemoveTimeout(timer!);
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return answer;
    }

    private static void Press(IApplication app, Key key) => app.Keyboard.RaiseKeyDownEvent(key);

    // The button with the focus. Fails when no button or more than one has the focus.
    private static Button FocusedButton(Dialog dialog) => dialog.Buttons.Single(b => b.HasFocus);

    // The position of the focused button in the dialog's buttons, as text, so the expected values read as positions.
    private static string FocusedIndex(Dialog dialog, Button[] buttons) => Array.IndexOf(buttons, FocusedButton(dialog)).ToString();
}
