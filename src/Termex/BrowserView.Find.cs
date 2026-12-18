using Shared.Tui;
using Terminal.Gui.Input;

namespace Termex;

/// <summary>The finds of the active pane. The pane shows them and closes them; the browser's keys and menus call them.</summary>
internal sealed partial class BrowserView
{
    // The hints of the content find's fields, at the left: the toggles, then the search, and the move to the results, which is Down from a field.
    private static Hint ContentFieldHints => KeyHints.Join(
        KeyHints.Bound(Key.C.WithAlt, "Alt+C Case"),
        KeyHints.Bound(Key.W.WithAlt, "Alt+W Word"),
        KeyHints.Bound(Key.R.WithAlt, "Alt+R Regex"),
        KeyHints.Bound(Key.I.WithAlt, "Alt+I Ignored"),
        KeyHints.Bound(Key.Enter, "Enter Search"),
        KeyHints.Bound(Key.CursorDown, "↓ Results"));

    // Ctrl+F shows the name find of the active pane, or takes the focus back to its field when it is shown. The recent files are relative to the folder shown.
    private void ShowFind() => _active.ShowFind(_host.RecentFiles(Folder));

    // Alt+F shows the find in files of the active pane, or takes the focus back to it when it is shown.
    private void ShowContentFind() => _active.ShowContentFind();

    /// <summary>
    /// Ctrl+P: the name find of the active pane, with the recent files. From a document (<paramref name="context"/> is the folder of the document) the browser
    /// is shown first and the find starts empty, with the groups relative to that folder. In the browser (none given) it is Ctrl+F's find, which keeps its
    /// text. A shown preview closes first.
    /// </summary>
    /// <param name="context">The folder the groups are relative to, or null when the browser's own find is shown.</param>
    internal void ShowRecentFind(string? context)
    {
        _active.ClosePreview();
        if (context is null)
        {
            ShowFind();
            return;
        }

        _active.ShowFind(_host.RecentFiles(context), string.Empty);
    }
}
