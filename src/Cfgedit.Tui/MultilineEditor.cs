using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The multi-line editor of a value: a text area over almost the whole screen, with Cancel and OK (OK is the default). Ctrl+Enter
/// and F2 commit as OK does, and Esc cancels. Commit runs the apply function; when it returns an error, the error is shown above the
/// buttons and the dialog stays open with the text as typed. Enter adds a line, as the text area needs.
/// </summary>
internal sealed class MultilineEditor : Dialog<bool>, IScopedDialog
{
    private readonly IApplication _app;
    private readonly TextArea _area;
    private readonly Label _error;
    private readonly Func<string, string?> _apply;

    private MultilineEditor(IApplication app, string title, string text, Func<string, string?> apply)
    {
        _app = app;
        _apply = apply;
        Title = title;

        // Sized at every layout, so the dialog follows the terminal (or its tab, when hosted in one) when it is resized. The height is the
        // whole area: the frame and the button area take five rows, and the text area and the error label take the rest.
        Width = Dim.Func(_ => Math.Max(1, AvailableWidth - 2));
        Height = Dim.Func(_ => Math.Max(1, AvailableHeight));

        _area = new TextArea
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            TabInserts = false,
            LineBreak = "\n",
            Text = text,
        };
        _error = new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1, Text = string.Empty };
        Add(_area, _error);

        var cancel = new Button { Text = "_Cancel" };
        var ok = new Button { Text = "_OK" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        ok.Accepting += (_, e) =>
        {
            e.Handled = true;
            Commit();
        };
        AddButton(cancel);
        AddButton(ok);

        // Terminal.Gui makes the last button added the default; the OK button is the one Enter-style commits mean.
        ok.IsDefault = true;
        cancel.IsDefault = false;
        TabRing.Attach(this);
    }

    /// <summary>The error shown above the buttons, or empty when there is none. For the tests.</summary>
    internal string ErrorText => _error.Text;

    /// <summary>The text area, for the tests.</summary>
    internal TextArea Area => _area;

    // The room the editor has: the tab's layer when it is hosted in one (see DialogScope), else the screen.
    private int AvailableWidth => SuperView?.Viewport.Width ?? _app.Screen.Width;
    private int AvailableHeight => SuperView?.Viewport.Height ?? _app.Screen.Height;

    /// <summary>
    /// Shows the editor in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> when it closes, with true when the
    /// text was committed (or the apply found nothing to change) and false when it was cancelled. Without a usable scope it runs
    /// application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the editor, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title, such as "Edit string $.name".</param>
    /// <param name="text">The text the area starts with.</param>
    /// <param name="apply">Applies the committed text. Returns the error to show, or null when the text was applied.</param>
    /// <param name="done">Receives true when the text was committed, false when cancelled.</param>
    public static void Ask(IApplication app, View? from, string title, string text, Func<string, string?> apply, Action<bool> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(done);
        DialogScope.Show(app, from, new MultilineEditor(app, title, text, apply), dialog => done(dialog.Result == true));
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

        if (key == Key.Enter.WithCtrl || key == Key.F2)
        {
            Commit();
            return true;
        }

        return base.OnKeyDown(key);
    }

    private void Commit()
    {
        string? error = _apply(EditRules.TextOf(_area));
        if (error is null)
        {
            Result = true;
            RequestStop();
            return;
        }

        _error.Text = error;
    }

    private void Cancel()
    {
        Result = false;
        RequestStop();
    }
}
