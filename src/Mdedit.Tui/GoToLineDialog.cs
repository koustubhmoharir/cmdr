using System.Globalization;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Mdedit.Tui;

/// <summary>
/// The go-to-line dialog: one field, with the focus, that holds the line number to go to. It is prefilled with the current line, selected,
/// so that typing replaces it. A label above the field shows the range of lines. Enter goes to the line typed, and Esc cancels.
/// </summary>
/// <remarks>
/// <para>
/// <b>The result.</b> The dialog has no buttons, so its result is the line number chosen, or null when it was cancelled. Surrounding spaces are
/// trimmed. A whole number is clamped to the range of lines: 0 is line 1, and a number past the last line is the last line. Anything else
/// (an empty field, or a text that is not a whole number) keeps the dialog open and shows <see cref="NotANumber"/> on the row below the field;
/// the error clears when the text changes.
/// </para>
/// </remarks>
internal sealed class GoToLineDialog : Dialog<int?>, IScopedDialog
{
    /// <summary>The message on the row below the field when the text is not a whole number.</summary>
    internal const string NotANumber = "Type a line number";

    // The columns the dialog takes beyond its text: the two borders and the padding at each side of the text.
    private const int ChromeColumns = 4;

    // The rows of text: the label, the field and the error.
    private const int Rows = 3;

    // The rows the dialog takes beyond its rows of text: the two borders.
    private const int ChromeRows = 2;

    private readonly IApplication _app;
    private readonly int _lineCount;
    private readonly Label _label;
    private readonly TextField _field;
    private readonly Label _error;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    private GoToLineDialog(IApplication app, int currentLine, int lineCount)
    {
        _app = app;
        _lineCount = lineCount;
        Title = "Go to line";

        string range = $"Line (1–{lineCount}):";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(Math.Max(range.Length, NotANumber.Length) + ChromeColumns, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(Rows + ChromeRows, _app.Screen.Height)));

        _label = new Label { Text = range, X = 0, Y = 0, Width = Dim.Fill() };
        _field = new GoToLineField(OnFieldKey) { X = 0, Y = 1, Width = Dim.Fill(), Text = currentLine.ToString(CultureInfo.InvariantCulture) };
        _error = new Label { Text = string.Empty, X = 0, Y = 2, Width = Dim.Fill() };

        _field.SelectAll();
        _field.ValueChanged += (_, _) => _error.Text = string.Empty;

        Add(_label, _field, _error);
        _field.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The field that holds the line number, for the tests.</summary>
    internal TextField Field => _field;

    /// <summary>The label above the field that shows the range of lines, for the tests.</summary>
    internal Label Label => _label;

    /// <summary>The row below the field: empty, or <see cref="NotANumber"/> after an Enter that did not go anywhere, for the tests.</summary>
    internal Label Error => _error;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab), and calls <paramref name="done"/> with the line number chosen
    /// (clamped to the range of lines), or null when it was cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="currentLine">The line the field is prefilled with: the caret's line, 1-based.</param>
    /// <param name="lineCount">The number of lines of the document, at least 1.</param>
    /// <param name="done">Receives the line chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> or <paramref name="done"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="lineCount"/> is less than 1.</exception>
    public static void Ask(IApplication app, View? from, int currentLine, int lineCount, Action<int?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(done);
        ArgumentOutOfRangeException.ThrowIfLessThan(lineCount, 1);

        DialogScope.Show(app, from, new GoToLineDialog(app, currentLine, lineCount), dialog => done(dialog.Result));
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

    // Ends the dialog with the line typed. Text that is not a whole number keeps the dialog open, with the error.
    private void Choose()
    {
        if (_closing)
        {
            return;
        }

        string text = _field.Text.Trim();
        if (text.Length == 0 || !text.All(char.IsAsciiDigit))
        {
            _error.Text = NotANumber;
            return;
        }

        // A number too large for a long is past the end of any document, so it is the last line.
        long number = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long parsed) ? parsed : long.MaxValue;
        Result = (int)Math.Clamp(number, 1, _lineCount);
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
    private sealed class GoToLineField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
