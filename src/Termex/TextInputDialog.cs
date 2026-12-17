using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// A dialog with a text field and one or more buttons. Enter gives the text with the default button, a button gives it with that button, and Esc
/// cancels. With one button, the button is OK.
/// </summary>
internal sealed class TextInputDialog : Dialog<string?>, IScopedDialog
{
    /// <summary>The text that was entered, and the index of the button that gave it.</summary>
    internal readonly record struct Answer(string Text, int Button);

    private readonly TextField _field;
    private readonly int _defaultButton;
    private int? _pressed;

    private TextInputDialog(string title, string initial, string[] buttons, int defaultButton)
    {
        Title = title; Width = 50; Height = 5;
        _field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Text = initial };
        TextFieldCopy.SendToTerminal(_field);
        Add(_field);
        _defaultButton = defaultButton;

        // The buttons are added in reverse, as Confirm adds them: the first one given ends up rightmost, where the message boxes put the first
        // choice, and Tab moves through them as they are shown. AddButton makes the last one added the default; it is then set to the one asked for.
        var added = new Button[buttons.Length];
        for (int index = buttons.Length - 1; index >= 0; index--)
        {
            int pressed = index;
            var button = new Button { Text = buttons[index] };
            button.Accepting += (_, e) => { e.Handled = true; Accept(pressed); };
            AddButton(button);
            added[index] = button;
        }

        for (int index = 0; index < added.Length; index++) added[index].IsDefault = index == defaultButton;
        DefaultAcceptView = added[defaultButton];
        _field.SelectAll();
        TabRing.Attach(this);
    }

    /// <summary>The answer when the dialog closed with a button, or null when it was cancelled. Valid after the dialog has closed.</summary>
    internal Answer? Outcome => Result is { } text && _pressed is { } button ? new Answer(text, button) : null;

    /// <summary>
    /// Asks for a text in the scope of <paramref name="from"/> (see <see cref="DialogScope.Show{TDialog}"/>) and gives it to <paramref name="done"/>
    /// when the dialog closes, or null when it was cancelled. The button is OK.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that asks, such as the tab's content. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="initial">The text the field starts with, selected.</param>
    /// <param name="done">Receives the text, or null when cancelled.</param>
    internal static void Ask(IApplication app, View? from, string title, string initial, Action<string?> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        AskWithButtons(app, from, title, initial, ["_OK"], 0, answer => done(answer?.Text));
    }

    /// <summary>
    /// Asks for a text with one button per action, in the scope of <paramref name="from"/>, and gives the answer to <paramref name="done"/> when the
    /// dialog closes, or null when it was cancelled. Enter gives the text with the default button, as the button would.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that asks, such as the tab's content. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="initial">The text the field starts with, selected.</param>
    /// <param name="buttons">The button labels, in order. At least one.</param>
    /// <param name="defaultButton">The index of the default button in <paramref name="buttons"/>.</param>
    /// <param name="done">Receives the answer, or null when cancelled.</param>
    internal static void AskWithButtons(IApplication app, View? from, string title, string initial, string[] buttons, int defaultButton, Action<Answer?> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(buttons);
        if (buttons.Length == 0) throw new ArgumentException("At least one button is required.", nameof(buttons));
        if ((uint)defaultButton >= (uint)buttons.Length) throw new ArgumentOutOfRangeException(nameof(defaultButton));

        var dialog = new TextInputDialog(title, initial, buttons, defaultButton);
        DialogScope.Show(app, from, dialog, closed => done(closed.Outcome));
    }

    private void Accept(int button)
    {
        _pressed = button;
        Result = _field.Text;
        RequestStop();
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc) { RequestStop(); return true; }
        if (key == Key.Enter) { Accept(_defaultButton); return true; }
        return base.OnKeyDown(key);
    }
}
