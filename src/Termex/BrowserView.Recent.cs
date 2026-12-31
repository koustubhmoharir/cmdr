using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;

namespace Termex;

/// <summary>
/// The keys and the commands of the name find that the recent files are part of (see <see cref="BrowserPane.ShowFind"/>), and the opening of its files and
/// folders. The keys that change files are the list's, as in a listing; this part adds the keys the recent files have, and routes the find's own opening.
/// It also pins files and folders, in the name find and outside it.
/// </summary>
internal sealed partial class BrowserView
{
    // The hints of the name find's field, at the left: the find's own keys.
    private static Hint[] NameFieldHints =>
    [
        KeyHints.Bound(Key.B.WithCtrl, "^B Pin"),
        KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold")
    ];

    // The hints of the name find's list, at the left. Each key does what it does in a listing, on any row, and the header rows refuse the file commands.
    private static Hint[] NameListHints =>
    [
        KeyHints.Bound(Key.Space, "Space Mark"),
        KeyHints.Bound(Key.B.WithCtrl, "^B Pin"),
        KeyHints.Bound(Key.X.WithCtrl, "^X Unlist"),
        KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold")
    ];

    // The keys of the name find's list that the list does not have, besides Ctrl+B: Ctrl+X removes the cursor's row from the recent files, and the printable
    // keys and Backspace go to the find's field. A printable key goes to the end of the field and takes the focus, as the field would take it typed; Backspace
    // takes the field's last character and the focus stays in the list. Space marks, as in a listing, and a control or Alt combination is left to the other
    // keys. True when the key was handled.
    private bool NameFindKey(Key key)
    {
        if (key == Key.X.WithCtrl)
        {
            RemoveCursorOfActive();
            return true;
        }

        return _active.FindRow.EditFromList(key);
    }

    // The list that keeps the pins, or null when there is no store: nothing is offered then.
    private RecentFiles? PinStore => _host.RecentFiles(Folder).Store;

    // The entry that Ctrl+B pins: the cursor's, whatever is marked. Null on a header, on an empty list and while a preview shows.
    private FolderEntry? PinTarget => _active.IsPreviewing || _active.List.CurrentIsHeader ? null : _active.List.Current;

    // Ctrl+B. A listing and a content find also say what was done; the name find does not.
    private void TogglePinCursor()
    {
        if (PinStore is not { } store || PinTarget is not { } entry) return;
        bool named = !_active.IsNameFind;
        TogglePin(store, entry.FullPath, entry.IsFolder, named);
    }

    // Ctrl+Shift+B: the active pane's folder.
    private void TogglePinFolder()
    {
        if (PinStore is { } store && _active.Folder.Length > 0) TogglePin(store, _active.Folder, isFolder: true, report: true);
    }

    // Pins or unpins a path, saves the list, and shows it in every pane. A file that is not in the list is added before it is pinned, as a pinned path
    // that is not in the list is taken for a folder.
    private void TogglePin(RecentFiles store, string path, bool isFolder, bool report)
    {
        bool pin = !store.IsPinned(path);
        if (pin)
        {
            if (!isFolder && !store.Files.Contains(path, PathComparison.Comparer)) store.Add(path);
            store.Pin(path);
        }
        else
        {
            store.Unpin(path);
        }

        store.TrySave();
        RefreshRecent();
        if (!report) return;
        string name = Path.GetPathRoot(path) == path ? path : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        _host.ShowInfo($"{(pin ? "Pinned" : "Unpinned")} {name}.");
    }

    // Pin or Unpin for the cursor's entry, when Ctrl+B would act.
    private IEnumerable<PaletteCommand> PinCommands()
    {
        if (PinStore is { } store && PinTarget is { } entry)
        {
            yield return new PaletteCommand(store.IsPinned(entry.FullPath) ? "Unpin" : "Pin", TogglePinCursor, "^B");
        }
    }

    private IEnumerable<PaletteCommand> PinFolderCommands()
    {
        if (PinStore is { } store && _active.Folder.Length > 0)
        {
            yield return new PaletteCommand(store.IsPinned(_active.Folder) ? "Unpin this folder" : "Pin this folder", TogglePinFolder, "^Shift+B");
        }
    }

    // The menu's Remove from recent files for the cursor's file, and then every pane shows the list without it.
    private void RemoveCursorOfActive()
    {
        _active.RemoveCursorFromRecent();
        RefreshRecent();
    }

    // Every pane shows the recent files and the pins that are saved now: a name find reads its recent files again, which does nothing in another list,
    // and every list is drawn again for its pins.
    private void RefreshRecent()
    {
        foreach (BrowserPane pane in _panes)
        {
            pane.List.RefreshGiven();
            pane.List.SetNeedsDraw();
        }
    }

    // Opens a file from a pane, at a match of the preview's find when a place is given. In the name find the file is opened as the find opens it (see
    // OpenFindFile); else as the browser opens files.
    private void OpenFromPane(BrowserPane pane, string path, FilePlace? place = null)
    {
        Func<string, bool> open = place is { } at
            ? file => _host.OpenFileAt(file, at.Query, at.Line, at.Column)
            : _host.OpenFile;
        if (pane.IsNameFind) OpenFindFile(pane, path, open);
        else open(path);
    }

    // Opens a file of the name find with the open the caller gives. A file that no longer exists shows an error, and the find stays. Otherwise the file is
    // opened, and the find closes when it was empty; a find with words stays as it is.
    private void OpenFindFile(BrowserPane pane, string path, Func<string, bool> open)
    {
        if (!File.Exists(path))
        {
            _host.ShowError(this, $"File no longer exists: {path}");
            return;
        }

        bool temporary = IsTemporary;
        if (open(path) && !temporary && pane.List.SearchTerms.Length == 0) pane.CloseFindRow(focusList: false);
    }

    // Shows a folder from the name find: Show folder, Enter on a folder of an empty find, or Enter on its header. A folder that no longer exists shows an error,
    // and the find stays. Otherwise the find closes and the browser shows the folder.
    private void ShowRecentFolder(BrowserPane pane, string folder)
    {
        if (!Directory.Exists(folder))
        {
            _host.ShowError(this, $"Folder no longer exists: {folder}");
            return;
        }

        pane.CloseFindRow(focusList: false);
        pane.List.Open(folder);
    }

    // The item commands that only the name find has for the row under the cursor: Remove from recent files, and Show folder for a folder or a header.
    // A row that is not a recent file has no removal. In an empty find Enter shows the folder, which the item menu's own Open
    // does for a folder row, so Show folder is only there for a header; with words Enter narrows the find, so Show folder has no key.
    private IEnumerable<PaletteCommand> NameFindCommands()
    {
        if (_active.CursorInRecent) yield return new PaletteCommand("Remove from recent files", RemoveCursorOfActive, "^X");

        bool empty = _active.List.SearchTerms.Length == 0;
        if (_active.List.Current is { IsFolder: true } && (!empty || _active.List.CurrentIsHeader))
        {
            yield return new PaletteCommand("Show folder", ShowCursorFolder, empty ? "Enter" : string.Empty);
        }
    }

    // Show folder for the cursor's folder row or header, from the menu: as Enter shows it.
    private void ShowCursorFolder()
    {
        if (_active.List.Current is { IsFolder: true } folder) ShowRecentFolder(_active, folder.FullPath);
    }
}
