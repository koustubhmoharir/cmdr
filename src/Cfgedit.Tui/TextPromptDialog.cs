using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// A dialog with one labelled text field: the attribute name of an add, or the root element of a new XML file. OK passes the text to the
/// apply function; an error it returns is shown above the buttons and the dialog stays open with the text as typed. Cancel and Esc close
/// it. OK is the default.
/// </summary>
internal sealed class TextPromptDialog : Dialog<bool>, IScopedDialog
{
    /// <summary>The width limit: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 60;

    /// <summary>The height the dialog asks for: the field and the error row under it, above the buttons.</summary>
    internal const int WantedHeight = 7;

    private readonly IApplication _app;
    private readonly Func<string, string?> _apply;
    private readonly Label _error;
    private readonly TextField _field;

    private TextPromptDialog(IApplication app, string title, string label, string text, Func<string, string?> apply)
    {
        _app = app;
        _apply = apply;
        Title = title;

        // Sized at every layout, so the dialog follows the terminal (or its tab, when hosted) when it is resized.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, AvailableWidth)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(WantedHeight, AvailableHeight)));

        var prompt = new Label { X = 0, Y = 0, Width = Math.Max(1, label.Length + 2), Height = 1, Text = label + ":" };
        _field = new TextField { X = Math.Max(1, label.Length + 2), Y = 0, Width = Dim.Fill(), Height = 1, Text = text };
        // Right under the field: the buttons cover the bottom rows of the content area, so a label anchored
        // to its end is hidden.
        _error = new Label { X = 0, Y = 1, Width = Dim.Fill(), Height = 1, Text = string.Empty };
        Add(prompt, _field, _error);

        var cancel = new Button { Text = "_Cancel" };
        var ok = new Button { Text = "_OK" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(cancel);
        AddButton(ok);

        // Terminal.Gui makes the last button added the default; Enter means OK.
        ok.IsDefault = true;
        cancel.IsDefault = false;
        _field.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The error shown above the buttons, or empty when there is none. For the tests.</summary>
    internal string ErrorText => _error.Text;

    /// <summary>The field, for the tests.</summary>
    internal TextField Field => _field;

    // The room the dialog has: the tab's layer when it is hosted in one (see DialogScope), else the screen.
    private int AvailableWidth => SuperView?.Viewport.Width ?? _app.Screen.Width;
    private int AvailableHeight => SuperView?.Viewport.Height ?? _app.Screen.Height;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> when it closes, with true when the
    /// apply function accepted the text and false when the dialog was cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title.</param>
    /// <param name="label">The field's label, such as "Name".</param>
    /// <param name="text">The text the field starts with.</param>
    /// <param name="apply">Applies the text. Returns the error to show, or null when the text was applied.</param>
    /// <param name="done">Receives true when the text was accepted, false when cancelled.</param>
    public static void Ask(IApplication app, View? from, string title, string label, string text, Func<string, string?> apply, Action<bool> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(done);
        DialogScope.Show(app, from, new TextPromptDialog(app, title, label, text, apply), dialog => done(dialog.Result == true));
    }

    /// <summary>
    /// The application-modal form, for the new-file flow that runs before the file's tab exists: it runs the dialog with <c>app.Run</c> and
    /// returns its answer, true when the text was accepted. Equivalent to <see cref="Ask(IApplication, View?, string, string, string, Func{string, string?}, Action{bool})"/>
    /// with no <c>from</c>, whose fallback calls back before it returns.
    /// </summary>
    public static bool Ask(IApplication app, string title, string label, string text, Func<string, string?> apply)
    {
        bool accepted = false;
        Ask(app, null, title, label, text, apply, result => accepted = result);
        return accepted;
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>OK, or Enter in the field: apply the text, and close only when it is accepted.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        string? error = _apply(_field.Text);
        if (error is null)
        {
            Result = true;
            RequestStop();
        }
        else
        {
            _error.Text = error;
        }

        return true;
    }

    private void Cancel()
    {
        Result = false;
        RequestStop();
    }
}
