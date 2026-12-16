using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// The go-to dialog (Ctrl+G): one field, with the focus, that holds the row to go to, prefilled with the cursor's row and selected, so that typing
/// replaces it. A label above the field gives the range of rows. Enter goes to the cell typed and Esc cancels. Modelled on mdedit's go-to-line dialog.
/// </summary>
/// <remarks>
/// The text is read by <see cref="CsvGoTo.Parse"/>. Text it cannot read (or a row not read yet) keeps the dialog open, and its message shows on the
/// row below the field; the message clears when the text changes. The dialog has no buttons, so its result is the cell chosen, or null when it was
/// cancelled.
/// </remarks>
internal sealed class GoToDialog : Dialog<GoToTarget?>, IScopedDialog
{
    // The columns the dialog takes beyond its text: the two borders and the padding at each side of the text.
    private const int ChromeColumns = 4;

    // The rows of text: the label, the field and the error; and the rows the dialog takes beyond them: the two borders.
    private const int Rows = 3;
    private const int ChromeRows = 2;

    private readonly IApplication _app;
    private readonly Func<string, (GoToTarget? Target, string? Error)> _parse;
    private readonly Label _label;
    private readonly TextField _field;
    private readonly Label _error;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    private GoToDialog(IApplication app, string label, string prefill, Func<string, (GoToTarget? Target, string? Error)> parse)
    {
        _app = app;
        _parse = parse;
        Title = "Go to";

        Width = Dim.Func(_ => Math.Max(1, Math.Min(Math.Max(label.Length, CsvGoTo.Hint.Length) + ChromeColumns, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(Rows + ChromeRows, _app.Screen.Height)));

        _label = new Label { Text = label, X = 0, Y = 0, Width = Dim.Fill() };
        _field = new GoToField(OnFieldKey) { X = 0, Y = 1, Width = Dim.Fill(), Text = prefill };
        _error = new Label { Text = string.Empty, X = 0, Y = 2, Width = Dim.Fill() };

        _field.SelectAll();
        _field.ValueChanged += (_, _) => _error.Text = string.Empty;

        Add(_label, _field, _error);
        _field.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The field that holds the text, for the tests.</summary>
    internal TextField Field => _field;

    /// <summary>The label above the field, for the tests.</summary>
    internal Label Label => _label;

    /// <summary>The row below the field: empty, or the message of the last Enter that did not go anywhere, for the tests.</summary>
    internal Label Error => _error;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab), and calls <paramref name="done"/> with the cell chosen, or null when
    /// it was cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="currentRow">The cursor's row, 1-based: the field is prefilled with it.</param>
    /// <param name="label">The label above the field, such as <c>Row (1–1,204):</c>.</param>
    /// <param name="parse">Reads the text; returns the cell, or the message when it is not one.</param>
    /// <param name="done">Receives the cell chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static void Ask(IApplication app, View? from, long currentRow, string label, Func<string, (GoToTarget? Target, string? Error)> parse, Action<GoToTarget?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(done);

        DialogScope.Show(app, from, new GoToDialog(app, label, currentRow.ToString(System.Globalization.CultureInfo.InvariantCulture), parse), dialog => done(dialog.Result));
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

    // The keys the field passes to the dialog: Enter and Esc, which the field would otherwise take or leave for the dialog.
    private bool OnFieldKey(Key key)
    {
        if (key == Key.Enter)
        {
            Choose();
            return true;
        }

        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        return false;
    }

    // Ends the dialog with the cell typed. Text that is not a cell keeps the dialog open, with its message.
    private void Choose()
    {
        if (_closing)
        {
            return;
        }

        (GoToTarget? target, string? error) = _parse(_field.Text.Trim());
        if (target is not { } chosen)
        {
            _error.Text = error ?? CsvGoTo.Hint;
            return;
        }

        Result = chosen;
        Stop();
    }

    private void Cancel()
    {
        if (_closing)
        {
            return;
        }

        Result = null;
        Stop();
    }

    private void Stop()
    {
        _closing = true;
        RequestStop();
    }

    // The field, which hands Enter and Esc to the dialog before it takes them itself.
    private sealed class GoToField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
