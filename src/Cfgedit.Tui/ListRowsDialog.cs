using System.Collections.Specialized;
using System.Collections;
using Cfgedit.Core.Schema;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>
/// One row of <see cref="ListRowsDialog"/>: the short text the list shows, and what the detail pane says about the row.
/// </summary>
/// <param name="Text">The short text of the row, as one line (a name, a title, a value). It is cut to the width the list has, with an ellipsis.</param>
/// <param name="Dim">True to draw the row in the dim (faint) style, with the selection colours kept. A deprecated name is dim.</param>
/// <param name="Help">The help of the row. The pane shows it (see <see cref="HelpContent.Pane"/>). Preferred over <paramref name="Description"/>.</param>
/// <param name="Description">A description for the pane, when there is no help. Its white space is collapsed and it is wrapped to the pane.</param>
/// <param name="Extra">True for a row that is always shown, whatever the filter (such as <c>Other key…</c>), and that has no detail.</param>
internal sealed record ListRow(string Text, bool Dim, SchemaHelp? Help = null, string? Description = null, bool Extra = false);

/// <summary>
/// A list of rows with a filter line on top and, when the rows have help or descriptions, a pane that describes the highlighted row. Typing
/// filters the list to the rows whose text contains what is typed (ignoring case), and the extra rows stay. Up, Down, Page Up, Page Down, Home
/// and End move in the list from the filter line. Enter picks the highlighted row (the dialog returns its index in the rows given) and Esc
/// cancels. The dialog is sized by <see cref="ListRowsLayout"/>, so it never hides a row under its border or button row.
/// </summary>
internal sealed class ListRowsDialog : Dialog<bool>, IScopedDialog
{
    // The text the filter line shows while it is empty. It is dim.
    private const string FilterHint = "Type to filter";

    private readonly IApplication _app;
    private readonly string _title;
    private readonly IReadOnlyList<ListRow> _rows;
    private readonly bool _hasDetail;

    // The indices into the rows that the list shows now, in its order: the matching rows, then the extra rows.
    private readonly List<int> _visible = [];
    private readonly FilterField _filter;
    private readonly HintView _hint;
    private readonly ListView _list;
    private readonly DetailView _detail;
    private readonly RuleView _rule;
    private ListRowsLayout? _layout;
    private int _layoutWidth;
    private int _layoutHeight;
    private int? _chosen;

    private ListRowsDialog(IApplication app, string title, IReadOnlyList<ListRow> rows, int initial)
    {
        _app = app;
        _title = title;
        _rows = rows;
        _hasDetail = ListRowsLayout.HasDetail(rows);
        Title = title;

        // Sized and placed from the screen at every layout.
        X = Pos.Center();
        Y = Pos.Center();
        Width = Dim.Func(_ => Current().DialogWidth);
        Height = Dim.Func(_ => Current().DialogHeight);

        _filter = new FilterField { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _filter.Changed += (_, _) => ApplyFilter();
        _filter.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };

        _hint = new HintView { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Hint = FilterHint };

        _list = new ListView
        {
            X = 0,
            Y = ListRowsLayout.FilterRows,
            Width = Dim.Func(_ => Current().List.Width),
            Height = Dim.Func(_ => Current().List.Height),
        };
        _list.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };
        _list.ValueChanged += (_, _) => ShowDetail();

        // The filter line is a text field, which takes these keys for its caret. The list moves for them instead, and the filter keeps the focus.
        // The list gets the key before it is marked handled: a handled key is not processed.
        _filter.KeyDown += (_, key) =>
        {
            if (key is { } listKey && IsListKey(listKey))
            {
                _list.NewKeyDownEvent(listKey);
                listKey.Handled = true;
            }
        };

        _detail = new DetailView
        {
            X = Pos.Func(_ => Current().Pane.X),
            Y = Pos.Func(_ => Current().Pane.Y),
            Width = Dim.Func(_ => Current().Pane.Width),
            Height = Dim.Func(_ => Current().Pane.Height),
        };

        _rule = new RuleView
        {
            X = Pos.Func(_ => Current().Separator.X),
            Y = Pos.Func(_ => Current().Separator.Y),
            Width = Dim.Func(_ => Current().Separator.Width),
            Height = Dim.Func(_ => Current().Separator.Height),
        };

        Add(_filter, _hint, _list, _detail, _rule);
        ShowRows(string.Empty, Math.Clamp(initial, 0, rows.Count - 1));
        _filter.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>The short texts of the rows the list shows now, in order (after the filter), for the tests.</summary>
    internal IReadOnlyList<string> VisibleTexts => _visible.Select(index => _rows[index].Text).ToList();

    /// <summary>
    /// Shows the rows in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the index, in the rows given, of the
    /// row Enter picked, or null when Esc closed the dialog. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title, such as the path of the container.</param>
    /// <param name="rows">The rows, in order. Must not be empty.</param>
    /// <param name="initial">The index of the row the list starts on (clamped to the rows).</param>
    /// <param name="done">Receives the index chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentException"><paramref name="rows"/> is empty.</exception>
    public static void Ask(IApplication app, View? from, string title, IReadOnlyList<ListRow> rows, int initial, Action<int?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(done);
        if (rows.Count == 0)
        {
            throw new ArgumentException("At least one row is needed.", nameof(rows));
        }

        DialogScope.Show(app, from, new ListRowsDialog(app, title, rows, initial), dialog => done(dialog._chosen));
    }

    /// <summary>
    /// The application-modal form, for the callers that run without a tab (the tests): it runs the dialog with <c>app.Run</c> and returns the
    /// index chosen, or null when Esc closed it. The first row starts selected by default.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="rows"/> is empty.</exception>
    public static int? Ask(IApplication app, string title, IReadOnlyList<ListRow> rows, int initial = 0)
    {
        int? chosen = null;
        Ask(app, null, title, rows, initial, picked => chosen = picked);
        return chosen;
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

        return base.OnKeyDown(key);
    }

    // The layout at the room the dialog has: the tab's layer when hosted in one (see DialogScope), else the screen. It is computed once per
    // size: the parts ask for it at every layout.
    private ListRowsLayout Current()
    {
        int width = Math.Max(1, SuperView?.Viewport.Width ?? _app.Screen.Width);
        int height = Math.Max(1, SuperView?.Viewport.Height ?? _app.Screen.Height);
        if (_layout is null || width != _layoutWidth || height != _layoutHeight)
        {
            _layout = ListRowsLayout.Compute(width, height, _rows, _hasDetail, _title);
            _layoutWidth = width;
            _layoutHeight = height;
        }

        return _layout;
    }

    // The keys the list takes from the filter line.
    private static bool IsListKey(Key key) =>
        key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown || key == Key.Home || key == Key.End;

    // The original index of the highlighted row, or null when the list shows none.
    private int? Selected() => _list.SelectedItem is int position && position >= 0 && position < _visible.Count ? _visible[position] : null;

    // Shows the rows that the filter keeps, and selects the row at the original index selected (the first shown row when it is not among them).
    private void ShowRows(string filter, int selected)
    {
        _visible.Clear();
        for (int index = 0; index < _rows.Count; index++)
        {
            if (!_rows[index].Extra && (filter.Length == 0 || _rows[index].Text.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                _visible.Add(index);
            }
        }

        for (int index = 0; index < _rows.Count; index++)
        {
            if (_rows[index].Extra)
            {
                _visible.Add(index);
            }
        }

        int position = _visible.IndexOf(selected);
        _list.Source = new RowsSource(_visible.Select(index => _rows[index]).ToList());
        _list.SelectedItem = _visible.Count == 0 ? null : position < 0 ? 0 : position;
        _hint.Visible = filter.Length == 0;
        ShowDetail();
    }

    private void ApplyFilter()
    {
        int selected = Selected() ?? -1;
        ShowRows(_filter.Text ?? string.Empty, selected);
    }

    // The pane describes the highlighted row, or shows nothing when there is none.
    private void ShowDetail()
    {
        _detail.Row = Selected() is { } index ? _rows[index] : null;
    }

    private void Choose()
    {
        if (Selected() is not { } index)
        {
            return;
        }

        _chosen = index;
        Result = true;
        RequestStop();
    }

    private void Cancel()
    {
        _chosen = null;
        Result = false;
        RequestStop();
    }

    /// <summary>
    /// The rows the list shows. Each is drawn fitted to the list's width with the list's own colours, and a dim row adds the faint style. The
    /// rows never change, so no change is raised. UI thread only.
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

    /// <summary>
    /// The detail pane: the lines <see cref="ListRowsLayout.DetailLines"/> gives for the row, fitted to the pane's size and drawn over
    /// the whole pane, so no text of an earlier row stays.
    /// </summary>
    private sealed class DetailView : View
    {
        private ListRow? _row;

        /// <summary>The row the pane describes, or null for an empty pane. Setting it redraws the pane.</summary>
        public ListRow? Row
        {
            get => _row;
            set
            {
                _row = value;
                SetNeedsDraw();
            }
        }

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            int width = Viewport.Width;
            IReadOnlyList<string> lines = ListRowsLayout.DetailLines(_row, width, Viewport.Height);
            SetAttribute(GetAttributeForRole(VisualRole.Normal));
            for (int row = 0; row < Viewport.Height; row++)
            {
                Move(0, row);
                AddStr(row < lines.Count ? TextWidth.Fit(lines[row], width) : new string(' ', width));
            }

            return true;
        }
    }

    /// <summary>
    /// The rule between the list and the pane: a vertical line when it is one column wide (side by side), else a horizontal line.
    /// </summary>
    private sealed class RuleView : View
    {
        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            if (Viewport.Width <= 1)
            {
                for (int row = 0; row < Viewport.Height; row++)
                {
                    Move(0, row);
                    AddStr("│");
                }
            }
            else
            {
                Move(0, 0);
                AddStr(new string('─', Viewport.Width));
            }

            return true;
        }
    }

    /// <summary>
    /// The hint of the filter line: the text of <see cref="ListRowsDialog"/>'s filter when it is empty, drawn dim over the field. It takes no focus
    /// and no keys.
    /// </summary>
    private sealed class HintView : View
    {
        /// <summary>The text drawn, cut to the width.</summary>
        public string Hint { get; init; } = string.Empty;

        /// <inheritdoc/>
        protected override bool OnDrawingContent(DrawContext? context)
        {
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            SetAttribute(new Attribute(normal.Foreground, normal.Background, TextStyle.Faint));
            Move(0, 0);
            AddStr(TextWidth.Fit(Hint, Viewport.Width));
            return true;
        }
    }
}
