using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The results pane: the grid or the messages of the selected sub-tab of the shown query tab, and before its first run the text
/// <c>No results yet.</c>. The pane takes the focus, so F6 reaches it, and it handles the keys while it has the focus: the sub-tabs
/// (Alt+Left and Alt+Right, previous and next, wrapping), Enter opens the value viewer on the cursor's cell or message line, Ctrl+C copies
/// the cursor's text, and the cursor keys move the cursor of the grid or the messages. Other keys pass on to the window.
/// </summary>
internal sealed class ResultsPane : View
{
    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    private readonly IApplication _app;
    private readonly ResultGrid _grid = new();
    private readonly MessagesView _messages = new();
    private QueryResults? _results;

    /// <summary>Creates the pane, showing <c>No results yet.</c> until a run starts.</summary>
    /// <param name="app">The running application: the value viewer runs on it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is <c>null</c>.</exception>
    public ResultsPane(IApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        CanFocus = true;

        _grid.X = 0;
        _grid.Y = 0;
        _grid.Width = Dim.Fill();
        _grid.Height = Dim.Fill();
        _messages.X = 0;
        _messages.Y = 0;
        _messages.Width = Dim.Fill();
        _messages.Height = Dim.Fill();
        _grid.Clicked += () => SetFocus();
        _messages.Clicked += () => SetFocus();
        Add(_grid, _messages);
        _grid.Visible = false;
        _messages.Visible = false;
    }

    /// <summary>Raised when the pane changes the selected sub-tab, with the keys, so that the window shows the new tab.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when the pane copies text (Ctrl+C), with the text, so that the window copies it to the terminal's clipboard.</summary>
    public event Action<string>? CopyRequested;

    /// <summary>The results shown, or null.</summary>
    public QueryResults? Results => _results;

    /// <summary>Shows the results of a query tab: the selected sub-tab, or the placeholder when no run has started (or none is shown).</summary>
    /// <param name="results">The results of the shown query tab, or null.</param>
    public void Show(QueryResults? results)
    {
        _results = results;
        bool hasRun = results is { HasRun: true };
        bool messages = results is { MessagesSelected: true };
        ResultSetData? set = null;
        if (results is { HasRun: true } shown && !shown.MessagesSelected && shown.SelectedTab >= 0 && shown.SelectedTab < shown.ResultSets.Count)
        {
            set = shown.ResultSets[shown.SelectedTab];
        }

        _grid.Show(set);
        _messages.Show(messages ? results : null);
        _grid.Visible = hasRun && !messages;
        _messages.Visible = hasRun && messages;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        if (_results is { HasRun: true })
        {
            return true;
        }

        int width = Viewport.Width;
        int height = Viewport.Height;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        for (int y = 0; y < height; y++)
        {
            Move(0, y);
            SetAttribute(normal);
            AddStr(new string(' ', width));
        }

        Move(0, 0);
        SetAttribute(new Attribute(DimText, normal.Background));
        AddStr(TextWidth.Truncate("No results yet.", width));
        return true;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (_results is not { HasRun: true } results)
        {
            return base.OnKeyDown(key);
        }

        if (key == Key.CursorLeft.WithAlt)
        {
            results.SelectPreviousTab();
            SelectionChanged?.Invoke();
            return true;
        }

        if (key == Key.CursorRight.WithAlt)
        {
            results.SelectNextTab();
            SelectionChanged?.Invoke();
            return true;
        }

        if (results.MessagesSelected)
        {
            if (key == Key.Enter && _messages.Current is { } message)
            {
                ShowValue("Message", MessagesView.FullText(message));
                return true;
            }

            if (key == Key.C.WithCtrl && _messages.Current is { } copied)
            {
                CopyRequested?.Invoke(MessagesView.FullText(copied));
                return true;
            }

            return _messages.HandleKey(key) || base.OnKeyDown(key);
        }

        if (key == Key.Enter && _grid.CurrentValue() is { } value)
        {
            ShowValue(value.Title, value.Text);
            return true;
        }

        if (key == Key.C.WithCtrl && _grid.CurrentValue() is { } cell)
        {
            CopyRequested?.Invoke(cell.Text);
            return true;
        }

        return _grid.HandleKey(key) || base.OnKeyDown(key);
    }

    // Shows the value viewer with the text, modal, and returns when it closes.
    private void ShowValue(string title, string text)
    {
        using var dialog = new ValueDialog(_app, title, text, copied => CopyRequested?.Invoke(copied));
        _app.Run(dialog);
    }
}
