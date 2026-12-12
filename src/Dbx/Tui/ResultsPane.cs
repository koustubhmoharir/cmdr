using Shared.Tui;
using Shared.Tui.Grid;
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
/// the cursor's text, and the cursor keys move the cursor of the grid or the messages. On a result set Ctrl+Space and Ctrl+A select columns,
/// Alt+F freezes the columns through the cursor's column (or unfreezes them), and Ctrl+F, F3 and Shift+F3 raise the search (see
/// <see cref="FindRequested"/>). Other keys pass on to the window, Esc among them.
/// </summary>
/// <remarks>
/// Tab cycles through the editor, last result set, Messages and Definitions, skipping absent tabs.
/// Shift+Tab moves in reverse. Before any run or definition lookup the placeholder still takes focus.
/// </remarks>
internal sealed class ResultsPane : View, IMenuAnchor
{
    System.Drawing.Rectangle? IMenuAnchor.MenuBounds => _grid.Visible && _grid.Model?.Position is { } position
        ? _grid.VisibleCellBounds(position.Row, position.Column) : null;

    private static readonly Color DimText = new(0x80, 0x80, 0x80);

    private readonly IApplication _app;
    private readonly DataGrid _grid = new();
    private readonly MessagesView _messages = new();
    private QueryResults? _results;
    internal TablesAndViewsView? Definitions { get; private set; }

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

        // The grid's cursor is drawn as the focus only while the pane has it (see DataGrid.Active).
        _grid.Active = HasFocus;
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);
        _grid.Active = newHasFocus;
    }

    /// <summary>Raised when the pane changes the selected sub-tab, with the keys, so that the window shows the new tab.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when Tab, or Shift+Tab from the start of the cycle, leaves the pane for the editor. The window gives the editor the focus.</summary>
    public event Action? EditorRequested;

    /// <summary>Raised when the pane copies text (Ctrl+C), with the text, so that the window copies it to the terminal's clipboard.</summary>
    public event Action<string>? CopyRequested;

    /// <summary>Raised by Ctrl+F on a shown result set: the search opens, with its field focused.</summary>
    public event Action? FindRequested;

    /// <summary>Raised by F3 (false) and Shift+F3 (true) on a shown result set: the next (or previous) match is wanted.</summary>
    public event Action<bool>? FindNextRequested;

    /// <summary>The grid of the pane (its <see cref="DataGrid.Active"/> follows the pane's focus). Tests read it.</summary>
    internal DataGrid Grid => _grid;

    /// <summary>The result set the grid shows, or null when Messages or the placeholder is shown.</summary>
    public ResultSetData? ShownSet => _grid.Model as ResultSetData;

    /// <summary>A counter that changes each time the pane shows results (see <see cref="Show"/>): the search's check that the shown set is unchanged.</summary>
    public long ShownVersion { get; private set; }

    /// <summary>
    /// Sets the cells the grid draws as search matches (see <see cref="DataGrid.SetHighlight"/>). Null draws none. The window's search sets it while
    /// its bar is open.
    /// </summary>
    /// <param name="match">The function that says whether the visible cell at a row and a column matches, or null.</param>
    public void SetHighlights(Func<int, int, bool>? match) => _grid.SetHighlight(match);

    /// <summary>Draws the grid again, after its cursor was moved by the search.</summary>
    public void RedrawGrid() => _grid.Redraw();

    /// <summary>
    /// Enters the first or last available pane from the editor.
    /// </summary>
    /// <param name="backward">True for Shift+Tab.</param>
    public void FocusFromEditor(bool backward)
    {
        if (_results is { HasRun: true } results)
        {
            results.SelectTab(backward ? results.TabCount - 1 : results.LastResultTab < 0 ? results.MessagesTab : results.LastResultTab);
        }

        SetFocus();
        SelectionChanged?.Invoke();
    }

    /// <summary>The results shown, or null.</summary>
    public QueryResults? Results => _results;

    /// <summary>Shows the results of a query tab: the selected sub-tab, or the placeholder when no run has started (or none is shown).</summary>
    /// <param name="results">The results of the shown query tab, or null.</param>
    /// <param name="definitions">The current query’s outline when Definitions is selected.</param>
    public void Show(QueryResults? results, TablesAndViewsView? definitions = null)
    {
        if (Definitions != definitions)
        {
            bool focused = HasFocus;
            if (Definitions is not null) Definitions.Visible = false;
            Definitions = definitions;
            if (definitions is not null) definitions.Visible = true;
            if (focused)
            {
                if (definitions is null) SetFocus();
                else definitions.SetFocus();
            }
        }
        ShownVersion++;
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
        _grid.Visible = set is not null;
        _messages.Visible = hasRun && messages;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        if (_results is { TabCount: > 0 })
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
        if (key == Key.Tab)
        {
            if (_results is { HasRun: true, DefinitionsSelected: false } shown && (!shown.MessagesSelected || shown.HasDefinitions))
            {
                shown.SelectTab(shown.MessagesSelected ? shown.DefinitionsTab : shown.MessagesTab);
                SelectionChanged?.Invoke();
                return true;
            }

            EditorRequested?.Invoke();
            return true;
        }

        if (key == Key.Tab.WithShift)
        {
            if (_results is { HasRun: true } shown && (shown.DefinitionsSelected || (shown.MessagesSelected && shown.LastResultTab >= 0)))
            {
                shown.SelectTab(shown.DefinitionsSelected ? shown.MessagesTab : shown.LastResultTab);
                SelectionChanged?.Invoke();
                return true;
            }

            EditorRequested?.Invoke();
            return true;
        }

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

        if (results.DefinitionsSelected) return base.OnKeyDown(key);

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

        // The result set's own keys: the column selection, and the search, whose bar the window shows and drives (see GridSearchController).
        if (key == Key.Space.WithCtrl)
        {
            _grid.ToggleCursorColumn();
            return true;
        }

        if (key == Key.A.WithCtrl)
        {
            _grid.ToggleAllColumns();
            return true;
        }

        if (key == Key.F.WithAlt)
        {
            _grid.ToggleFreezeAtCursor();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            FindRequested?.Invoke();
            return true;
        }

        if (key == Key.F3 || key == Key.F3.WithShift)
        {
            FindNextRequested?.Invoke(key == Key.F3.WithShift);
            return true;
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
