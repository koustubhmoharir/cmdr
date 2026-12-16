using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Csvedit.Tui;

/// <summary>
/// The Replace dialog (Ctrl+R): the Find text, the Replace with text, the three options of the search bar (case, whole word, regex; Alt+C, Alt+W
/// and Alt+R toggle them), a read-only line that says what is in scope, and the buttons Replace all (the default) and Cancel. ↑ and ↓ in the Find
/// field step through the search bar's history.
/// </summary>
/// <remarks>
/// <para>
/// <b>Result.</b> Replace all, or Enter in a field, returns the query and the replacement; Cancel and Esc return null. An empty Find, or a pattern that
/// does not compile, keeps the dialog open with its message under the fields.
/// </para>
/// <para>
/// <b>Rows.</b> The rows are the two fields with their captions, the options, the scope and the message; the buttons take the bottom of the dialog,
/// and the rows the dialog takes beyond its content (<c>ChromeRows</c>) keep the content clear of them.
/// </para>
/// </remarks>
internal sealed class ReplaceDialog : Dialog<(SearchQuery Query, string Replacement)?>, IScopedDialog
{
    /// <summary>The message of Replace all with an empty Find.</summary>
    internal const string EmptyFind = "Type the text to find.";

    // The widest the dialog is, and the rows of its content: the two captions and fields, the options, the scope and the message.
    private const int MaxWidth = 72;
    private const int ContentRows = 7;

    // The rows the dialog takes beyond its content: the two borders and the button area (the buttons and the blank row above them that Terminal.Gui keeps).
    private const int ChromeRows = 4;

    // The column where the second and third option start.
    private const int WordX = 15;
    private const int RegexX = 36;

    private readonly IApplication _app;
    private readonly SearchHistory _history;
    private readonly TextField _find;
    private readonly TextField _replacement;
    private readonly CheckBox _case;
    private readonly CheckBox _word;
    private readonly CheckBox _regex;
    private readonly Label _scope;
    private readonly ErrorLine _error;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    // Whether the text of the Find field is being set by a step of the history (which does not end the navigation).
    private bool _fromHistory;

    private ReplaceDialog(IApplication app, SearchQuery initial, string scope, SearchHistory history)
    {
        _app = app;
        _history = history;
        Title = "Replace";
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(ContentRows + ChromeRows, _app.Screen.Height)));

        _find = new DialogField(OnFindKey) { X = 0, Y = 1, Width = Dim.Fill(), Text = initial.Text };
        _find.TextChanged += (_, _) =>
        {
            // Any change of the text other than a history step ends a navigation, as in the search bar.
            if (!_fromHistory)
            {
                _history.Reset();
            }
        };
        _replacement = new DialogField(OnFieldKey) { X = 0, Y = 3, Width = Dim.Fill(), Text = string.Empty };
        _case = new CheckBox { X = 0, Y = 4, Text = "Case (Alt+C)", Value = StateOf(initial.CaseSensitive), AssignHotKeys = false };
        _word = new CheckBox { X = WordX, Y = 4, Text = "Whole word (Alt+W)", Value = StateOf(initial.WholeWord), AssignHotKeys = false };
        _regex = new CheckBox { X = RegexX, Y = 4, Text = "Regex (Alt+R)", Value = StateOf(initial.Regex), AssignHotKeys = false };
        _scope = new Label { X = 0, Y = 5, Width = Dim.Fill(), Text = scope };
        _error = new ErrorLine(string.Empty) { X = 0, Y = 6, Width = Dim.Fill(), Height = 1 };

        Add(
            new Label { X = 0, Y = 0, Text = "Find" },
            _find,
            new Label { X = 0, Y = 2, Text = "Replace with" },
            _replacement,
            _case,
            _word,
            _regex,
            _scope,
            _error);

        // The keys of the dialog go to its fields and buttons as they are, with no letter as a hotkey: a letter typed in a field reaches the field.
        AssignHotKeys = false;

        // Buttons in the order Replace all, Cancel. Terminal.Gui makes the last button the default, so Replace all is made the default after the other.
        var replaceAll = new Button { Text = "Replace all" };
        var cancel = new Button { Text = "Cancel" };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            Cancel();
        };
        AddButton(replaceAll);
        AddButton(cancel);
        replaceAll.IsDefault = true;
        cancel.IsDefault = false;

        _find.SetFocus();
        _find.SelectAll();
        TabRing.Attach(this);
    }

    /// <summary>The Find field, for the tests.</summary>
    internal TextField Find => _find;

    /// <summary>The Replace with field, for the tests.</summary>
    internal TextField Replacement => _replacement;

    /// <summary>The case option, for the tests.</summary>
    internal CheckBox CaseBox => _case;

    /// <summary>The whole word option, for the tests.</summary>
    internal CheckBox WordBox => _word;

    /// <summary>The regex option, for the tests.</summary>
    internal CheckBox RegexBox => _regex;

    /// <summary>The scope line, for the tests.</summary>
    internal string ScopeText => _scope.Text ?? string.Empty;

    /// <summary>The message under the fields, empty when there is none, for the tests.</summary>
    internal string Message => _error.Message;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab), and calls <paramref name="done"/> with the query and the replacement,
    /// or null when it was cancelled. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="initial">The text and the options the dialog starts with (the search bar's).</param>
    /// <param name="scope">The read-only line of what is in scope, such as <c>In all columns</c>.</param>
    /// <param name="history">The terms the Find field steps through with ↑ and ↓ (the search bar's history).</param>
    /// <param name="done">Receives the query and the replacement, or null when cancelled.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static void Ask(IApplication app, View? from, SearchQuery initial, string scope, SearchHistory history, Action<(SearchQuery Query, string Replacement)?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(done);

        DialogScope.Show(app, from, new ReplaceDialog(app, initial, scope, history), dialog => done(dialog.Result));
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <summary>Esc cancels, as Cancel does; Alt+C, Alt+W and Alt+R toggle the options.</summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => HandleOptionOrCancel(key) || base.OnKeyDown(key);

    /// <summary>Replace all, or Enter where the dialog takes it: the query is checked, and the dialog closes only when it is valid.</summary>
    protected override bool OnAccepting(CommandEventArgs args)
    {
        args.Handled = true;
        Accept();
        return true;
    }

    // The keys of the Find field: ↑ and ↓ step through the history, and the other keys are the fields' (see OnFieldKey).
    private bool OnFindKey(Key key)
    {
        if (key == Key.CursorUp)
        {
            ShowHistoryText(_history.Older(_find.Text ?? string.Empty));
            return true;
        }

        if (key == Key.CursorDown)
        {
            ShowHistoryText(_history.Newer());
            return true;
        }

        return OnFieldKey(key);
    }

    // Shows a term of the history in the Find field, with the caret at its end. A null term (none that way) leaves the text as it is.
    private void ShowHistoryText(string? text)
    {
        if (text is null)
        {
            return;
        }

        _fromHistory = true;
        try
        {
            _find.Text = text;
            _find.InsertionPoint = GraphemeHelper.GetGraphemeCount(text);
        }
        finally
        {
            _fromHistory = false;
        }
    }

    // The keys the fields pass to the dialog before they take them: Enter (Replace all), Esc and the option keys.
    private bool OnFieldKey(Key key)
    {
        if (key == Key.Enter)
        {
            Accept();
            return true;
        }

        return HandleOptionOrCancel(key);
    }

    // Esc cancels, and the option keys toggle their checkbox. Returns true when the key is handled here.
    private bool HandleOptionOrCancel(Key key)
    {
        if (key == Key.Esc)
        {
            Cancel();
            return true;
        }

        if (key == Key.C.WithAlt)
        {
            Toggle(_case);
            return true;
        }

        if (key == Key.W.WithAlt)
        {
            Toggle(_word);
            return true;
        }

        if (key == Key.R.WithAlt)
        {
            Toggle(_regex);
            return true;
        }

        return false;
    }

    // Checks the query: an empty Find, or a pattern that does not compile, keeps the dialog open with its message. Otherwise the dialog stops
    // with the query and the replacement.
    private void Accept()
    {
        if (_closing)
        {
            return;
        }

        SearchQuery query = Query;
        if (query.Text.Length == 0)
        {
            _error.Message = EmptyFind;
            return;
        }

        SearchPattern.Create(query, out string? error);
        if (error is not null)
        {
            _error.Message = error;
            return;
        }

        _error.Message = string.Empty;
        Result = (query, _replacement.Text ?? string.Empty);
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

    // The query the fields and the options make now.
    private SearchQuery Query => new(_find.Text ?? string.Empty, _case.Value == CheckState.Checked, _word.Value == CheckState.Checked, _regex.Value == CheckState.Checked);

    private static CheckState StateOf(bool on) => on ? CheckState.Checked : CheckState.UnChecked;

    private static void Toggle(CheckBox box) => box.Value = box.Value == CheckState.Checked ? CheckState.UnChecked : CheckState.Checked;

    // A text field that hands the keys of the dialog to it before it takes them itself: Enter, Esc and the option keys.
    private sealed class DialogField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }

    // The message under the fields, in the error colour when it is an error (the same drawing as the Layout dialog's message line).
    private sealed class ErrorLine : View
    {
        private string _message;

        public ErrorLine(string message)
        {
            _message = message;
            CanFocus = false;
        }

        /// <summary>The text shown; a change redraws the line.</summary>
        public string Message
        {
            get => _message;
            set
            {
                if (_message == value)
                {
                    return;
                }

                _message = value;
                SetNeedsDraw();
            }
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            SetAttribute(new Attribute(StatusColors.Error, normal.Background));
            Move(0, 0);
            AddStr(TextWidth.Fit(Message, Math.Max(0, Viewport.Width)));
            return true;
        }
    }
}
