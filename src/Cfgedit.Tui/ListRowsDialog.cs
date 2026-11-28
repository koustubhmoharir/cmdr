using System.Collections.Specialized;
using System.Collections;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>One row of <see cref="ListRowsDialog"/>: its text, and whether it is drawn dim (a deprecated suggestion).</summary>
/// <param name="Text">The text, as one line. It is cut to the width the row has, with an ellipsis.</param>
/// <param name="Dim">True to draw the row in the dim (faint) style, with the selection colours kept.</param>
internal sealed record ListRow(string Text, bool Dim);

/// <summary>
/// A list of rows, as the property list and the variant list show them. Enter picks the highlighted row (the dialog returns its index) and Esc
/// cancels. The dialog is as wide as the screen and as tall as its rows, up to the screen; the title names the container.
/// </summary>
internal sealed class ListRowsDialog : Dialog<bool>
{
    // The rows the dialog takes beyond its items: the two borders, and the row Terminal.Gui keeps for the button area even with no buttons.
    private const int ChromeRows = 3;

    // The two border columns.
    private const int ChromeColumns = 2;

    private readonly IApplication _app;
    private readonly ListView _list;
    private int? _chosen;

    private ListRowsDialog(IApplication app, string title, IReadOnlyList<ListRow> rows, int initial)
    {
        _app = app;
        Title = title;

        // Sized from the screen at every layout.
        Width = Dim.Func(_ => Math.Max(1, _app.Screen.Width));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(rows.Count + ChromeRows, _app.Screen.Height)));

        _list = new ListView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Source = new RowsSource(rows);
        _list.SelectedItem = Math.Clamp(initial, 0, rows.Count - 1);
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };
        Add(_list);
        _list.SetFocus();
    }

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>
    /// Shows the rows and returns the index of the row Enter picked, or null when Esc closed the dialog.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title, such as the path of the container.</param>
    /// <param name="rows">The rows, in order. Must not be empty.</param>
    /// <param name="initial">The index of the row the list starts on (clamped to the rows). The first row by default.</param>
    /// <exception cref="ArgumentException"><paramref name="rows"/> is empty.</exception>
    public static int? Ask(IApplication app, string title, IReadOnlyList<ListRow> rows, int initial = 0)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            throw new ArgumentException("At least one row is needed.", nameof(rows));
        }

        using var dialog = new ListRowsDialog(app, title, rows, initial);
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

        return base.OnKeyDown(key);
    }

    private void Choose()
    {
        if (_list.SelectedItem is not int index)
        {
            return;
        }

        _chosen = index;
        Result = true;
        _app.RequestStop(this);
    }

    private void Cancel()
    {
        _chosen = null;
        Result = false;
        _app.RequestStop(this);
    }

    /// <summary>
    /// The rows. Each is drawn fitted to the list's width with the list's own colours, and a dim row adds the faint style. The rows never
    /// change, so no change is raised. UI thread only.
    /// </summary>
    private sealed class RowsSource : IListDataSource
    {
        private readonly IReadOnlyList<ListRow> _rows;

        public RowsSource(IReadOnlyList<ListRow> rows)
        {
            _rows = rows;
            MaxItemLength = rows.Count == 0 ? 0 : rows.Max(row => TextWidth.Columns(row.Text));
        }

        public int Count => _rows.Count;

        public int MaxItemLength { get; }

        public bool SuspendCollectionChangedEvent { get; set; }

        // The rows never change, so no change is ever raised. The event is kept for the interface.
        public event NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add { }
            remove { }
        }

        // The list does not mark rows; ListView's marking stays unused.
        public bool IsMarked(int item) => false;

        public void SetMark(int item, bool value)
        {
        }

        public bool RenderMark(ListView listView, int item, int row, bool isMarked, bool markMultiple) => false;

        public IList ToList() => _rows.Select(row => row.Text).ToList();

        public void Render(ListView listView, bool selected, int item, int col, int row, int width, int viewportX)
        {
            if (item < 0 || item >= _rows.Count)
            {
                return;
            }

            // ListView has set the row's colours for its selection; a dim row keeps them and adds the faint style. The entry attribute is
            // restored after the row, as RecentRowsSource does, so the rows below are not drawn in this row's style.
            Attribute entry = listView.GetCurrentAttribute();
            try
            {
                Attribute attr = _rows[item].Dim ? new Attribute(entry.Foreground, entry.Background, TextStyle.Faint) : entry;
                listView.Move(col, row);
                listView.SetAttribute(attr);
                listView.AddStr(TextWidth.Fit(_rows[item].Text, width));
            }
            finally
            {
                listView.SetAttribute(entry);
            }
        }

        public void Dispose()
        {
        }
    }
}
