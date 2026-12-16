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
/// screen.
/// </para>
/// <para>
/// <b>Padding.</b> A blank column separates the text of the filter, the close mark and the rows from each side border (see <see cref="SidePadding"/>).
/// The list itself is as wide as the dialog, so the selection and the separators reach both borders.
/// </para>
/// </remarks>
public abstract class FilterListDialog : Dialog<int?>, IScopedDialog
{
    /// <summary>The blank columns between the text and the side borders, one on each side.</summary>
    internal const int SidePadding = 2;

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
    /// <summary>Outer width limit, including the dialog border.</summary>
    protected int WidthLimit { get; init; }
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
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(rowsFor);

        _app = app;
        WidthLimit = maxWidth;
        _itemCount = itemCount;
        _grouped = grouped;
        _rowsFor = rowsFor;
        Title = title;

        // Sized from the screen at every layout, and tall enough for every item, so that a filter does not resize it.
        Width = Dim.Func(_ => MenuWidth);
        Height = Dim.Func(_ => MenuHeight);

        if (MenuAnchor.Focused(app) is { } location) AnchorTo(location);
        _filter = new FilterField(OnFieldKey) { X = 1, Y = 0, Width = Dim.Fill(SidePadding) };
        _list = new PaletteList(this, grouped) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(), MousePositionTracking = true };
        Add(new CloseView(Cancel) { X = Pos.AnchorEnd(SidePadding), Y = 0, Width = 1, Height = 1, Text = "X" });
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
        TabRing.Attach(this);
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
        _rows = _rowsFor(filter, Math.Max(0, _list.Viewport.Width - SidePadding));
        _rowsWidth = _list.Viewport.Width;
        _list.Source = new FilterSource(_rows);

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
            return _grouped ? MoveGrouped(key) : _list.NewKeyDownEvent(key);
        }

        return false;
    }

    private static bool IsListKey(Key key) =>
        key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown || key == Key.Home || key == Key.End;

    // Ends the dialog with the selected row's item. Nothing happens when no row is selected.
    private void Choose()
    {
        if (_closing || _list.SelectedItem is not int index || index < 0 || index >= _rows.Count || _rows[index].Item < 0)
        {
            return;
        }

        Result = _rows[index].Item;
        Stop();
    }

    private void Stop()
    {
        _closing = true;
        RequestStop();
    }

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    // Limited to the screen when run, and to the layer of its tab when hosted (see DialogScope).
    private int MenuWidth => Math.Clamp(WidthLimit, 1, Math.Max(1, SuperView?.Viewport.Width ?? _app.Screen.Width));
    // The filter occupies one row above the list.
    private int MenuHeight => Math.Clamp(_itemCount + 1 + GetAdornmentsThickness().Vertical, 1, Math.Max(1, SuperView?.Viewport.Height ?? _app.Screen.Height));

    /// <summary>
    /// Positions the dialog relative to an anchor in screen coordinates. Run, the dialog is placed on the screen; hosted in a tab (see
    /// <see cref="DialogScope"/>), it is placed inside its layer, whose origin is not the screen's.
    /// </summary>
    public void AnchorTo(System.Drawing.Rectangle anchor)
    {
        X = Pos.Func(_ => Placed(anchor).X);
        Y = Pos.Func(_ => Placed(anchor).Y);
    }

    // The position in the superview's viewport: the anchor is moved into the layer's coordinates and the dialog kept inside it when hosted.
    private System.Drawing.Point Placed(System.Drawing.Rectangle anchor)
    {
        if (SuperView is not { } parent)
        {
            return MenuAnchor.Place(anchor, _app.Screen.Width, _app.Screen.Height, MenuWidth, MenuHeight);
        }

        System.Drawing.Point origin = parent.ViewportToScreen(System.Drawing.Point.Empty);
        var local = new System.Drawing.Rectangle(anchor.X - origin.X, anchor.Y - origin.Y, anchor.Width, anchor.Height);
        return MenuAnchor.Place(local, parent.Viewport.Width, parent.Viewport.Height, MenuWidth, MenuHeight);
    }

    private bool MoveGrouped(Key key)
    {
        if (_rows.Count == 0) return true;
        int current = _list.SelectedItem ?? 0;
        int direction = key == Key.CursorUp || key == Key.PageUp || key == Key.End ? -1 : 1;
        int target = key == Key.Home ? 0 : key == Key.End ? _rows.Count - 1 :
            Math.Clamp(current + direction * (key == Key.PageUp || key == Key.PageDown ? Math.Max(1, _list.Viewport.Height) : 1), 0, _rows.Count - 1);
        while (target >= 0 && target < _rows.Count && _rows[target].Item < 0) target += direction;
        if (target >= 0 && target < _rows.Count) _list.SelectedItem = target;
        return true;
    }

    // The row as the list draws it: a blank column on each side of the label, or a separator continued to both borders.
    private static string Padded(FilterRow row) => row.Item < 0 ? $"─{row.Label}─" : $" {row.Label} ";

    private sealed class FilterSource(IReadOnlyList<FilterRow> rows)
        : ListWrapper<string>(new ObservableCollection<string>(rows.Select(Padded))), IListDataSource
    {
        void IListDataSource.Render(ListView list, bool selected, int item, int col, int line, int width, int viewportX)
        {
            FilterRow row = rows[item];
            if (row.Item < 0 || viewportX != 0 || width <= SidePadding)
            {
                base.Render(list, selected, item, col, line, width, viewportX);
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

    private sealed class CloseView(Action close) : View
    {
        protected override bool OnMouseEvent(Mouse mouse)
        {
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) close();
            return true;
        }
    }

    // The filter field, which hands the list's keys to the dialog before it takes them itself: a TextField would move its caret on Home and End.
    private sealed class FilterField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }
}
