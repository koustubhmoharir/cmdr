using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// The multi-line editor of a value: a text area over the screen, with Cancel and OK. Enter inserts the file's line break (the layout's newline),
/// Ctrl+Enter and Ctrl+S commit (both are offered, since some terminals send Ctrl+Enter as Enter), OK commits, and Esc cancels. A commit runs the
/// apply function: when it returns an error, the error is shown above the buttons and the dialog stays open with the text as typed.
/// </summary>
internal sealed class ValueEditorDialog : Dialog<bool>
{
    /// <summary>Ctrl+S: commits, as Ctrl+Enter does.</summary>
    internal static readonly Key CommitKey = Key.S.WithCtrl;

    private readonly IApplication _app;
    private readonly EditorArea _area;
    private readonly Label _error;
    private readonly Func<string, string?> _apply;

    private ValueEditorDialog(IApplication app, string title, string text, string newline, Func<string, string?> apply)
    {
        _app = app;
        _apply = apply;
        Title = title;

        // Sized from the screen at every layout, so the dialog follows the terminal when it is resized. The frame and the buttons take five rows.
        Width = Dim.Func(_ => Math.Max(1, _app.Screen.Width - 2));
        Height = Dim.Func(_ => Math.Max(1, _app.Screen.Height));

        _area = new EditorArea(Commit, Cancel)
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            TabInserts = false,
            LineBreak = newline,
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

        // Terminal.Gui makes the last button added the default; OK is the one a commit means.
        ok.IsDefault = true;
        cancel.IsDefault = false;
    }

    /// <summary>The error shown above the buttons, or empty when there is none. For the tests.</summary>
    internal string ErrorText => _error.Text;

    /// <summary>The text area, for the tests.</summary>
    internal TextArea Area => _area;

    /// <summary>
    /// Shows the editor and returns when it closes. Returns true when the text was applied, and false when it was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title, such as the column's name.</param>
    /// <param name="text">The text the area starts with.</param>
    /// <param name="newline">The file's line break, which Enter inserts.</param>
    /// <param name="apply">Applies the committed text. Returns the error to show, or null when the text was applied.</param>
    public static bool Ask(IApplication app, string title, string text, string newline, Func<string, string?> apply)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apply);
        using var dialog = new ValueEditorDialog(app, title, text, newline, apply);
        app.Run(dialog);
        return dialog.Result == true;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        if (key == Key.Enter.WithCtrl || key == CommitKey)
        {
            Commit();
            return true;
        }

        return base.OnKeyDown(key);
    }

    private void Commit()
    {
        string? error = _apply(_area.Text);
        if (error is null)
        {
            Result = true;
            _app.RequestStop(this);
            return;
        }

        _error.Text = error;
    }

    private void Cancel()
    {
        Result = false;
        _app.RequestStop(this);
    }

    /// <summary>
    /// The text area, which takes the keys that commit or cancel before its own editing does (Ctrl+Enter, Ctrl+S and Esc), so that the dialog's
    /// commit runs whichever of the two the terminal sends.
    /// </summary>
    private sealed class EditorArea(Action commit, Action cancel) : TextArea
    {
        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            if (key == Key.Enter.WithCtrl || key == CommitKey)
            {
                commit();
                return true;
            }

            if (key == Key.Esc)
            {
                cancel();
                return true;
            }

            return base.OnKeyDown(key);
        }
    }
}
