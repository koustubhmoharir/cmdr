using Terminal.Gui.App;
using Terminal.Gui.Views;
using Point = System.Drawing.Point;

namespace Shared.Tui;

/// <summary>
/// A popup menu at a screen position, shown over the window: at most one is open. It is registered with the application's popovers, which
/// take the keys while it is open. Choosing an entry runs its action and hides the menu; Esc hides it.
/// </summary>
public sealed class PopupMenu : IDisposable
{
    // The menu that is open, or null. The application it was registered with is kept, so that it is removed from the same one.
    private PopoverMenu? _menu;
    private IApplication? _app;

    /// <summary>True while a menu is shown.</summary>
    public bool IsOpen => _menu is { Visible: true };

    /// <summary>
    /// Shows a menu at a screen position, in place of the one that is open. The menu is registered with the application's popovers, which take
    /// the keys while it is open.
    /// </summary>
    /// <param name="app">The application the menu is shown in; null when the view has none yet, and the menu is then not registered.</param>
    /// <param name="items">The entries.</param>
    /// <param name="screen">The position of the menu's top-left corner, on the screen. The menu is moved to fit on the screen.</param>
    public void Show(IApplication? app, IReadOnlyList<MenuItem> items, Point screen)
    {
        Close();
        _app = app;
        _menu = new PopoverMenu(items);
        _app?.Popovers?.Register(_menu);
        _menu.MakeVisible(screen);
    }

    /// <summary>Hides the menu, if one is open, and removes it from the application's popovers.</summary>
    public void Close()
    {
        if (_menu is { } menu)
        {
            menu.Visible = false;
            _app?.Popovers?.DeRegister(menu);
            menu.Dispose();
            _menu = null;
        }
    }

    /// <summary>Closes the menu, as <see cref="Close"/> does.</summary>
    public void Dispose() => Close();
}
