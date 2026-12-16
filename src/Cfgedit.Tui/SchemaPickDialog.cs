using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The schema picker's list. The first line is a filter: the typed text shows only the rows that contain it (ignoring case), so a long catalog is
/// searched by typing. Enter picks the highlighted row, Esc cancels; Up and Down move through the rows from the filter. The dialog has no buttons,
/// and its size follows the screen at every layout, so no row is hidden under them.
/// </summary>
internal sealed class SchemaPickDialog : Dialog<bool>, IScopedDialog
{
    // The rows the dialog takes beyond its items: the two borders.
    private const int ChromeRows = 2;

    // The filter line above the rows.
    private const int FilterRows = 1;

    private readonly IApplication _app;
    private readonly IReadOnlyList<PickRow> _rows;
    private readonly List<int> _visible = [];
    private readonly FilterField _filter;
    private readonly ListView _list;
    private PickRow? _chosen;

    private SchemaPickDialog(IApplication app, string title, IReadOnlyList<PickRow> rows, int initial)
    {
        _app = app;
        _rows = rows;
        Title = title;

        // Sized at every layout: as wide as the screen (or the tab's layer when hosted in one, see DialogScope), and as tall as the rows, up to
        // that height.
        Width = Dim.Func(_ => Math.Max(1, SuperView?.Viewport.Width ?? _app.Screen.Width));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(_rows.Count + ChromeRows + FilterRows, SuperView?.Viewport.Height ?? _app.Screen.Height)));

        _filter = new FilterField { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _filter.Changed += (_, _) => ApplyFilter();
        _filter.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };

        _list = new ListView { X = 0, Y = FilterRows, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };

        Add(_filter, _list);
        ShowRows(string.Empty, initial);
        _filter.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The filter field, for the tests.</summary>
    internal TextField Filter => _filter;

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>The rows as they are shown now (after the filter), for the tests.</summary>
    internal IReadOnlyList<string> VisibleTexts => _visible.Select(index => _rows[index].Text).ToList();

    /// <summary>
    /// Shows the rows in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the row Enter picked, or null when
    /// Esc closed the dialog. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the picker, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title.</param>
    /// <param name="rows">The rows, in order. Must not be empty.</param>
    /// <param name="initial">The index of the row the list starts on (the current pick).</param>
    /// <param name="done">Receives the row chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentException"><paramref name="rows"/> is empty.</exception>
    public static void Ask(IApplication app, View? from, string title, IReadOnlyList<PickRow> rows, int initial, Action<PickRow?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(done);
        if (rows.Count == 0)
        {
            throw new ArgumentException("At least one row is needed.", nameof(rows));
        }

        DialogScope.Show(app, from, new SchemaPickDialog(app, title, rows, Math.Clamp(initial, 0, rows.Count - 1)), dialog => done(dialog._chosen));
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

        if ((key == Key.CursorDown || key == Key.CursorUp) && !_list.HasFocus)
        {
            _list.SetFocus();
            return _list.NewKeyDownEvent(key);
        }

        return base.OnKeyDown(key);
    }

    // Shows the rows that contain the filter, and selects the one at index (the first when it is not among them).
    private void ShowRows(string filter, int selected)
    {
        _visible.Clear();
        for (int index = 0; index < _rows.Count; index++)
        {
            if (filter.Length == 0 || _rows[index].Text.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                _visible.Add(index);
            }
        }

        int position = _visible.IndexOf(selected);
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(_visible.Select(index => _rows[index].Text)));
        _list.SelectedItem = position < 0 ? 0 : position;
    }

    private void ApplyFilter()
    {
        int selected = _list.SelectedItem is int position && position < _visible.Count ? _visible[position] : -1;
        ShowRows(_filter.Text ?? string.Empty, selected);
    }

    private void Choose()
    {
        if (_list.SelectedItem is not int position || position < 0 || position >= _visible.Count)
        {
            return;
        }

        _chosen = _rows[_visible[position]];
        Result = true;
        RequestStop();
    }

    private void Cancel()
    {
        _chosen = null;
        Result = false;
        RequestStop();
    }
}
