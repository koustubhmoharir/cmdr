using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>A row of a filter list: the index of the item it stands for in the caller's list, and the label the list shows.</summary>
/// <param name="Item">The index of the item in the caller's item list.</param>
/// <param name="Label">The row's text.</param>
public sealed record FilterRow(int Item, string Label)
{
    /// <summary>Optional label preview. Its colours survive focus and selection.</summary>
    public (Terminal.Gui.Drawing.Color Text, Terminal.Gui.Drawing.Color Background)? Preview { get; init; }

    public bool IsContext { get; init; }

    /// <summary>Whether the row is a section's heading: drawn dim, and never selected (its item is -1).</summary>
    public bool IsHeading { get; init; }
    public Color? Foreground { get; init; }
    public string LineNumber { get; init; } = "";

    // The visible shortcut is a suffix of Label, including when the list was narrowed.
    internal string Shortcut { get; init; } = string.Empty;
}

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
/// screen. The frame, the filter field and the padding are those of <see cref="FilterDialogBase{TResult}"/>.
/// </para>
/// </remarks>
public abstract class FilterListDialog : FilterDialogBase<int?>
{
    private readonly Func<string, int, IReadOnlyList<FilterRow>> _rowsFor;
    private readonly ListView _list;
    private IReadOnlyList<FilterRow> _rows = [];

    // The filter the rows were made for, and the viewport width they were made for (-1 before any rows).
    private string _rowsFilter = string.Empty;
    private int _rowsWidth = -1;

    private readonly int _itemCount;
    private readonly bool _grouped;

    /// <summary>Creates the dialog. It is not shown until it is run.</summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title of the dialog.</param>
    /// <param name="maxWidth">The width limit: the dialog is no wider than this, and no wider than the screen.</param>
    /// <param name="itemCount">The number of items. The dialog is tall enough for all of them, so that a filter does not resize it.</param>
    /// <param name="initialRow">The row selected at the start, with an empty filter.</param>
    /// <param name="rowsFor">Makes the rows for a filter text and a label width, which is the list's viewport width less the padding.</param>
    /// <param name="singleClickAccepts">Whether a single mouse click accepts a row.</param>
    /// <param name="grouped">Whether rows with negative item indices are non-selectable separators.</param>
    /// <exception cref="ArgumentNullException">A reference argument is <c>null</c>.</exception>
    protected FilterListDialog(
        IApplication app,
        string title,
        int maxWidth,
        int itemCount,
        int initialRow,
        Func<string, int, IReadOnlyList<FilterRow>> rowsFor,
        bool singleClickAccepts = false,
        bool grouped = false)
        : base(app, title, maxWidth)
    {
        ArgumentNullException.ThrowIfNull(rowsFor);

        _itemCount = itemCount;
        _grouped = grouped;
        _rowsFor = rowsFor;

        if (MenuAnchor.Focused(app) is { } location) AnchorTo(location);
        _list = new PaletteList(this, grouped) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(), MousePositionTracking = true };
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };
        if (singleClickAccepts)
        {
            _list.Activated += (_, e) =>
            {
                if (e.Value?.Binding is MouseBinding { MouseEvent: { } mouse }
                    && mouse.Flags == MouseFlags.LeftButtonClicked
                    && mouse.Position is { } position
                    && _list.Viewport.Y + position.Y == _list.SelectedItem)
                {
                    Choose();
                }
            };
        }

        ShowRows(string.Empty, initialRow, null);
        Filter.ValueChanged += (_, _) => ShowRows(Filter.Text, null, null);

        // The rows depend on the width, which is known only once the list is laid out. A change of it recomputes them, keeping the selection.
        _list.ViewportChanged += (_, _) =>
        {
            if (_list.Viewport.Width != _rowsWidth)
            {
                ShowRows(_rowsFilter, null, SelectedItem());
            }
        };

        Add(_list);
        Filter.SetFocus();
    }

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>The rows the list shows, for the tests.</summary>
    internal IReadOnlyList<FilterRow> Rows => _rows;

    /// <summary>The height of the list: one row for each item, and the filter's row.</summary>
    /// <param name="available">The height available. Not used: the height is the item count, and the base limits it.</param>
    protected override int DesiredHeight(int available) => _itemCount + 1 + GetAdornmentsThickness().Vertical;

    /// <summary>Rebuilds rows after asynchronous label changes, preserving filter and selection.</summary>
    protected void RefreshLabels() => ShowRows(_rowsFilter, null, SelectedItem());

    // Shows the rows of a filter and selects a row: the row at rowIndex when it is given, else the row whose item is the given one, else the
    // first row. Nothing is selected when the filter leaves no row.
    private void ShowRows(string filter, int? rowIndex, int? item)
    {
        _rowsFilter = filter;
        _rows = _rowsFor(filter, Math.Max(0, _list.Viewport.Width - SidePadding));
        _rowsWidth = _list.Viewport.Width;
        _list.Source = new FilterSource(_rows);

        int selected = rowIndex ?? RowOf(item) ?? 0;
        if (item is null && rowIndex is null)
            while (selected + 1 < _rows.Count && _rows[selected].IsContext) selected++;
        selected = Math.Clamp(selected, 0, Math.Max(0, _rows.Count - 1));
        while (_grouped && selected + 1 < _rows.Count && _rows[selected].Item < 0) selected++;
        _list.SelectedItem = _rows.Count == 0 ? null : selected;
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

    // The keys the field passes to the list, and Enter, which the field would otherwise take for itself. Returns true for a key it handled.
    /// <inheritdoc/>
    protected override bool OnFilterKey(Key key)
    {
        if (key == Key.Enter)
        {
            Choose();
            return true;
        }

        if (IsListKey(key))
        {
            return _grouped ? MoveGrouped(key) : _list.NewKeyDownEvent(key);
        }

        return false;
    }

    private static bool IsListKey(Key key) =>
        key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown || key == Key.Home || key == Key.End;

    // Ends the dialog with the selected row's item. Nothing happens when no row is selected.
    private void Choose()
    {
        if (_list.SelectedItem is not int index || index < 0 || index >= _rows.Count || _rows[index].Item < 0)
        {
            return;
        }

        Finish(_rows[index].Item);
    }

    private bool MoveGrouped(Key key)
    {
        if (_rows.Count == 0) return true;
        int current = _list.SelectedItem ?? 0;
        int direction = key == Key.CursorUp || key == Key.PageUp || key == Key.End ? -1 : 1;
        int target = key == Key.Home ? 0 : key == Key.End ? _rows.Count - 1 :
            Math.Clamp(current + direction * (key == Key.PageUp || key == Key.PageDown ? Math.Max(1, _list.Viewport.Height) : 1), 0, _rows.Count - 1);
        int start = target;
        while (target >= 0 && target < _rows.Count && _rows[target].Item < 0) target += direction;
        if (target < 0 || target >= _rows.Count)
        {
            // Past the first or the last command, at a heading: the nearest command the other way.
            target = start;
            while (target >= 0 && target < _rows.Count && _rows[target].Item < 0) target -= direction;
        }

        if (target < 0 || target >= _rows.Count) return true;
        _list.SelectedItem = target;

        // The heading above the first command is shown with it.
        if (_rows.Take(target).All(row => row.Item < 0)) _list.Viewport = _list.Viewport with { Y = 0 };
        return true;
    }

    // The row as the list draws it: a blank column on each side of the label, or a separator continued to both borders.
    private static string Padded(FilterRow row) => row.Item < 0 && !row.IsHeading ? $"─{row.Label}─" : $" {row.Label} ";

    private sealed class FilterSource(IReadOnlyList<FilterRow> rows)
        : ListWrapper<string>(new ObservableCollection<string>(rows.Select(Padded))), IListDataSource
    {
        void IListDataSource.Render(ListView list, bool selected, int item, int col, int line, int width, int viewportX)
        {
            FilterRow row = rows[item];
            if (row.IsHeading)
            {
                var before = list.GetCurrentAttribute();
                list.Move(col, line);
                list.SetAttribute(before with { Foreground = PickerColors.Directory, Style = TextStyle.Faint });
                string text = TextWidth.Truncate($" {row.Label}", width);
                list.AddStr(text + new string(' ', Math.Max(0, width - TextWidth.Columns(text))));
                list.SetAttribute(before);
                return;
            }

            if (row.Item < 0 || viewportX != 0 || width <= SidePadding)
            {
                base.Render(list, selected, item, col, line, width, viewportX);
                return;
            }

            if (row.Preview is { } preview)
            {
                var saved = list.GetCurrentAttribute();
                list.Move(col, line);
                list.AddStr(selected ? "▶" : " ");
                list.SetAttribute(new Terminal.Gui.Drawing.Attribute(preview.Text, preview.Background));
                list.AddStr(TextWidth.Truncate(row.Label, width - SidePadding));
                list.SetAttribute(saved);
                list.AddStr(selected ? "◀" : " ");
                return;
            }

            if (row.LineNumber.Length > 0)
            {
                var style = list.GetCurrentAttribute();
                list.Move(col, line);
                if (!selected && row.Foreground is { } color) list.SetAttribute(style with { Foreground = color });
                list.AddStr(" " + row.Label[..^row.LineNumber.Length]);
                list.SetAttribute(selected ? style : style with { Foreground = PickerColors.Directory });
                list.AddStr(row.LineNumber + " ");
                list.SetAttribute(style);
                return;
            }

            // A row with a colour of its own keeps the selection's colours while it is selected.
            if (row.Foreground is { } faint && !selected)
            {
                var plain = list.GetCurrentAttribute();
                list.SetAttribute(plain with { Foreground = faint });
                base.Render(list, selected, item, col, line, width - 1, viewportX);
                list.AddStr(" ");
                list.SetAttribute(plain);
                return;
            }

            if (row.Shortcut.Length == 0 || TextWidth.Columns(row.Label) != width - SidePadding)
            {
                // The last column stays blank, also when the label is longer than the row.
                base.Render(list, selected, item, col, line, width - 1, viewportX);
                list.AddStr(" ");
                return;
            }

            var normal = list.GetCurrentAttribute();
            var accent = ColorContrast.Pick(new Color(0x8D, 0xDE, 0xEE), new Color(0x00, 0x48, 0x64), normal.Background);
            list.Move(col, line);
            list.AddStr(" " + row.Label[..^row.Shortcut.Length]);
            list.SetAttribute(normal with { Foreground = accent });
            list.AddStr(row.Shortcut);
            list.SetAttribute(normal);
            list.AddStr(" ");
        }
    }

    private sealed class PaletteList(FilterListDialog owner, bool grouped) : ListView
    {
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Position is not { } position) return base.OnMouseEvent(mouse);
            int row = Viewport.Y + position.Y;
            if (mouse.Flags == MouseFlags.PositionReport)
            {
                if (position.X >= 0 && position.X < Viewport.Width && position.Y >= 0 && position.Y < Viewport.Height
                    && row >= 0 && row < owner._rows.Count && owner._rows[row].Item >= 0)
                {
                    SelectedItem = row;
                }
                return true;
            }
            if (grouped && row >= 0 && row < owner._rows.Count && owner._rows[row].Item < 0) return true;
            return base.OnMouseEvent(mouse);
        }

        protected override bool OnKeyDown(Key key) =>
            grouped && IsListKey(key) ? owner.MoveGrouped(key) : base.OnKeyDown(key);

    }
}
