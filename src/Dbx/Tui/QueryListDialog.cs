using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>What the Open list was asked to do with the entry it chose: open it, rename it, or remove it.</summary>
internal enum QueryListAction
{
    /// <summary>Open the entry: a query in a query tab, or a built-in tab (Enter).</summary>
    Open,

    /// <summary>Rename the saved query (F2).</summary>
    Rename,

    /// <summary>Remove the saved query (Del).</summary>
    Remove,
}

/// <summary>What the Open list returns: the action and the index of the entry in the list's entries.</summary>
/// <param name="Action">The action.</param>
/// <param name="Entry">The index of the entry.</param>
internal sealed record QueryListChoice(QueryListAction Action, int Entry);

/// <summary>
/// The Open list (Ctrl+P): a filter field over the connection's built-in tabs, saved queries and built-in queries (see
/// <see cref="QueryListRows"/>). Up, Down, PgUp, PgDn, Home and End move the selection while the filter has the focus. Enter returns
/// <see cref="QueryListAction.Open"/> for the selected entry; F2 and Del return <see cref="QueryListAction.Rename"/> and
/// <see cref="QueryListAction.Remove"/> for a saved query. On a built-in tab or a built-in query, F2 and Del say that it cannot be renamed or
/// removed, and the list stays open. Esc returns nothing.
/// </summary>
/// <remarks>
/// The keys are taken before the filter field and the list see them, so that Del removes a query and does not delete the filter's text. A
/// rename or a removal closes the list: the window makes the change and shows the list again, at the same entry.
/// </remarks>
internal sealed class QueryListDialog : Dialog<QueryListChoice?>
{
    /// <summary>The hints row of the list.</summary>
    internal const string HintsText = "Enter Open  F2/^R Rename  Del Remove  Esc Close";

    // The width limit in columns, and the rows the dialog takes beyond its entries: the filter, the hints row, and the two borders.
    private const int MaxWidth = 72;
    private const int ChromeRows = 4;

    // The messages of F2 and Del on a built-in query and on a built-in tab.
    private const string BuiltInMessage = "Built-in queries cannot be renamed or removed.";
    private const string BuiltInTabMessage = "Built-in tabs cannot be renamed or removed.";

    private readonly IApplication _app;
    private readonly IReadOnlyList<QueryListEntry> _entries;
    private readonly TextField _filter;
    private readonly QueryListView _list;
    private readonly HintsLine _hints;
    private IReadOnlyList<QueryListRow> _rows = [];
    private int _rowsWidth = -1;
    private bool _closing;

    /// <summary>Creates the list for the entries. It is shown when it is run.</summary>
    /// <param name="app">The running application: the messages it shows run on it.</param>
    /// <param name="entries">The entries of the connection: built-in tabs first, then saved queries, then built-in queries.</param>
    /// <param name="initialEntry">The entry selected at the start, with an empty filter.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public QueryListDialog(IApplication app, IReadOnlyList<QueryListEntry> entries, int initialEntry)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(entries);
        _app = app;
        _entries = entries;
        Title = "Open";

        // Sized from the screen at every layout, and tall enough for every entry, so that a filter does not resize it.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(entries.Count + ChromeRows, app.Screen.Height)));

        _filter = new FilterField(OnFieldKey) { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _list = new QueryListView(HandleKey) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1) };

        // The rows are cut to the width, so a change of width makes them again and keeps the selection.
        _list.ViewportChanged += (_, _) =>
        {
            if (_list.Viewport.Width != _rowsWidth)
            {
                ShowRows(_filter.Text, SelectedEntry());
            }
        };
        _filter.ValueChanged += (_, _) => ShowRows(_filter.Text, null);

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.Show(HintsText, message: false);

        Add(_filter, _list, _hints);
        ShowRows(string.Empty, initialEntry);
        _filter.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The filter field, for the tests.</summary>
    internal TextField FilterBox => _filter;

    /// <summary>The labels of the rows the list shows, for the tests.</summary>
    internal IReadOnlyList<string> RowLabels => _rows.Select(row => row.Label).ToList();

    /// <summary>The entry of the selected row, or null when no row is selected, for the tests.</summary>
    internal int? Selection => SelectedEntry();

    /// <summary>The hints row, for the tests.</summary>
    internal HintsLine HintsRow => _hints;

    /// <summary>
    /// Shows the list and returns the choice, or <c>null</c> when it was closed with Esc.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <param name="entries">The entries of the connection.</param>
    /// <param name="initialEntry">The entry selected at the start.</param>
    public static QueryListChoice? Ask(IApplication app, IReadOnlyList<QueryListEntry> entries, int initialEntry)
    {
        using var dialog = new QueryListDialog(app, entries, initialEntry);
        app.Run(dialog);
        return dialog.Result;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);

    // The keys of the list, whichever of its views has the focus. Returns true for a key the list handles.
    private bool HandleKey(Key key)
    {
        if (_closing)
        {
            return true;
        }

        if (key == Key.Esc)
        {
            Close(null);
        }
        else if (key == Key.Enter)
        {
            Choose(QueryListAction.Open);
        }
        else if (key == Key.F2 || key == Key.R.WithCtrl)
        {
            Choose(QueryListAction.Rename);
        }
        else if (key == Key.Delete)
        {
            Choose(QueryListAction.Remove);
        }
        else
        {
            return false;
        }

        return true;
    }

    // The keys the filter field passes to the list, or handles itself. Returns true for a key it handled.
    private bool OnFieldKey(Key key)
    {
        if (key == Key.Enter || key == Key.Esc || key == Key.F2 || key == Key.R.WithCtrl || key == Key.Delete)
        {
            return HandleKey(key);
        }

        if (IsListKey(key))
        {
            return _list.NewKeyDownEvent(key);
        }

        return false;
    }

    private static bool IsListKey(Key key) =>
        key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown || key == Key.Home || key == Key.End;

    // Ends the list with the action on the selected entry. A built-in tab or query is refused for a rename or a removal, and the list stays open.
    private void Choose(QueryListAction action)
    {
        int? entry = SelectedEntry();
        if (entry is not { } index)
        {
            return;
        }

        if (action != QueryListAction.Open && _entries[index].IsBuiltIn)
        {
            if (_entries[index] is TabEntry)
            {
                Confirm.Choose(_app, "Built-in tab", BuiltInTabMessage, "OK");
            }
            else
            {
                Confirm.Choose(_app, "Built-in query", BuiltInMessage, "OK");
            }

            return;
        }

        Close(new QueryListChoice(action, index));
    }

    // Ends the list with a result; later keys are ignored while it stops.
    private void Close(QueryListChoice? choice)
    {
        _closing = true;
        Result = choice;
        _app.RequestStop(this);
    }

    // Shows the rows of a filter and selects the row of the entry when it is shown, else the first row. Nothing is selected when no row is shown.
    private void ShowRows(string filter, int? entry)
    {
        _rows = QueryListRows.Rows(_entries, filter, _list.Viewport.Width);
        _rowsWidth = _list.Viewport.Width;
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(_rows.Select(row => row.Label)));

        int? row = entry is null ? null : RowOf(entry.Value);
        _list.SelectedItem = _rows.Count == 0 ? null : row ?? 0;
        _list.EnsureSelectedItemVisible();
    }

    // The row index of an entry, or null when the filter does not show it.
    private int? RowOf(int entry)
    {
        for (int index = 0; index < _rows.Count; index++)
        {
            if (_rows[index].Entry == entry)
            {
                return index;
            }
        }

        return null;
    }

    // The entry of the selected row, or null when none is selected.
    private int? SelectedEntry()
    {
        if (_list.SelectedItem is int row && row >= 0 && row < _rows.Count)
        {
            return _rows[row].Entry;
        }

        return null;
    }

    // The filter field, which hands the list's keys and its own Enter, Esc, F2 and Del to the dialog before it takes them.
    private sealed class FilterField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }

    // The list, which hands its keys to the dialog first, so that its Enter, F2, Del and Esc are the dialog's.
    private sealed class QueryListView : ListView
    {
        private readonly Func<Key, bool> _onKey;

        public QueryListView(Func<Key, bool> onKey)
        {
            _onKey = onKey;
        }

        protected override bool OnKeyDown(Key key) => _onKey(key) || base.OnKeyDown(key);
    }
}
