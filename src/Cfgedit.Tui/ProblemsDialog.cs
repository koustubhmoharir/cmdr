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
internal sealed class ProblemsDialog : Dialog<bool>
{
    // The rows the dialog takes beyond its items: the two borders, and the row Terminal.Gui keeps for the button area even with no buttons.
    private const int ChromeRows = 3;

    // The two border columns.
    private const int ChromeColumns = 2;

    private readonly IApplication _app;
    private readonly ListView _list;
    private int? _chosen;

    private ProblemsDialog(IApplication app, string title, IReadOnlyList<string> items)
    {
        _app = app;
        Title = title;

        // Sized from the screen at every layout. The rows are cut to the screen's width when the dialog opens.
        Width = Dim.Func(_ => Math.Max(1, _app.Screen.Width));
        Height = Dim.Func(_ => Math.Max(1, Math.Min(items.Count + ChromeRows, _app.Screen.Height)));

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
    }

    /// <summary>
    /// Shows the list and returns the index of the item Enter picked, or null when Esc closed it.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="title">The title.</param>
    /// <param name="items">The rows, in order. Must not be empty.</param>
    /// <exception cref="ArgumentException"><paramref name="items"/> is empty.</exception>
    public static int? Ask(IApplication app, string title, IReadOnlyList<string> items)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentException("At least one problem is needed.", nameof(items));
        }

        using var dialog = new ProblemsDialog(app, title, items);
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
}
