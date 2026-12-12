using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>How the multi-line editor closed: cancelled, applied, or applied and the document to be saved (Ctrl+S).</summary>
internal enum ValueEditorOutcome
{
    /// <summary>Esc or Cancel: nothing was applied.</summary>
    Cancelled,

    /// <summary>OK or Ctrl+Enter: the text was applied.</summary>
    Applied,

    /// <summary>Ctrl+S: the text was applied, and the document is to be saved.</summary>
    Saved,
}

/// <summary>
/// The multi-line editor of a value: a text area over the screen, with Cancel and OK. Enter inserts the file's line break (the layout's newline),
/// Ctrl+Enter commits, Ctrl+S commits and asks for a save (both are offered, since some terminals send Ctrl+Enter as Enter), OK commits, and Esc
/// cancels. A commit runs the apply function: when it returns an error, the error is shown above the buttons and the dialog stays open with the
/// text as typed.
/// </summary>
internal sealed class ValueEditorDialog : Dialog<bool>
{
    /// <summary>Ctrl+S: commits, and then the document is saved (see <see cref="ValueEditorOutcome.Saved"/>).</summary>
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
            Commit(save: false);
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
    /// Shows the editor and returns when it closes: <see cref="ValueEditorOutcome.Applied"/> or <see cref="ValueEditorOutcome.Saved"/> when the text
    /// was applied (Saved for Ctrl+S), and <see cref="ValueEditorOutcome.Cancelled"/> when it was cancelled.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title, such as the column's name.</param>
    /// <param name="text">The text the area starts with.</param>
    /// <param name="newline">The file's line break, which Enter inserts.</param>
    /// <param name="apply">Applies the committed text. Returns the error to show, or null when the text was applied.</param>
    public static ValueEditorOutcome Ask(IApplication app, string title, string text, string newline, Func<string, string?> apply)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(apply);
        using var dialog = new ValueEditorDialog(app, title, text, newline, apply);
        app.Run(dialog);
        if (dialog.Result != true)
        {
            return ValueEditorOutcome.Cancelled;
        }

        return dialog.SaveRequested ? ValueEditorOutcome.Saved : ValueEditorOutcome.Applied;
    }

    // Whether the applied text was committed with Ctrl+S (the document is then saved by the window).
    private bool SaveRequested { get; set; }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        if (key == Key.Enter.WithCtrl)
        {
            Commit(save: false);
            return true;
        }

        if (key == CommitKey)
        {
            Commit(save: true);
            return true;
        }

        return base.OnKeyDown(key);
    }

    // Applies the text. A refused text keeps the dialog open with its error; an applied one closes it, and save asks for a save after it.
    private void Commit(bool save)
    {
        string? error = _apply(_area.Text);
        if (error is null)
        {
            SaveRequested = save;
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
    private sealed class EditorArea(Action<bool> commit, Action cancel) : TextArea
    {
        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            if (key == Key.Enter.WithCtrl)
            {
                commit(false);
                return true;
            }

            if (key == CommitKey)
            {
                commit(true);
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
