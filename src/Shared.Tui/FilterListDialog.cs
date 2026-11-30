using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>A row of a filter list: the index of the item it stands for in the caller's list, and the label the list shows.</summary>
/// <param name="Item">The index of the item in the caller's item list.</param>
/// <param name="Label">The row's text.</param>
public sealed record FilterRow(int Item, string Label);

/// <summary>
/// A filter field over a list: the field has the focus, and typing recomputes the rows the list shows. Up, Down, PgUp, PgDn, Home and End move the
/// list's selection while the field has the focus. Enter or a double-click chooses the selected row, and Esc cancels. The result is the chosen row's
/// item index, or null when the dialog was cancelled.
/// </summary>
/// <remarks>
/// <para>
/// <b>Rows.</b> The rows come from a function of the filter text and the list's viewport width (see <see cref="FilterRow"/>). The function is
/// called at the start, when the filter text changes, and when the list's width changes. A change of width keeps the selected item selected if it is
/// still a row; a change of filter selects the first row. With no rows nothing is selected.
/// </para>
/// <para>
/// <b>Size.</b> The height is sized to the item count, so that filtering does not resize the dialog; the width is the smaller of the limit and the
/// screen.
/// </para>
/// </remarks>
public abstract class FilterListDialog : Dialog<int?>
{
    // The rows the dialog takes beyond its items: the filter field, the two borders, and the row Terminal.Gui keeps for the button area.
    private const int ChromeRows = 4;

    private readonly IApplication _app;
    private readonly Func<string, int, IReadOnlyList<FilterRow>> _rowsFor;
    private readonly TextField _filter;
    private readonly ListView _list;
    private IReadOnlyList<FilterRow> _rows = [];

    // The filter the rows were made for, and the viewport width they were made for (-1 before any rows).
    private string _rowsFilter = string.Empty;
    private int _rowsWidth = -1;

    // Set once the dialog has chosen or cancelled: a key that arrives while it is stopping does not change the result.
    private bool _closing;

    /// <summary>Creates the dialog. It is not shown until it is run.</summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title of the dialog.</param>
    /// <param name="maxWidth">The width limit: the dialog is no wider than this, and no wider than the screen.</param>
    /// <param name="itemCount">The number of items. The dialog is tall enough for all of them, so that a filter does not resize it.</param>
    /// <param name="initialRow">The row selected at the start, with an empty filter.</param>
    /// <param name="rowsFor">Makes the rows for a filter text and a list viewport width. Called with the filter and the width as they are.</param>
    /// <exception cref="ArgumentNullException">A reference argument is <c>null</c>.</exception>
    protected FilterListDialog(
        IApplication app,
        string title,
        int maxWidth,
        int itemCount,
        int initialRow,
        Func<string, int, IReadOnlyList<FilterRow>> rowsFor)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(rowsFor);

        _app = app;
        _rowsFor = rowsFor;
        Title = title;

        // Sized from the screen at every layout, and tall enough for every item, so that a filter does not resize it.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(maxWidth, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(itemCount + ChromeRows, _app.Screen.Height)));

        _filter = new FilterField(OnFieldKey) { X = 0, Y = 0, Width = Dim.Fill() };
        _list = new ListView { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };

        ShowRows(string.Empty, initialRow, null);
        _filter.ValueChanged += (_, _) => ShowRows(_filter.Text, 0, null);

        // The rows depend on the width, which is known only once the list is laid out. A change of it recomputes them, keeping the selection.
        _list.ViewportChanged += (_, _) =>
        {
            if (_list.Viewport.Width != _rowsWidth)
            {
                ShowRows(_rowsFilter, null, SelectedItem());
            }
        };

        Add(_filter, _list);
        _filter.SetFocus();
    }

    /// <summary>The filter field, for the tests.</summary>
    internal TextField Filter => _filter;

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>The rows the list shows, for the tests.</summary>
    internal IReadOnlyList<FilterRow> Rows => _rows;

    /// <summary>Cancels the dialog: its result is null. Nothing happens once it has chosen or cancelled.</summary>
    protected void Cancel()
    {
        if (_closing)
        {
            return;
        }

        Result = null;
        Stop();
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

    // Shows the rows of a filter and selects a row: the row at rowIndex when it is given, else the row whose item is the given one, else the
    // first row. Nothing is selected when the filter leaves no row.
    private void ShowRows(string filter, int? rowIndex, int? item)
    {
        _rowsFilter = filter;
        _rows = _rowsFor(filter, _list.Viewport.Width);
        _rowsWidth = _list.Viewport.Width;
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(_rows.Select(row => row.Label)));

        int selected = rowIndex ?? RowOf(item) ?? 0;
        _list.SelectedItem = _rows.Count == 0 ? null : Math.Clamp(selected, 0, _rows.Count - 1);
    }

    // The index of the row whose item is the given one, or null when there is none.
    private int? RowOf(int? item)
    {
        for (int index = 0; index < _rows.Count; index++)
        {
            if (_rows[index].Item == item)
            {
                return index;
            }
        }

        return null;
    }

    // The item of the selected row, or null when none is selected.
    private int? SelectedItem()
    {
        if (_list.SelectedItem is int index && index >= 0 && index < _rows.Count)
        {
            return _rows[index].Item;
        }

        return null;
    }

    // The keys the field passes to the list, and Enter and Esc, which the field would otherwise take or leave for the dialog. Returns true for a
    // key it handled.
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

        if (IsListKey(key))
        {
            return _list.NewKeyDownEvent(key);
        }

        return false;
    }

    private static bool IsListKey(Key key) =>
        key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown || key == Key.Home || key == Key.End;

    // Ends the dialog with the selected row's item. Nothing happens when no row is selected.
    private void Choose()
    {
        if (_closing || _list.SelectedItem is not int index || index < 0 || index >= _rows.Count)
        {
            return;
        }

        Result = _rows[index].Item;
        Stop();
    }

    private void Stop()
    {
        _closing = true;
        _app.RequestStop(this);
    }

    // The filter field, which hands the list's keys to the dialog before it takes them itself: a TextField would move its caret on Home and End.
    private sealed class FilterField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
