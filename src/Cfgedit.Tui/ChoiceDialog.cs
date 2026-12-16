using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// A list of choices. Enter picks the highlighted item and Esc cancels, so the dialog has no buttons: its rows are the items and the two
/// borders, so every item shows. The list starts on the given item.
/// </summary>
internal sealed class ChoiceDialog : Dialog<bool>, IScopedDialog
{
    /// <summary>The width limit: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 40;

    /// <summary>The text of a separator row: a line the width of the dialog. The row is never chosen.</summary>
    internal static readonly string SeparatorLine = new('─', MaxWidth - 2);

    // The rows the dialog takes beyond its items: the two borders.
    private const int ChromeRows = 2;

    private readonly IApplication _app;
    private readonly ListView _list;
    private readonly int? _separator;
    private int? _chosen;

    private ChoiceDialog(IApplication app, string title, IReadOnlyList<string> items, int initial, int? separator)
    {
        _app = app;
        Title = title;
        _separator = separator;

        // Sized at every layout: to the screen, or to the tab's layer when hosted in one (see DialogScope).
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, SuperView?.Viewport.Width ?? _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(items.Count + ChromeRows, SuperView?.Viewport.Height ?? _app.Screen.Height)));

        var rows = new List<string>(items);
        if (separator is int at)
        {
            rows[at] = SeparatorLine;
        }

        _list = new SeparatedList(separator) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(rows));
        _list.SelectedItem = Math.Clamp(initial, 0, items.Count - 1);
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };
        Add(_list);
        _list.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>
    /// Shows the dialog in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the index of the chosen item, or
    /// null when it was cancelled. A separator row is never chosen, and the arrow keys step over it. Without a usable scope it runs
    /// application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the dialog, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title.</param>
    /// <param name="items">The choices, in order. Must not be empty. The text of the separator row is not shown.</param>
    /// <param name="initial">The index the list starts on. Must not be the separator.</param>
    /// <param name="separator">The index of a separator row drawn as a line, or null for none.</param>
    /// <param name="done">Receives the index chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentException"><paramref name="items"/> is empty, or the separator index is outside it.</exception>
    public static void Ask(IApplication app, View? from, string title, IReadOnlyList<string> items, int initial, int? separator, Action<int?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(done);
        if (items.Count == 0)
        {
            throw new ArgumentException("At least one choice is needed.", nameof(items));
        }

        if (separator is int at && (at < 0 || at >= items.Count))
        {
            throw new ArgumentException("The separator is outside the choices.", nameof(separator));
        }

        DialogScope.Show(app, from, new ChoiceDialog(app, title, items, initial, separator), dialog => done(dialog._chosen));
    }

    /// <summary>
    /// The application-modal form, for the new-file flow that runs before the file's tab exists: it runs the dialog with <c>app.Run</c> and
    /// returns the index chosen, or null when cancelled.
    /// </summary>
    public static int? Ask(IApplication app, string title, IReadOnlyList<string> items, int initial, int? separator = null)
    {
        int? chosen = null;
        Ask(app, null, title, items, initial, separator, picked => chosen = picked);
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

    private void Choose()
    {
        if (_list.SelectedItem is not int index || index == _separator)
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
    /// The list. The separator row is never selected, by any means: a change to it is refused, so a click, Home, End, PageUp or PageDown
    /// leaves the selection where it was. The arrow keys step over the separator to the next row, and at either end the highlight stays.
    /// </summary>
    private sealed class SeparatedList : ListView
    {
        private readonly int? _separator;

        public SeparatedList(int? separator)
        {
            _separator = separator;
        }

        /// <inheritdoc/>
        protected override bool OnValueChanging(ValueChangingEventArgs<int?> args)
        {
            // True cancels the change: the selection stays on the row it was on.
            return _separator is int at && args.NewValue == at;
        }

        /// <inheritdoc/>
        protected override bool OnKeyDown(Key key)
        {
            if (_separator is int at && (key == Key.CursorUp || key == Key.CursorDown) && SelectedItem is int current)
            {
                int step = key == Key.CursorUp ? -1 : 1;
                int target = current + step;
                if (target == at)
                {
                    target += step;
                }

                if (target >= 0 && target < (Source?.Count ?? 0))
                {
                    SelectedItem = target;
                }

                return true;
            }

            return base.OnKeyDown(key);
        }
    }
}
