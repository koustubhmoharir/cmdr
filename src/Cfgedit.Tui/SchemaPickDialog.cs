using System.Collections.ObjectModel;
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
internal sealed class SchemaPickDialog : Dialog<bool>
{
    // The rows the dialog takes beyond its items: the two borders, and the row Terminal.Gui keeps for the button area even with no buttons.
    private const int ChromeRows = 3;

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

        // Sized from the screen at every layout: as wide as the screen, and as tall as the rows, up to the screen.
        Width = Dim.Func(_ => Math.Max(1, _app.Screen.Width));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(_rows.Count + ChromeRows + FilterRows, _app.Screen.Height)));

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
    }

    /// <summary>The filter field, for the tests.</summary>
    internal TextField Filter => _filter;

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>The rows as they are shown now (after the filter), for the tests.</summary>
    internal IReadOnlyList<string> VisibleTexts => _visible.Select(index => _rows[index].Text).ToList();

    /// <summary>
    /// Shows the rows and returns the row Enter picked, or null when Esc closed the dialog.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title.</param>
    /// <param name="rows">The rows, in order. Must not be empty.</param>
    /// <param name="initial">The index of the row the list starts on (the current pick).</param>
    /// <exception cref="ArgumentException"><paramref name="rows"/> is empty.</exception>
    public static PickRow? Ask(IApplication app, string title, IReadOnlyList<PickRow> rows, int initial)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            throw new ArgumentException("At least one row is needed.", nameof(rows));
        }

        using var dialog = new SchemaPickDialog(app, title, rows, Math.Clamp(initial, 0, rows.Count - 1));
        app.Run(dialog);
        return dialog._chosen;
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
        _app.RequestStop(this);
    }

    private void Cancel()
    {
        _chosen = null;
        Result = false;
        _app.RequestStop(this);
    }

    /// <summary>The filter line: a text field that reports each change of its text.</summary>
    private sealed class FilterField : TextField
    {
        public event EventHandler? Changed;

        protected override void OnTextChanged()
        {
            base.OnTextChanged();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
