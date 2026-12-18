using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// Confirmation dialogs. The default button is the one the user initiated the action with: Terminal.Gui makes the last
/// button of a message box the default and focuses it, so the buttons are passed in reverse.
/// </summary>
/// <remarks>
/// The synchronous methods (<c>Ask</c>, <c>Choose</c>) run the dialog application-modally and return the answer. Use them where a
/// dialog blocks the whole application anyway. The callback overloads that take a <c>from</c> view show the dialog in that view's
/// <see cref="DialogScope"/> when it is usable: the other tabs stay switchable, and the answer arrives in the callback once the dialog
/// closes. Without a usable scope they run the synchronous method and call the callback straight away.
/// </remarks>
public static class Confirm
{
    /// <summary>Asks a yes/no question with Yes as the default. Returns true only for Yes; Esc and No return false.</summary>
    public static bool Ask(IApplication app, string title, string message)
    {
        return Choose(app, title, message, "_Yes", "_No") == 0;
    }

    /// <summary>
    /// Shows one button per choice, <c>choices[0]</c> as the default. Returns the index into <paramref name="choices"/>
    /// of the button pressed, or null when the dialog was cancelled.
    /// </summary>
    public static int? Choose(IApplication app, string title, string message, params string[] choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Length == 0)
        {
            throw new ArgumentException("At least one choice is required.", nameof(choices));
        }

        return RunApplicationModal(app, new ConfirmDialog(app, title, message, choices, error: false));
    }

    /// <summary>
    /// Asks a yes/no question in the scope of <paramref name="from"/> when that scope is usable, else application-modally. Yes is the
    /// default. <paramref name="answered"/> receives true only for Yes; Esc and No give false. UI-thread only.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that asks, such as a tab's content or a scoped dialog. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="answered">Receives the answer when the dialog closes (or at once when it runs application-modally).</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> is <c>null</c>.</exception>
    public static void Ask(IApplication app, View? from, string title, string message, Action<bool> answered)
    {
        ArgumentNullException.ThrowIfNull(answered);
        Choose(app, from, title, message, ["_Yes", "_No"], choice => answered(choice == 0));
    }

    /// <summary>
    /// Shows one button per choice in the scope of <paramref name="from"/> when that scope is usable, else application-modally.
    /// <paramref name="chosen"/> receives the index of the choice pressed, or null when cancelled with Esc. <c>choices[0]</c> is the
    /// default and is focused. UI-thread only.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that asks, such as a tab's content or a scoped dialog. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="choices">The button labels, in choice order. At least one.</param>
    /// <param name="chosen">Receives the answer when the dialog closes (or at once when it runs application-modally).</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="choices"/> is empty.</exception>
    public static void Choose(IApplication app, View? from, string title, string message, string[] choices, Action<int?> chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(choices);
        if (choices.Length == 0)
        {
            throw new ArgumentException("At least one choice is required.", nameof(choices));
        }

        DialogScope? scope = DialogScope.Of(from);
        if (scope is not null && scope.IsUsable())
        {
            DialogScope.Show(app, from, new ConfirmDialog(app, title, message, choices, error: false), dialog => chosen(dialog.Choice));
            return;
        }

        chosen(Choose(app, title, message, choices));
    }

    /// <summary>
    /// Shows an error box with an OK button in the scope of <paramref name="from"/> when that scope is usable, else application-modally
    /// as a <see cref="ConfirmDialog"/> with the error scheme. A validation error raised by a scoped dialog passes that dialog as <paramref name="from"/>: the
    /// error then stacks over the dialog, and focus returns to the dialog when it closes. UI-thread only.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that reports the error, such as a scoped dialog. May be <c>null</c> (application-modal).</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="closed">Runs when the box closes (or at once after it runs application-modally). May be <c>null</c>.</param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="from"/> and <paramref name="closed"/> is <c>null</c>.</exception>
    public static void Error(IApplication app, View? from, string title, string message, Action? closed = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(message);

        DialogScope? scope = DialogScope.Of(from);
        if (scope is not null && scope.IsUsable())
        {
            DialogScope.Show(app, from, new ConfirmDialog(app, title, message, ["_OK"], error: true), _ => closed?.Invoke());
            return;
        }

        RunApplicationModal(app, new ConfirmDialog(app, title, message, ["_OK"], error: true));
        closed?.Invoke();
    }

    // Runs the dialog application-modally with app.Run, and returns its choice once it has closed. Show disposes the dialog afterwards.
    private static int? RunApplicationModal(IApplication app, ConfirmDialog dialog)
    {
        int? choice = null;
        DialogScope.Show(app, null, dialog, d => choice = d.Choice);

        return choice;
    }

    /// <summary>
    /// Maps the index of a button of a message box shown with the choices in reverse order back to the index of the
    /// choice. Null (cancelled) stays null. Pure.
    /// </summary>
    public static int? ChoiceIndex(int? button, int count)
    {
        if (button is null)
        {
            return null;
        }

        if (button < 0 || button >= count)
        {
            throw new ArgumentOutOfRangeException(nameof(button), button, "The button is not one of the choices.");
        }

        return count - 1 - button;
    }
}
