using System.Collections.ObjectModel;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The schema problems of the document, one row each. Enter jumps to the highlighted one (the dialog returns its index) and Esc closes. Unlike
/// <see cref="ChoiceDialog"/> it is as wide as the screen, since a row holds a path and a message: each row is cut with an ellipsis to the width
/// the screen allows.
/// </summary>
internal sealed class ProblemsDialog : Dialog<bool>, IScopedDialog
{
    // The rows the dialog takes beyond its items: the two borders.
    private const int ChromeRows = 2;

    // The two border columns.
    private const int ChromeColumns = 2;

    private readonly IApplication _app;
    private readonly ListView _list;
    private int? _chosen;

    private ProblemsDialog(IApplication app, string title, IReadOnlyList<string> items)
    {
        _app = app;
        Title = title;

        // Sized at every layout, to the screen or to the tab's layer when hosted in one (see DialogScope). The rows are cut to the screen's
        // width when the dialog opens.
        Width = Dim.Func(_ => Math.Max(1, SuperView?.Viewport.Width ?? _app.Screen.Width));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(items.Count + ChromeRows, SuperView?.Viewport.Height ?? _app.Screen.Height)));

        int width = Math.Max(1, app.Screen.Width - ChromeColumns);
        _list = new ListView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Source = new ListWrapper<string>(new ObservableCollection<string>(items.Select(item => TextWidth.Truncate(item, width))));
        _list.SelectedItem = 0;
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Choose();
        };
        Add(_list);
        _list.SetFocus();
        TabRing.Attach(this);
    }

    /// <summary>
    /// Shows the list in the scope of <paramref name="from"/> (its tab) and calls <paramref name="done"/> with the index of the item Enter picked,
    /// or null when Esc closed it. Without a usable scope it runs application-modally first.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="from">The view that opens the list, such as the window. May be <c>null</c>.</param>
    /// <param name="title">The title.</param>
    /// <param name="items">The rows, in order. Must not be empty.</param>
    /// <param name="done">Receives the index chosen, or null when cancelled.</param>
    /// <exception cref="ArgumentException"><paramref name="items"/> is empty.</exception>
    public static void Ask(IApplication app, View? from, string title, IReadOnlyList<string> items, Action<int?> done)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(done);
        if (items.Count == 0)
        {
            throw new ArgumentException("At least one problem is needed.", nameof(items));
        }

        DialogScope.Show(app, from, new ProblemsDialog(app, title, items), dialog => done(dialog._chosen));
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
        if (_list.SelectedItem is not int index)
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
}
