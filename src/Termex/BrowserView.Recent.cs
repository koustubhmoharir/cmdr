using System.Text;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The keys and the commands of the name find that the recent files are part of (see <see cref="BrowserPane.ShowFind"/>), and the opening of its files and
/// folders. The keys that change files are the list's, as in a listing; this part adds the keys the recent files have, and routes the find's own opening.
/// </summary>
internal sealed partial class BrowserView
{
    // The hints of the name find's field, at the left: the list is one Down away, and the find's own keys are the field's.
    private static Hint NameFieldHints => KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.CursorDown, "↓ List"),
        KeyHints.Bound(Key.B.WithCtrl, "^B Pin"),
        KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold"));

    // The hints of the name find's list, at the left. Each key does what it does in a listing, on any row, and the header rows refuse the file commands.
    private static Hint NameListHints => KeyHints.Join(
        KeyHints.Bound(Key.Enter, "Enter Open"),
        KeyHints.Bound(Key.CursorLeft, "← → Tree"),
        KeyHints.Bound(Key.Space, "Space Mark"),
        KeyHints.Bound(Key.B.WithCtrl, "^B Pin"),
        KeyHints.Bound(Key.X.WithCtrl, "^X Unlist"),
        KeyHints.Bound(Key.Delete, "Del Delete"),
        KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold"));

    // The keys of the name find's list that the list does not have: Ctrl+B pins the cursor's row, Ctrl+X removes it from the recent files, and the printable
    // keys and Backspace go to the find's field. A printable key goes to the end of the field and takes the focus, as the field would take it typed; Backspace
    // takes the field's last character and the focus stays in the list. Space marks, as in a listing, and a control or Alt combination is left to the other
    // keys. True when the key was handled.
    private bool NameFindKey(Key key)
    {
        if (key == Key.B.WithCtrl)
        {
            PinCursorOfActive();
            return true;
        }

        if (key == Key.X.WithCtrl)
        {
            RemoveCursorOfActive();
            return true;
        }

        if (key == Key.Backspace || key == Key.Backspace.WithShift)
        {
            _active.FindField.Text = WithoutLastCharacter(_active.FindField.Text);
            return true;
        }

        Rune rune = key.AsRune;
        if (key.IsCtrl || key.IsAlt || rune == default || Rune.IsControl(rune) || rune == new Rune(' ')) return false;

        TextField field = _active.FindField;
        field.SetFocus();
        field.Text += rune.ToString();
        field.MoveEnd();
        return true;
    }

    // The text without its last character, which is two UTF-16 units when that character is the low half of a surrogate pair.
    private static string WithoutLastCharacter(string text) =>
        text.Length == 0 ? text : text[..^(text.Length > 1 && char.IsLowSurrogate(text[^1]) ? 2 : 1)];

    // Ctrl+B for the pane's cursor, and then every pane that shows the name find is read again, since the recent files changed.
    private void PinCursorOfActive()
    {
        _active.PinCursor();
        RefreshFinds();
    }

    // The menu's Remove from recent files for the cursor's file, and then every pane that shows the name find is read again.
    private void RemoveCursorOfActive()
    {
        _active.RemoveCursorFromRecent();
        RefreshFinds();
    }

    // Every pane's name find is read again, so that the recent files it shows are the ones that are saved now. The list does nothing outside a name find.
    private void RefreshFinds()
    {
        foreach (BrowserPane pane in _panes) pane.List.RefreshGiven();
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

        if (open(path) && pane.List.SearchTerms.Length == 0) pane.CloseFindRow(focusList: false);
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

    // The commands of the name find for the row under the cursor, after the browser's own: Pin or Unpin, Remove from recent files, and Show folder for a folder
    // or a header. A header has no pin, and a row that is not a recent file has no removal. In an empty find Enter shows the folder, which the browser's own
    // Open does for a folder row, so Show folder is only there for a header; with words Enter narrows the find, so Show folder has no key.
    private IReadOnlyList<PaletteCommand>[] NameFindGroups()
    {
        var pin = new List<PaletteCommand>();
        if (_active.CanPinCursor) pin.Add(new PaletteCommand(_active.CursorPinned ? "Unpin" : "Pin", PinCursorOfActive, "^B"));
        if (_active.CursorInRecent) pin.Add(new PaletteCommand("Remove from recent files", RemoveCursorOfActive, "^X"));

        var show = new List<PaletteCommand>();
        bool empty = _active.List.SearchTerms.Length == 0;
        if (_active.List.Current is { IsFolder: true } && (!empty || _active.List.CurrentIsHeader))
        {
            show.Add(new PaletteCommand("Show folder", ShowCursorFolder, empty ? "Enter" : string.Empty));
        }

        IReadOnlyList<PaletteCommand>[] groups = [pin, show];
        return groups.Where(group => group.Count > 0).ToArray();
    }

    // Show folder for the cursor's folder row or header, from the menu: as Enter shows it.
    private void ShowCursorFolder()
    {
        if (_active.List.Current is { IsFolder: true } folder) ShowRecentFolder(_active, folder.FullPath);
    }
}
