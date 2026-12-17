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
/// What Recent mode of a pane lists and checks (see <see cref="BrowserPane.ShowRecent"/>): the recent list, the folder the groups are relative to, the
/// home folder, the repository check and the file system checks, and the collapsed folder rows, which the owner keeps for the process.
/// </summary>
/// <param name="Store">The recent list, or null when there is no store: the list is then empty and nothing is saved.</param>
/// <param name="Context">The folder the groups are relative to: the shown document's folder, or the browser's folder. Not empty.</param>
/// <param name="Home">The home folder, shown as <c>~</c>. Not empty.</param>
/// <param name="RepoRootOf">The nearest repository root at or above a folder, or null when there is none.</param>
/// <param name="Exists">Whether a file exists. A file that does not is drawn faint, and Enter on it shows an error.</param>
/// <param name="FolderExists">Whether a folder exists. Enter on a folder that does not shows an error.</param>
/// <param name="Collapsed">The keys of the collapsed folder rows. The pane updates it when Recent ends, so that a folder stays collapsed for the process.</param>
internal sealed record RecentSession(
    RecentFiles? Store,
    string Context,
    string Home,
    Func<string, string?> RepoRootOf,
    Func<string, bool> Exists,
    Func<string, bool> FolderExists,
    HashSet<string> Collapsed);

/// <summary>What the cursor is on in Recent mode: nothing, a group's row, a folder's row or a file's row.</summary>
internal enum RecentCursorKind
{
    /// <summary>Recent does not show, or no row is shown.</summary>
    None,

    /// <summary>The row of an In or In repository group. It has no pin and is not removed.</summary>
    Group,

    /// <summary>A folder's row, which can be pinned.</summary>
    Folder,

    /// <summary>A file's row, which can be pinned or removed from the list.</summary>
    File,
}

/// <summary>
/// One side of the browser tab: the path row, with the status at its right, the folder's list, and the find row while finding. A pane has its
/// own folder, history, marks, search, sort and file type. The browser shows one pane, or two side by side, and decides which one is active.
/// A file's preview takes the place of the list while it shows (see <see cref="FilePreview"/>), and its header takes the place of the path row
/// (see <see cref="PreviewHeader"/>).
/// </summary>
/// <remarks>
/// The path shows the folder again once the user leaves it, and it is read-only while the pane is not the active one, so that the active pane is
/// the one with the clear path. The status counts the entries shown, the marks and the search, and names the file type. The list raises
/// <see cref="Changed"/> after its own changes are shown, so that the browser can follow the folder.
/// <para>
/// Recent mode (see <see cref="ShowRecent"/>) shows the recent files in the list, in its Given session, in place of the folder. The header then
/// names the row under the cursor, the filter row takes the find row's place, and the status counts the files. The mode ends when it is ended, or
/// when the list ends its session by itself, such as when a folder is opened.
/// </para>
/// </remarks>
internal sealed class BrowserPane : View
{
    private readonly FileListView _list;
    private readonly TextField _path;
    private readonly Label _status;
    private readonly PreviewHeader _previewHeader;
    private readonly View _findRow;
    private readonly TextField _find;
    private readonly View _recentRow;
    private readonly TextField _recentFilter;
    private readonly ContentFindArea _content;
    private readonly FilePreview _preview;
    private readonly FolderNameCache _names = new();
    private bool _wasSearching;
    private bool _isActive;
    private bool _findRowWasVisible;
    private bool _contentWasVisible;
    private ListState? _stateWhenRequested;
    private int _statusWidth = -1;
    private int _listReserve;
    private FileTypeFilter? _fileType;

    // Recent mode: what it lists, the rows the list shows of it, the folders among them that are groups' rows, and the number of its files.
    private RecentSession? _recent;
    private List<GivenRow> _recentRows = [];
    private HashSet<string> _recentBases = new(PathComparison.Comparer);
    private int _recentFiles;

    /// <summary>Creates a pane with an empty list. The browser opens a folder in it, and gives the path its text.</summary>
    /// <param name="app">The application.</param>
    /// <param name="columns">The columns after the name of the list.</param>
    /// <param name="readDetails">Reads the details of an entry for the list (see <see cref="FileListView"/>).</param>
    public BrowserPane(IApplication app, IReadOnlyList<FileListColumn> columns, Func<FolderEntry, FileDetails> readDetails)
    {
        // The children can take the focus only when this view can, so the pane is focusable as well.
        CanFocus = true;
        // The list starts at row 1, below the path row, and UpdateListLayout moves it below the find rows while they show.
        _list = new FileListView(app, columns, readDetails) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.Changed += OnListChanged;
        _list.PreviewRequested += OnPreviewRequested;
        _list.LinePreviewRequested += OnLinePreviewRequested;

        _path = new PathField { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1 };
        var completion = new AppendAutocomplete(_path) { SuggestionGenerator = new PathCompletion(() => Folder, _names) };
        _path.Autocomplete = completion;
        _path.HasFocusChanged += (_, e) =>
        {
            // The path shows the folder again once the user leaves it, whatever was typed.
            if (!e.NewValue) PutPath(Folder);
        };
        TextFieldCopy.SendToTerminal(_path);

        _status = new Label { X = 0, Y = 0, Width = 0, Height = 1 };

        // Shown in place of the path and the status while a preview shows, so that the row is not taken for the file's first line.
        _previewHeader = new PreviewHeader { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Visible = false };

        _find = new TextField { X = 6, Y = 0, Width = Dim.Fill(), Height = 1 };
        _find.Autocomplete = null;
        _find.ValueChanged += (_, e) => _list.Search(e.NewValue ?? string.Empty);
        TextFieldCopy.SendToTerminal(_find);

        // The row is directly below the path row, and can take the focus, because the field in it cannot take it while its container cannot.
        _findRow = new View { X = 0, Y = 1, Width = Dim.Fill(), Height = 1, Visible = false, CanFocus = true };
        _findRow.Add(new Label { X = 0, Y = 0, Width = 6, Height = 1, Text = "Find: " }, _find);

        // The filter row of Recent mode takes the find row's place. Its text is typed into when a printable key is pressed in the list, and each change
        // of it rebuilds the rows, which put the cursor on the first file (see ShowRecentRows).
        _recentRow = new View { X = 0, Y = 1, Width = Dim.Fill(), Height = 1, Visible = false, CanFocus = true };
        _recentFilter = new TextField { X = 8, Y = 0, Width = Dim.Fill(), Height = 1 };
        _recentFilter.Autocomplete = null;
        _recentFilter.ValueChanged += (_, _) =>
        {
            if (IsRecent) ShowRecentRows(keepPath: null, fallbackRow: null);
        };
        TextFieldCopy.SendToTerminal(_recentFilter);
        _recentRow.Add(new Label { X = 0, Y = 0, Width = 8, Height = 1, Text = "Filter: " }, _recentFilter);

        // The content find takes the two rows below the path row, in place of the name row. Enter in its fields runs the list's content search.
        _content = new ContentFindArea { X = 0, Y = 1, Width = Dim.Fill(), Height = 2, Visible = false };
        _content.SearchRequested += query => _list.SearchContent(query);
        _content.ListRequested += () => _list.SetFocus();

        // The preview takes the list's place, from the row below the path to the bottom of the pane, and its find bar takes the last row.
        _preview = new FilePreview(app) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        _preview.Changed += OnPreviewChanged;
        _preview.Shown += OnPreviewShown;
        _preview.Closed += OnPreviewClosed;
        _preview.Notice += message => Notice?.Invoke(message);
        _preview.OpenRequested += OnPreviewOpenRequested;
        _preview.CloseRequested += ClosePreview;

        Add(_path, _status, _previewHeader, _list, _findRow, _recentRow, _content, _preview, _preview.FindBar);
        UpdateStatus();
    }

    /// <summary>Raised after the list's folder, marks, search or status changed, once the pane has shown it. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when the preview shows or closes, so that the browser shows the hints of the pane's state. Raised on the UI thread.</summary>
    public event Action? PreviewChanged;

    /// <summary>Raised with a message that the browser shows, such as the reason a file cannot be previewed. Raised on the UI thread.</summary>
    public event Action<string>? Notice;

    /// <summary>Raised with the path of a file when Enter opens it from the preview, after the preview is closed. Raised on the UI thread.</summary>
    public event Action<string>? PreviewOpenRequested;

    /// <summary>The folder shown, or an empty string before the first folder is opened.</summary>
    public string Folder => _list.Folder;

    /// <summary>The list of the folder.</summary>
    public FileListView List => _list;

    /// <summary>The file type the list shows, or null for every entry.</summary>
    public FileTypeFilter? FileType => _fileType;

    /// <summary>Whether a file's preview shows in place of the list.</summary>
    public bool IsPreviewing => _preview.IsShown;

    /// <summary>The path of the file the preview shows, or null when none shows.</summary>
    public string? PreviewPath => _preview.FilePath;

    /// <summary>Whether Recent mode shows: the list shows the recent files, not the folder (see <see cref="ShowRecent"/>).</summary>
    public bool IsRecent => _recent is not null;

    /// <summary>What Recent mode lists, or null when it does not show.</summary>
    internal RecentSession? Recent => _recent;

    // The parts, for the tests and the browser.
    internal TextField PathBox => _path;
    internal TextField FindField => _find;
    internal View FindRow => _findRow;
    internal View RecentRow => _recentRow;
    internal TextField RecentFilter => _recentFilter;
    internal ContentFindArea ContentFind => _content;
    internal Label StatusLabel => _status;
    internal PreviewHeader PreviewHeaderView => _previewHeader;
    internal FilePreview Preview => _preview;

    /// <summary>Whether the list is in Recent mode with no preview over it: the rows and the keys are the recent files'.</summary>
    internal bool ListShowsRecent => IsRecent && !_preview.IsShown;

    /// <summary>The kind of the row under the cursor in Recent mode, for the commands that apply to it. None when Recent does not show.</summary>
    internal RecentCursorKind CursorKind
    {
        get
        {
            if (_recent is null || _list.Current is not { } current) return RecentCursorKind.None;
            if (!current.IsFolder) return RecentCursorKind.File;
            return _recentBases.Contains(current.FullPath) ? RecentCursorKind.Group : RecentCursorKind.Folder;
        }
    }

    /// <summary>Whether the row under the cursor in Recent mode is pinned.</summary>
    internal bool CursorPinned => _recent?.Store is { } store && _list.Current is { } current && store.IsPinned(current.FullPath);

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
    public void SetActive(bool active)
    {
        _isActive = active;
        UpdatePathEnabled();
    }

    // The path is editable only in the active pane, and not while a file's preview shows or Recent does, when the header names the file or the row instead.
    private void UpdatePathEnabled() => _path.Enabled = _isActive && !_preview.IsShown && !IsRecent;

    /// <summary>Puts the path's text in the field, unless the user is typing in it. The browser calls it when the folder shown may have changed.</summary>
    public void ShowFolderInPath()
    {
        if (_path.HasFocus || _preview.IsShown) return;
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

    /// <summary>
    /// Ctrl+L: the path takes the focus with its text selected, so that a new path replaces the folder. A shown preview closes first, and Recent
    /// mode ends, since the path is the folder's.
    /// </summary>
    public void FocusPath()
    {
        if (_preview.IsShown) ClosePreview();
        EndRecent();
        _path.SetFocus();
        _path.SelectAll();
    }

    /// <summary>Ctrl+F: shows the find row, or takes the focus back to it when it is shown. While a preview shows, it finds in the preview's text. Recent mode ends first.</summary>
    public void ShowFind()
    {
        if (_preview.IsShown)
        {
            _preview.OpenFind();
            return;
        }

        EndRecent();

        // From the content find, the name row shows with its own text, and that text is searched again.
        bool fromContent = _content.Visible;
        _content.Visible = false;
        _findRow.Visible = true;
        UpdateListLayout();
        _find.SetFocus();
        if (fromContent) _list.Search(_find.Text);
    }

    /// <summary>
    /// Alt+F: shows the content find, or takes the focus back to its text when it is shown. When the area is shown, its text is kept, and a text that is
    /// not empty is searched at once, which replaces a name search; an empty text ends the name search. Typing does not search (see Enter in
    /// <see cref="ContentFindArea"/>). While a preview shows, nothing happens: the preview has its own find.
    /// </summary>
    public void ShowContentFind()
    {
        if (_preview.IsShown) return;
        EndRecent();
        if (_content.Visible)
        {
            _content.FocusText();
            return;
        }

        // The name row gives way with its text kept, as the content find keeps its own.
        _findRow.Visible = false;
        _content.Visible = true;
        UpdateListLayout();
        _content.FocusText();
        if (_content.SearchText.Length > 0) _list.SearchContent(_content.Query);
        else _list.Search(string.Empty);
    }

    /// <summary>
    /// One step of Esc in this pane, and whether there was one: a read of a preview is cancelled, the preview's find bar closes, then the
    /// preview closes; in Recent mode the filter is cleared, then Recent ends; the path restores the folder, the find row closes, a load or a running
    /// search is cancelled, and the marks are cleared. False when there is nothing to undo.
    /// </summary>
    public bool EscapeStep()
    {
        if (_preview.IsPending)
        {
            _preview.CancelPending();
            return true;
        }

        if (_preview.IsShown)
        {
            if (_preview.FindOpen) _preview.CloseFind();
            else ClosePreview();
            return true;
        }

        // Before the list's own cancel, which would end its Given session as a search ends.
        if (IsRecent) return RecentEscape();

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

        if (_content.HasFieldFocus)
        {
            CloseContentFind(focusList: true);
            return true;
        }

        if (_list.Cancel()) return true;
        if (_content.Visible)
        {
            CloseContentFind(focusList: true);
            return true;
        }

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
        _findRowWasVisible = false;
        UpdateListLayout();
        if (_find.Text.Length > 0) _find.Text = string.Empty;
        _list.Search(string.Empty);
        if (focusList || hadFocus) _list.SetFocus();
    }

    /// <summary>
    /// Closes the content find: its text is cleared, which ends the search. Its globs and toggles are kept for the next time. The focus goes to the list
    /// when it was in the area, or when asked.
    /// </summary>
    /// <param name="focusList">Whether the focus goes to the list.</param>
    public void CloseContentFind(bool focusList)
    {
        bool hadFocus = _content.HasFieldFocus;
        _content.Visible = false;
        _contentWasVisible = false;
        UpdateListLayout();
        if (_content.SearchText.Length > 0) _content.TextField.Text = string.Empty;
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
        // A pending preview is dropped when the user did something with the list: the cursor, the folder, the marks, the sort or the search. The
        // results of a search that is still running do not count.
        if (_preview.IsPending && ListState.Of(_list) != _stateWhenRequested) _preview.CancelPending();

        // The list ends its Given session by itself when it shows another folder, a search or a reveal, which ends Recent mode too. The rows the list
        // shows while the mode is on are not a change of this kind.
        if (IsRecent && !ListShowsGiven) LeaveRecent();
        bool searchEnded = _wasSearching && !_list.IsSearching;
        _wasSearching = _list.IsSearching;

        // While a preview shows, its rows are hidden and only remembered, so a search that ends then closes the remembered row too. Otherwise the
        // preview's close would bring the row back with its text over the plain listing.
        if (searchEnded && (_findRow.Visible || _findRowWasVisible) && _find.Text.Length > 0) CloseFindRow(focusList: false);
        if (searchEnded && (_content.Visible || _contentWasVisible) && _content.SearchText.Length > 0) CloseContentFind(focusList: false);
        ShowFolderInPath();
        UpdateStatus();
        Changed?.Invoke();
    }

    // Right on a file: its preview is read, and the list stays until the read is applied.
    private void OnPreviewRequested(FolderEntry entry)
    {
        _stateWhenRequested = ListState.Of(_list);
        _preview.Begin(entry.FullPath);
    }

    // Right on a line row of a content search: the file's preview is read, and shown at the line's first match with the query in its find bar.
    private void OnLinePreviewRequested(FolderEntry entry, ContentLine line)
    {
        if (_list.ContentQuery is not { } query) return;
        _stateWhenRequested = ListState.Of(_list);
        _preview.BeginAt(entry.FullPath, query.Pattern, line.LineNumber, FirstMatchColumn(line));
    }

    /// <summary>
    /// The column of a line row's first match in the full line of its file, counted in UTF-16 units. The line's text may be cut, so the column is
    /// the text's start plus the match's start in the text. A line without a match is at its text's start.
    /// </summary>
    /// <param name="line">The line row.</param>
    internal static int FirstMatchColumn(ContentLine line) => line.TextStart + (line.Matches.Count > 0 ? line.Matches[0].Start : 0);

    // The preview is shown: the list is set aside, with its find row, and the header takes the path row's place, which names the file.
    private void OnPreviewShown()
    {
        _findRowWasVisible = _findRow.Visible;
        _contentWasVisible = _content.Visible;
        _findRow.Visible = false;
        _content.Visible = false;
        _list.Visible = false;
        UpdateHeaderRow();
        PreviewChanged?.Invoke();
    }

    // The preview is closed: the list is back with its state, and has the focus. The path row is the path field again, or the header of Recent mode.
    private void OnPreviewClosed()
    {
        _findRow.Visible = _findRowWasVisible;
        _content.Visible = _contentWasVisible;
        _list.Visible = true;
        PutPath(Folder);
        UpdateHeaderRow();
        _list.SetFocus();
        PreviewChanged?.Invoke();
    }

    // The path row, or the header that takes its place, and the filter row of Recent mode. The header shows while a preview shows and while Recent does: a
    // preview names its file, and Recent names the row under the cursor. The filter row shows in Recent mode, unless a preview covers the list.
    private void UpdateHeaderRow()
    {
        bool header = _preview.IsShown || IsRecent;
        _path.Visible = !header;
        _status.Visible = !header;
        _previewHeader.Visible = header;
        _recentRow.Visible = ListShowsRecent;
        UpdateListLayout();
        UpdatePathEnabled();
        UpdateStatus();
    }

    private void OnPreviewChanged()
    {
        UpdateStatus();
        PreviewChanged?.Invoke();
    }

    // Enter in the preview: the preview is closed, as the list closes a file it opens, and the file goes to the host.
    private void OnPreviewOpenRequested(string path)
    {
        ClosePreview();
        PreviewOpenRequested?.Invoke(path);
    }

    /// <summary>Closes the shown preview, and the list is back with the focus. Does nothing when no preview shows.</summary>
    public void ClosePreview() => _preview.Close();

    /// <summary>
    /// Shows the recent files in the list, in place of the folder (Recent mode). The filter starts empty, and the cursor goes to the first file. The
    /// shown preview and find close first, and a Recent mode already shown is ended and begun again, with the session given. Nothing happens in a pane
    /// that shows no folder yet.
    /// </summary>
    /// <param name="session">What the list is made of (see <see cref="RecentSession"/>).</param>
    public void ShowRecent(RecentSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (IsRecent) EndRecent();
        ClosePreview();
        if (_findRow.Visible) CloseFindRow(focusList: false);
        if (_content.Visible) CloseContentFind(focusList: false);
        if (_list.Folder.Length == 0) return;

        _recent = session;
        ShowRecentRows(keepPath: null, fallbackRow: null);
        UpdateHeaderRow();
        _list.SetFocus();
    }

    /// <summary>
    /// Ends Recent mode: the list shows its folder again, with the selection it had (see <see cref="FileListView.EndGiven"/>), and the filter is cleared.
    /// Does nothing when Recent does not show.
    /// </summary>
    public void EndRecent()
    {
        if (!IsRecent) return;

        // The mode is off before the list's session ends, since ending it raises a change that the mode would otherwise take for the list ending it.
        bool listShowsGiven = ListShowsGiven;
        LeaveRecent();
        if (listShowsGiven) _list.EndGiven();
    }

    /// <summary>
    /// Space in Recent mode: pins or unpins the file or folder under the cursor, and saves the list. A group's row has no pin, so nothing happens there,
    /// and nothing happens without a recent list. The cursor stays on its row, or at its place when the row is gone.
    /// </summary>
    internal void PinRecentCursor()
    {
        if (_recent?.Store is not { } store || CursorKind is RecentCursorKind.None or RecentCursorKind.Group || _list.Current is not { } current) return;
        string path = current.FullPath;
        int index = CursorRowIndex();
        if (store.IsPinned(path)) store.Unpin(path);
        else store.Pin(path);
        store.TrySave();

        // A pinned file moves to the front of its node, so the cursor is found again by its path.
        ShowRecentRows(keepPath: path, fallbackRow: index);
    }

    /// <summary>
    /// Del in Recent mode: removes the file under the cursor from the recent list, and saves it. The cursor goes to the row at the same place. Only a
    /// file's row is removed.
    /// </summary>
    internal void RemoveRecentCursor()
    {
        if (_recent?.Store is not { } store || CursorKind != RecentCursorKind.File || _list.Current is not { } current) return;
        int index = CursorRowIndex();
        store.Remove(current.FullPath);
        store.TrySave();
        ShowRecentRows(keepPath: null, fallbackRow: index);
    }

    // The state of Recent mode ends: the collapsed rows are kept in the session's set, the filter is cleared and the path row is back. The list's session
    // is ended by the caller, when it still shows. Clearing the filter does not rebuild the rows, since the mode is off by then.
    private void LeaveRecent()
    {
        RecentSession session = _recent!;
        session.Collapsed.Clear();
        session.Collapsed.UnionWith(_list.CollapsedRows);
        _recent = null;
        _recentRows = [];
        _recentBases = new HashSet<string>(PathComparison.Comparer);
        _recentFiles = 0;

        // The filter row is hidden, so a focus in it goes to the list.
        bool hadFocus = _recentFilter.HasFocus;
        _recentFilter.Text = string.Empty;
        UpdateHeaderRow();
        if (hadFocus) _list.SetFocus();
    }

    // Esc in Recent mode: in the filter, the text is cleared and the list has the focus. In the list, a filter is cleared first, and then Recent ends.
    private bool RecentEscape()
    {
        if (_recentFilter.HasFocus)
        {
            _recentFilter.Text = string.Empty;
            _list.SetFocus();
        }
        else if (_recentFilter.Text.Length > 0)
        {
            _recentFilter.Text = string.Empty;
        }
        else
        {
            EndRecent();
        }

        return true;
    }

    // Makes the rows of Recent mode from the session and the filter, and shows them in the list. The cursor goes to keepPath when that row is still listed,
    // else to the fallback row, which is the first file's row when none is given. A filter shows the folders expanded, and the list keeps the folders
    // collapsed for when it is cleared.
    private void ShowRecentRows(string? keepPath, int? fallbackRow)
    {
        RecentSession session = _recent!;
        string filter = _recentFilter.Text;
        IReadOnlySet<string> pinned = session.Store?.Pinned ?? new HashSet<string>();
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(
            session.Store?.Files ?? [],
            session.Context,
            session.RepoRootOf,
            session.Exists,
            session.FolderExists,
            pinned,
            session.Home,
            filter);
        _recentRows = RecentRows.Build(groups, filter, RecentEntryOf).ToList();
        _recentBases = new HashSet<string>(groups.Select(group => group.Base).OfType<string>(), PathComparison.Comparer);
        _recentFiles = _recentRows.Count(row => !row.IsDirectory);
        _list.GivenEmptyText = filter.Length == 0 ? "No recent files." : "No recent file matches the filter.";
        _list.ShowGiven(_recentRows, keepPath, fallbackRow ?? FirstFileRow(), session.Collapsed, expandAll: filter.Length > 0);
        UpdateStatus();
    }

    // The index of the row under the cursor, in the rows of Recent mode, or 0 when there is none.
    private int CursorRowIndex()
    {
        if (_list.Current is not { } current) return 0;
        return Math.Max(0, _recentRows.FindIndex(row => PathComparison.Comparer.Equals(row.Entry.FullPath, current.FullPath)));
    }

    // The index of the first file's row, which is where the cursor goes when the rows change for a new filter or a new context, or 0 when there is none.
    private int FirstFileRow() => Math.Max(0, _recentRows.FindIndex(row => !row.IsDirectory));

    // Whether the list shows its Given session: the rows of Recent mode, not a folder.
    private bool ListShowsGiven => _list.IsSearching && _list.SearchMode == FindMode.Given;

    // The entry of a path in the rows of Recent mode, read from the disk: its link flag, size and time. A path that does not exist has an entry with
    // neither, so that its row is drawn faint.
    private static FolderEntry RecentEntryOf(string path, bool isFolder)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        FileSystemInfo item = isFolder ? new DirectoryInfo(path) : new FileInfo(path);
        if (!item.Exists) return new FolderEntry(name, path, isFolder, false, null, null);

        bool isReparsePoint = (item.Attributes & FileAttributes.ReparsePoint) != 0;
        long? size = item is FileInfo file ? file.Length : null;
        return new FolderEntry(name, path, isFolder, isReparsePoint, size, item.LastWriteTime);
    }

    /// <summary>
    /// Reads the folder again, keeping the selection, and the shown file again when it changed on disk, or closes its preview when it is gone. In Recent
    /// mode the recent files are made again, keeping the row under the cursor. The browser calls it when its tab is shown again.
    /// </summary>
    public void Reread()
    {
        if (IsRecent) ShowRecentRows(keepPath: _list.Current?.FullPath, fallbackRow: CursorRowIndex());
        else _list.Refresh();
        _preview.CheckDisk();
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

        // While the preview shows, the header carries the same status and the file's path. In Recent mode it names the row under the cursor.
        if (_preview.IsShown) _previewHeader.Set(_preview.FilePath ?? string.Empty, text);
        else if (IsRecent) _previewHeader.Set(_list.Current?.FullPath ?? string.Empty, text);
    }

    private string StatusText()
    {
        if (_preview.IsPending || _preview.IsShown) return _preview.StatusText();
        if (IsRecent) return _recentFiles == 1 ? "Recent, 1 file" : $"Recent, {_recentFiles.ToString("N0", CultureInfo.InvariantCulture)} files";
        if (_list.IsLoading) return "Reading…";
        var parts = new List<string>();
        string count = _list.Entries.Count.ToString("N0", CultureInfo.InvariantCulture);
        if (_list.IsSearching && _list.SearchMode == FindMode.Content)
        {
            // An invalid pattern has no counts: its error is the status.
            if (_list.Error is { } error) parts.Add(error);
            else parts.Add(ContentCounts());
            if (_list.SearchScope != _list.Folder) parts.Add($"in {Path.GetRelativePath(_list.Folder, _list.SearchScope)}");
            if (_list.IsSearchRunning) parts.Add("searching…");
            if (_list.ContentStatus?.TimedOut == true) parts.Add("pattern too slow");
            if (_list.IsSearchTruncated) parts.Add($"first {ContentSearch.DefaultMaxLines.ToString("N0", CultureInfo.InvariantCulture)} lines");
        }
        else if (_list.IsSearching)
        {
            parts.Add($"{_list.MatchCount.ToString("N0", CultureInfo.InvariantCulture)} found");
            if (_list.SearchScope != _list.Folder) parts.Add($"in {Path.GetRelativePath(_list.Folder, _list.SearchScope)}");
            if (_list.IsSearchRunning) parts.Add("searching…");
            if (_list.SearchSourceNote is { } source) parts.Add(source);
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

    // The counts of a content search: the matching lines and the files that the list keeps. One is said in the singular.
    private string ContentCounts()
    {
        int lines = _list.MatchCount;
        int files = _list.ContentFileCount;
        return $"{lines.ToString("N0", CultureInfo.InvariantCulture)} {(lines == 1 ? "line" : "lines")} in "
            + $"{files.ToString("N0", CultureInfo.InvariantCulture)} {(files == 1 ? "file" : "files")}";
    }

    // The list starts below the find rows, when they are shown: one row for the name row or the Recent filter, two for the content find. All of them are
    // directly below the path row, so the list's top moves with them and its height is the rest of the pane. The hints are the browser's.
    private void UpdateListLayout()
    {
        int reserve = _content.Visible ? 2 : _findRow.Visible || _recentRow.Visible ? 1 : 0;
        if (reserve == _listReserve) return;
        _listReserve = reserve;
        _list.Y = 1 + reserve;
        _list.Height = Dim.Fill();
    }

    /// <summary>
    /// What the user can change in a list, for the pending preview: the cursor's entry, the folder, the marks, the sort and whether a search runs.
    /// A change of it is an action on the list, and it cancels the preview that waits for the file.
    /// </summary>
    private sealed record ListState(string? Cursor, string Folder, int Marked, FolderSortColumn Sort, bool Ascending, bool Searching, bool Loading)
    {
        public static ListState Of(FileListView list) => new(
            list.Current?.FullPath, list.Folder, list.MarkedCount, list.SortColumn, list.SortAscending, list.IsSearching, list.IsLoading);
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
