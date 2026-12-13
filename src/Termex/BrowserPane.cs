using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>A type of file the list can show. Folders are always shown. A null test shows every entry.</summary>
internal sealed record FileTypeFilter(string Name, Func<FolderEntry, bool>? Shows);

/// <summary>
/// One side of the browser tab: the path row, with the status at its right, the folder's list, and the find row while finding. A pane has its
/// own folder, history, marks, search, sort and file type. The browser shows one pane, or two side by side, and decides which one is active.
/// </summary>
/// <remarks>
/// The path shows the folder again once the user leaves it, and it is read-only while the pane is not the active one, so that the active pane is
/// the one with the clear path. The status counts the entries shown, the marks and the search, and names the file type. The list raises
/// <see cref="Changed"/> after its own changes are shown, so that the browser can follow the folder.
/// </remarks>
internal sealed class BrowserPane : View
{
    private readonly FileListView _list;
    private readonly TextField _path;
    private readonly Label _status;
    private readonly View _findRow;
    private readonly TextField _find;
    private readonly FolderNameCache _names = new();
    private bool _wasSearching;
    private int _statusWidth = -1;
    private int _listReserve;
    private FileTypeFilter? _fileType;

    /// <summary>Creates a pane with an empty list. The browser opens a folder in it, and gives the path its text.</summary>
    /// <param name="app">The application.</param>
    /// <param name="columns">The columns after the name of the list.</param>
    /// <param name="readDetails">Reads the details of an entry for the list (see <see cref="FileListView"/>).</param>
    public BrowserPane(IApplication app, IReadOnlyList<FileListColumn> columns, Func<FolderEntry, FileDetails> readDetails)
    {
        // The children can take the focus only when this view can, so the pane is focusable as well.
        CanFocus = true;
        _list = new FileListView(app, columns, readDetails) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Changed += OnListChanged;

        _path = new PathField { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1 };
        var completion = new AppendAutocomplete(_path) { SuggestionGenerator = new PathCompletion(() => Folder, _names) };
        _path.Autocomplete = completion;
        _path.HasFocusChanged += (_, e) =>
        {
            // The path shows the folder again once the user leaves it, whatever was typed.
            if (!e.NewValue) PutPath(Folder);
        };

        _status = new Label { X = 0, Y = 0, Width = 0, Height = 1 };

        _find = new TextField { X = 6, Y = 0, Width = Dim.Fill(), Height = 1 };
        _find.Autocomplete = null;
        _find.ValueChanged += (_, e) => _list.Search(e.NewValue ?? string.Empty);

        // The row can take the focus, because the field in it cannot take it while its container cannot.
        _findRow = new View { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1, Visible = false, CanFocus = true };
        _findRow.Add(new Label { X = 0, Y = 0, Width = 6, Height = 1, Text = "Find: " }, _find);

        Add(_path, _status, _list, _findRow);
        UpdateStatus();
    }

    /// <summary>Raised after the list's folder, marks, search or status changed, once the pane has shown it. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>The folder shown, or an empty string before the first folder is opened.</summary>
    public string Folder => _list.Folder;

    /// <summary>The list of the folder.</summary>
    public FileListView List => _list;

    /// <summary>The file type the list shows, or null for every entry.</summary>
    public FileTypeFilter? FileType => _fileType;

    // The parts, for the tests and the browser.
    internal TextField PathBox => _path;
    internal TextField FindField => _find;
    internal View FindRow => _findRow;
    internal Label StatusLabel => _status;

    /// <summary>Shows the list only for the file types the type shows. Null, or a type that shows every entry, lists all of them.</summary>
    /// <param name="type">The file type.</param>
    public void SetFileType(FileTypeFilter? type)
    {
        _fileType = type?.Shows is null ? null : type;
        _list.Filter = type?.Shows;
        UpdateStatus();
    }

    /// <summary>Makes the path editable and the pane's path clear, or dims the path of a pane that is not the active one.</summary>
    /// <param name="active">Whether the pane is the active one.</param>
    public void SetActive(bool active) => _path.Enabled = active;

    /// <summary>Puts the path's text in the field, unless the user is typing in it. The browser calls it when the folder shown may have changed.</summary>
    public void ShowFolderInPath()
    {
        if (_path.HasFocus) return;
        if (_path.Text != Folder)
        {
            PutPath(Folder);
            _path.Autocomplete?.ClearSuggestions();
        }
    }

    /// <summary>Sets the path's text, as the browser does before the first folder is shown.</summary>
    /// <param name="text">The text.</param>
    public void SetPathText(string text) => PutPath(text);

    // A path too long for the field shows its end, which tells folders apart.
    private void PutPath(string text)
    {
        _path.Text = text;
        _path.MoveEnd();
    }

    /// <summary>Ctrl+L: the path takes the focus with its text selected, so that a new path replaces the folder.</summary>
    public void FocusPath()
    {
        _path.SetFocus();
        _path.SelectAll();
    }

    /// <summary>Ctrl+F: shows the find row, or takes the focus back to it when it is shown.</summary>
    public void ShowFind()
    {
        _findRow.Visible = true;
        UpdateListHeight();
        _find.SetFocus();
    }

    /// <summary>
    /// One step of Esc in this pane, and whether there was one: the path restores the folder, the find row closes, a load or a running search is
    /// cancelled, and the marks are cleared. False when there is nothing to undo.
    /// </summary>
    public bool EscapeStep()
    {
        if (_path.HasFocus)
        {
            PutPath(Folder);
            _list.SetFocus();
            return true;
        }

        if (_find.HasFocus)
        {
            CloseFindRow(focusList: true);
            return true;
        }

        if (_list.Cancel()) return true;
        if (_list.IsSearching || _findRow.Visible)
        {
            CloseFindRow(focusList: true);
            return true;
        }

        if (_list.MarkedCount > 0)
        {
            _list.ClearMarks();
            return true;
        }

        return false;
    }

    /// <summary>Closes the find row: its text is cleared, which ends the search. The focus goes to the list when it was in the row, or when asked.</summary>
    /// <param name="focusList">Whether the focus goes to the list.</param>
    public void CloseFindRow(bool focusList)
    {
        bool hadFocus = _find.HasFocus;
        _findRow.Visible = false;
        UpdateListHeight();
        if (_find.Text.Length > 0) _find.Text = string.Empty;
        _list.Search(string.Empty);
        if (focusList || hadFocus) _list.SetFocus();
    }

    /// <summary>
    /// A click that no part of the pane used, such as on the status or the dimmed path, gives the list the focus, so that a click anywhere makes the
    /// pane the active one.
    /// </summary>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) return base.OnMouseEvent(mouse);
        _list.SetFocus();
        return true;
    }

    // A search that the list ended by itself (a result was opened, the folder changed) closes the find row. A search that the user emptied is not
    // closed here. Then the path, the status and the browser follow the list.
    private void OnListChanged()
    {
        bool searchEnded = _wasSearching && !_list.IsSearching;
        _wasSearching = _list.IsSearching;
        if (searchEnded && _findRow.Visible && _find.Text.Length > 0) CloseFindRow(focusList: false);
        ShowFolderInPath();
        UpdateStatus();
        Changed?.Invoke();
    }

    // The status at the right of the path row: loading, the search, or the count, then the marks and the type filter. The path field gets the
    // width that is left.
    private void UpdateStatus()
    {
        string text = StatusText();
        int width = TextWidth.Columns(text);
        if (width != _statusWidth)
        {
            _statusWidth = width;
            _status.Width = width;
            _status.X = Pos.AnchorEnd(width);
            _path.Width = Dim.Fill(width == 0 ? 1 : width + 1);
        }

        if (_status.Text != text) _status.Text = text;
    }

    private string StatusText()
    {
        if (_list.IsLoading) return "Reading…";
        var parts = new List<string>();
        string count = _list.Entries.Count.ToString("N0", CultureInfo.InvariantCulture);
        if (_list.IsSearching)
        {
            parts.Add($"{count} found");
            if (_list.IsSearchRunning) parts.Add("searching…");
            if (_list.IsSearchTruncated) parts.Add($"first {FolderSearch.DefaultMaxResults.ToString("N0", CultureInfo.InvariantCulture)}");
        }
        else
        {
            parts.Add(_list.Entries.Count == 1 ? "1 item" : $"{count} items");
        }

        if (_list.MarkedCount > 0) parts.Add($"{_list.MarkedCount.ToString("N0", CultureInfo.InvariantCulture)} marked");
        if (_fileType is { } type) parts.Add(type.Name);
        return string.Join(", ", parts);
    }

    // The list's height leaves the find row, when it is shown. The path row is above the list, and the hints are the browser's.
    private void UpdateListHeight()
    {
        int reserve = _findRow.Visible ? 1 : 0;
        if (reserve == _listReserve) return;
        _listReserve = reserve;
        _list.Height = Dim.Fill(reserve);
    }

    /// <summary>
    /// The path's field. Its completion would take the first Esc to drop a suggestion, which the user may not even have seen, so Esc goes past it
    /// to the browser.
    /// </summary>
    private sealed class PathField : TextField
    {
        protected override bool OnKeyDown(Key key) => key != Key.Esc && base.OnKeyDown(key);
    }
}
