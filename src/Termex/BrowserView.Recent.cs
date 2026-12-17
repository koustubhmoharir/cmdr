using System.Text;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// Recent mode of the browser: the keys of its list and its filter, its menu, and the opening of its files and folders. The pane makes the rows and
/// keeps the mode (see <see cref="BrowserPane.ShowRecent"/>); this part routes the keys and the commands to it. The list's own keys, the movements,
/// Left, Right and Enter, are the list's, and Esc is the pane's (see <see cref="BrowserPane.EscapeStep"/>).
/// </summary>
internal sealed partial class BrowserView
{
    // The hints of Recent mode, shown at the left. The filter takes the same keys as the list.
    private static Hint RecentHints => KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.CursorLeft, "← → Tree"),
        KeyHints.Bound(Key.Space, "Space Pin"),
        KeyHints.Bound(Key.Delete, "Del Remove"),
        KeyHints.Bound(Key.Esc, "Esc Close"));

    /// <summary>
    /// Shows the recent files in the active pane (Recent mode). Recent mode is in one pane at a time, so the other pane's ends first. See
    /// <see cref="BrowserPane.ShowRecent"/>.
    /// </summary>
    /// <param name="session">What the list is made of.</param>
    internal void ShowRecent(RecentSession session)
    {
        foreach (BrowserPane pane in _panes) pane.EndRecent();
        _active.ShowRecent(session);
        ShowHints();
    }

    /// <summary>Whether a pane shows the recent files.</summary>
    internal bool ShowsRecent => _panes.Any(pane => pane.IsRecent);

    /// <summary>Ctrl+P while the recent files show: gives the focus to their list, after a preview over it closes.</summary>
    internal void FocusRecent()
    {
        BrowserPane pane = _panes.FirstOrDefault(candidate => candidate.IsRecent) ?? _active;
        pane.ClosePreview();
        pane.List.SetFocus();
    }

    // The keys of the Recent filter: Down goes to the list, and Enter goes to the list and acts on the cursor's row as Enter does. The text keys are the
    // field's, and Esc and Tab are handled before this.
    private bool RecentFilterKey(Key key)
    {
        if (key == Key.CursorDown)
        {
            _active.List.SetFocus();
            return true;
        }

        if (key == Key.Enter)
        {
            _active.List.SetFocus();
            _active.List.NewKeyDownEvent(Key.Enter);
            return true;
        }

        return false;
    }

    // The keys of the list in Recent mode. Space pins, Del removes and Ctrl+Enter opens with; Backspace takes the last character of the filter; a printable
    // key starts the filter. The keys that change files do nothing here.
    private bool RecentListKey(Key key)
    {
        if (key == Key.Space) return Run(_active.PinRecentCursor);
        if (key == Key.Delete) return Run(_active.RemoveRecentCursor);
        if (key == Key.Enter.WithCtrl) return Run(OpenWithSelected);
        if (key == Key.Backspace)
        {
            TextField field = _active.RecentFilter;
            field.Text = WithoutLastCharacter(field.Text);
            return true;
        }

        if (IsFileChangeKey(key)) return true;

        // A printable key starts the filter with that character, as the filter would take it typed.
        Rune rune = key.AsRune;
        if (key.IsCtrl || key.IsAlt || rune == default || Rune.IsControl(rune) || rune == new Rune(' ')) return false;

        TextField filter = _active.RecentFilter;
        filter.SetFocus();
        filter.Text += rune.ToString();
        filter.MoveEnd();
        return true;
    }

    // The keys that change files, which do nothing in Recent mode: a new file or folder, rename, copy, move, refresh, and the marks of a select-all and insert.
    private static bool IsFileChangeKey(Key key) =>
        key == Key.N.WithCtrl
        || key == Key.N.WithCtrl.WithShift
        || key == Key.R.WithCtrl
        || key == Key.F2
        || key == Key.Delete.WithShift
        || key == Key.C.WithAlt
        || key == Key.M.WithAlt
        || key == Key.F5
        || key == Key.A.WithCtrl
        || key == Key.InsertChar;

    // The text without its last character, which is two UTF-16 units when that character is the low half of a surrogate pair.
    private static string WithoutLastCharacter(string text) =>
        text.Length == 0 ? text : text[..^(text.Length > 1 && char.IsLowSurrogate(text[^1]) ? 2 : 1)];

    // Opens a file from a pane. In Recent mode the file is opened as the recent files open (see OpenRecentFile); else as the browser opens files.
    private void OpenFromPane(BrowserPane pane, string path)
    {
        if (pane.IsRecent) OpenRecentFile(pane, path, _host.OpenFile);
        else _host.OpenFile(path);
    }

    // Opens a file of the recent files with the open the caller gives. A file that no longer exists shows an error, and Recent stays. Otherwise the file is
    // opened, and Recent ends when it opened.
    private void OpenRecentFile(BrowserPane pane, string path, Func<string, bool> open)
    {
        if (!pane.Recent!.Exists(path))
        {
            _host.ShowError($"File no longer exists: {path}");
            return;
        }

        if (open(path)) pane.EndRecent();
    }

    // Enter on a folder of the recent files: a folder that no longer exists shows an error, and Recent stays. Otherwise Recent ends and the browser shows
    // the folder.
    private void ShowRecentFolder(BrowserPane pane, string folder)
    {
        if (!pane.Recent!.FolderExists(folder))
        {
            _host.ShowError($"Folder no longer exists: {folder}");
            return;
        }

        pane.EndRecent();
        pane.List.Open(folder);
    }

    // The commands of Recent mode for the row under the cursor. A file has Open, Open with…, Pin or Unpin and Remove from list; a folder has Show folder and
    // Pin or Unpin; a group's row has Show folder only, since a group has no pin.
    private IReadOnlyList<PaletteCommand>[] RecentGroups()
    {
        RecentCursorKind kind = _active.CursorKind;
        var open = new List<PaletteCommand>();
        if (kind == RecentCursorKind.File)
        {
            open.Add(new PaletteCommand("Open", OpenCursorFile, "Enter"));
            open.Add(new PaletteCommand("Open with…", OpenWithSelected, "^Enter"));
        }
        else if (kind is RecentCursorKind.Folder or RecentCursorKind.Group)
        {
            open.Add(new PaletteCommand("Show folder", ShowCursorFolder, "Enter"));
        }

        var pin = new List<PaletteCommand>();
        if (kind is RecentCursorKind.Folder or RecentCursorKind.File)
        {
            pin.Add(new PaletteCommand(_active.CursorPinned ? "Unpin" : "Pin", _active.PinRecentCursor, "Space"));
        }

        if (kind == RecentCursorKind.File) pin.Add(new PaletteCommand("Remove from list", _active.RemoveRecentCursor, "Del"));
        IReadOnlyList<PaletteCommand>[] groups = [open, pin];
        return groups.Where(group => group.Count > 0).ToArray();
    }

    // Open for the cursor's file, from the menu: as Enter opens it.
    private void OpenCursorFile()
    {
        if (_active.List.Current is { IsFolder: false } file) OpenFromPane(_active, file.FullPath);
    }

    // Show folder for the cursor's folder row, from the menu: as Enter shows it.
    private void ShowCursorFolder()
    {
        if (_active.List.Current is { IsFolder: true } folder) ShowRecentFolder(_active, folder.FullPath);
    }
}
