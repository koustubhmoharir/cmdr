namespace Termex;

/// <summary>The find row of the active pane. The pane shows it and closes it; the browser's keys and menus call it.</summary>
internal sealed partial class BrowserView
{
    // Ctrl+F shows the find row of the active pane, or takes the focus back to it when it is shown.
    private void ShowFind() => _active.ShowFind();

    // Alt+F shows the find in files of the active pane, or takes the focus back to it when it is shown.
    private void ShowContentFind() => _active.ShowContentFind();
}
