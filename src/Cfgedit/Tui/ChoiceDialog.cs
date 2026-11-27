using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// A list of choices. Enter picks the highlighted item and Esc cancels, so the dialog has no buttons: its rows are the items and the two
/// borders and one more row, which lets all seven JSON types show at 40 by 12. The list starts on the given item.
/// </summary>
internal sealed class ChoiceDialog : Dialog<bool>
{
    /// <summary>The width limit: the dialog is no wider than this, and no wider than the screen.</summary>
    internal const int MaxWidth = 40;

    /// <summary>The text of a separator row: a line the width of the dialog. The row is never chosen.</summary>
    internal static readonly string SeparatorLine = new('─', MaxWidth - 2);

    // The rows the dialog takes beyond its items: the two borders, and the row Terminal.Gui keeps for the button area even with no buttons.
    private const int ChromeRows = 3;

    private readonly IApplication _app;
    private readonly ListView _list;
    private readonly int? _separator;
    private int? _chosen;

    private ChoiceDialog(IApplication app, string title, IReadOnlyList<string> items, int initial, int? separator)
    {
        _app = app;
        Title = title;
        _separator = separator;

        // Sized from the screen at every layout.
        Width = Dim.Func(_ => Math.Max(1, Math.Min(MaxWidth, _app.Screen.Width)));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(items.Count + ChromeRows, _app.Screen.Height)));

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
    }

    /// <summary>The list, for the tests.</summary>
    internal ListView List => _list;

    /// <summary>
    /// Shows the dialog and returns the index of the chosen item, or null when it was cancelled. A separator row is never chosen, and the arrow
    /// keys step over it.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title.</param>
    /// <param name="items">The choices, in order. Must not be empty. The text of the separator row is not shown.</param>
    /// <param name="initial">The index the list starts on. Must not be the separator.</param>
    /// <param name="separator">The index of a separator row drawn as a line, or null for none.</param>
    /// <exception cref="ArgumentException"><paramref name="items"/> is empty, or the separator index is outside it.</exception>
    public static int? Ask(IApplication app, string title, IReadOnlyList<string> items, int initial, int? separator = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentException("At least one choice is needed.", nameof(items));
        }

        if (separator is int at && (at < 0 || at >= items.Count))
        {
            throw new ArgumentException("The separator is outside the choices.", nameof(separator));
        }

        using var dialog = new ChoiceDialog(app, title, items, initial, separator);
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
        if (_list.SelectedItem is not int index || index == _separator)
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
