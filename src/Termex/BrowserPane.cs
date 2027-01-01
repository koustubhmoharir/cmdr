using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>A type of file the list can show. Folders are always shown.</summary>
internal sealed record FileTypeFilter(string Name, Func<FolderEntry, bool> Shows);

/// <summary>
/// What the recent files of a name find are made of (see <see cref="IBrowserHost.RecentFiles"/>): the recent list, the folder the groups are relative to, the
/// home folder, the repository check and the file system checks, and the collapsed folder rows, which the owner keeps for the process.
/// </summary>
/// <param name="Store">The recent list, or null when there is no store: the list is then empty and nothing is saved.</param>
/// <param name="Context">The folder the groups are relative to: the shown document's folder, or the browser's folder. Not empty.</param>
/// <param name="Home">The home folder, shown as <c>~</c>. Not empty.</param>
/// <param name="RepoRootOf">The nearest repository root at or above a folder, or null when there is none.</param>
/// <param name="Exists">Whether a file exists. A file that does not is drawn faint, and Enter on it shows an error.</param>
/// <param name="FolderExists">Whether a folder exists. Enter on a folder that does not shows an error.</param>
/// <param name="Collapsed">The keys of the collapsed folder rows, shared by every pane. The list keeps its collapsed rows in this set, so that a folder stays
/// collapsed for the process.</param>
internal sealed record RecentSession(
    RecentFiles? Store,
    string Context,
    string Home,
    Func<string, string?> RepoRootOf,
    Func<string, bool> Exists,
    Func<string, bool> FolderExists,
    HashSet<string> Collapsed);

/// <summary>
/// One side of the browser tab: the path row, with the status after the path, the folder's list, and the find row while finding. A pane has its
/// own folder, history, marks, search, sort and file type. The browser shows one pane, or two side by side, and decides which one is active.
/// A file's preview takes the place of the list while it shows (see <see cref="FilePreview"/>), and its header takes the place of the path row
/// (see <see cref="PreviewHeader"/>).
/// </summary>
/// <remarks>
/// The path shows the folder again once the user leaves it, and it is read-only while the pane is not the active one, so that the active pane is
/// the one with the clear path. The status counts the entries shown, the marks and the search, and names the file type. The list raises
/// <see cref="Changed"/> after its own changes are shown, so that the browser can follow the folder.
/// The path completes names from the disk once the text has a separator; a text without one suggests the pinned paths of the recent list.
/// <para>
/// The name find (see <see cref="ShowFind"/>) lists the recent files above the names it finds. The list's owner gives those rows (see
/// <see cref="FileListView.GivenSource"/>), from the session of the find, and the header then names the row under the cursor in place of the path. The
/// find ends when it is closed, or when the list ends its session by itself, such as when a folder is opened.
/// </para>
/// </remarks>
internal sealed class BrowserPane : View
{
    // The blank columns between the last folder of the path and the status.
    private const int StatusGap = 2;

    private readonly FileListView _list;
    private readonly TextField _path;
    private readonly PathBreadcrumbs _crumbs = new() { Height = 1 };
    private readonly PathListAutocomplete _completion;
    internal CompletionPopup PathPopup => _completion.Popup;
    private readonly BrowserStatusLabel _status;
    private readonly IApplication _app;
    private object? _gitTimer;
    private string _gitFolder = string.Empty;
    private string? _gitBranch;
    private int _gitGeneration;
    private readonly HashSet<string> _gitPending = new(PathComparison.Comparer);
    private volatile bool _disposed;
    private readonly PreviewHeader _previewHeader;
    private readonly ListFindRow _findRow;
    private TextField _find => _findRow.Field;
    private readonly ContentFindArea _content;
    private readonly FilePreview _preview;
    private readonly FolderNameCache _names = new();
    private bool _wasSearching;
    private bool _isActive;
    private bool _findRowWasVisible;
    private bool _contentWasVisible;
    private ListState? _stateWhenRequested;
    private int _statusWidth = -1;
    private int? _statusColumn;
    private int _listReserve;
    private FileTypeFilter? _fileType;

    // The session of the name find, while it is open, and null otherwise. Its recent files are given to the list again as the find changes.
    private RecentSession? _recent;

    // The number of recent files the list's owner gave last, which the status counts.
    private int _recentFiles;

    // The name find that was asked for before the pane had a folder: a list lists its folder asynchronously, and the find needs the folder. It is shown when the
    // first folder has loaded, and a focus the user moved elsewhere is not taken back.
    private (RecentSession Session, string? Text)? _pendingFind;

    /// <summary>Creates a pane with an empty list. The browser opens a folder in it, and gives the path its text.</summary>
    /// <param name="app">The application.</param>
    /// <param name="columns">The columns after the name of the list.</param>
    /// <param name="readDetails">Reads the details of an entry for the list (see <see cref="FileListView"/>).</param>
    /// <param name="recentStore">Gives the recent list whose pins the list shows and the path suggests (see <see cref="PathListAutocomplete"/>), or null
    /// when there is no store. It is asked at each request, and as the list's rows are drawn.</param>
    public BrowserPane(
        IApplication app,
        IReadOnlyList<FileListColumn> columns,
        Func<FolderEntry, FileDetails> readDetails,
        Func<RecentFiles?> recentStore)
    {
        // The children can take the focus only when this view can, so the pane is focusable as well.
        CanFocus = true;
        _app = app;
        ViewportChanged += (_, _) => UpdateStatus();
        _gitTimer = app.AddTimeout(TimeSpan.FromSeconds(5), () =>
        {
            if (_disposed) return false;
            if (IsActuallyVisible()) RefreshGit();
            return true;
        });
        // The list starts below the locator and separator. A find moves it down further.
        _list = new FileListView(app, columns, readDetails) { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill() };
        _list.GivenSource = GivenRowsOf;
        _list.IsPinned = path => recentStore()?.IsPinned(path) == true;
        _list.Changed += OnListChanged;
        _list.PreviewRequested += OnPreviewRequested;
        _list.LinePreviewRequested += OnLinePreviewRequested;
        _list.UpFromTop += OnListUpFromTop;

        _path = new PathField { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1 };
        // Ctrl+F is the browser's find, so the path leaves it to the browser rather than moving the caret right as the field binds it.
        _path.KeyBindings.Remove(Key.F.WithCtrl);
        _completion = new PathListAutocomplete(_path, this, () => Folder, _names, PathCompletionMode.Locator, () => PinsOf(recentStore()));
        _path.Autocomplete = _completion;
        _crumbs.EditRequested += EditPath;
        _crumbs.Navigate += path =>
        {
            _list.SetFocus();
            if (path != Folder) _list.Open(path);
        };
        _path.HasFocusChanged += (_, e) =>
        {
            // The path shows the folder again once the user leaves it, whatever was typed.
            if (!e.NewValue) PutPath(Folder);
            _crumbs.Visible = _path.Visible && !e.NewValue;
            PlaceStatus();
        };
        TextFieldCopy.SendToTerminal(_path);

        _status = new BrowserStatusLabel { X = 0, Y = 0, Width = 0, Height = 1 };
        _status.MouseEvent += OnStatusMouse;

        // Shown in place of the path and the status while a preview shows or a name find does, so that the row is not taken for the file's first line.
        _previewHeader = new PreviewHeader { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Visible = false };
        _previewHeader.MouseEvent += OnStatusMouse;

        _findRow = new ListFindRow(text => _list.Search(text)) { Y = 2 };

        // Ctrl+B pins the cursor's row, and the name find's field leaves it to the browser rather than moving the caret left as it binds it.
        _find.KeyBindings.Remove(Key.B.WithCtrl);

        // The content find takes the two rows below the path row, in place of the name row. Enter in its fields runs the list's content search.
        _content = new ContentFindArea { X = 0, Y = 2, Width = Dim.Fill(), Height = 2, Visible = false };
        _content.SearchRequested += query => _list.SearchContent(query);
        _content.ListRequested += () => _list.SetFocus();

        // The preview takes the list's place, from the row below the path to the bottom of the pane, and its find bar takes the first preview row.
        _preview = new FilePreview(app) { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill() };
        _preview.Changed += OnPreviewChanged;
        _preview.Shown += OnPreviewShown;
        _preview.Closed += OnPreviewClosed;
        _preview.Notice += message => Notice?.Invoke(message);
        _preview.OpenRequested += OnPreviewOpenRequested;
        _preview.CloseRequested += ClosePreview;

        // The status comes after the crumbs, so that it draws over their blank end, and the completion's popup over both.
        Add(new TabRule { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 }, _path, _previewHeader, _list, _findRow, _content, _preview, _preview.FindBar, _crumbs, _status);
        _completion.AddPopup();
        UpdateStatus();
    }

    /// <summary>Raised after the list's folder, marks, search or status changed, once the pane has shown it. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when the preview shows or closes, so that the browser shows the hints of the pane's state. Raised on the UI thread.</summary>
    public event Action? PreviewChanged;

    /// <summary>Raised with a message that the browser shows, such as the reason a file cannot be previewed. Raised on the UI thread.</summary>
    public event Action<string>? Notice;

    /// <summary>
    /// Raised with the path of a file when Enter opens it from the preview, after the preview is closed, and with the place of the match that the
    /// preview's find has selected (null when there is none). Raised on the UI thread.
    /// </summary>
    public event Action<string, FilePlace?>? PreviewOpenRequested;

    /// <summary>Raised when the status is clicked, to show the file types it names. Not while a preview shows or is read.</summary>
    public event Action? FileTypesRequested;

    /// <summary>
    /// The place of the count, the marks and the filter on the screen, which the file types menu is anchored at: the status's place, or the header's
    /// while the header takes the path row, less the branch and its gap.
    /// </summary>
    internal System.Drawing.Rectangle StatusBounds => CountOf(_previewHeader.Visible ? _previewHeader.StatusBounds : _status.FrameToScreen());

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

    /// <summary>Whether the name find is open, with a preview over it or not.</summary>
    internal bool NameFindOpen => _recent is not null;

    /// <summary>Whether the name find is open with no preview over it: the keys and the header are the find's.</summary>
    internal bool IsNameFind => _recent is not null && !_preview.IsShown;

    /// <summary>Whether the cursor's row is a file that is in the recent files.</summary>
    internal bool CursorInRecent => _recent?.Store is { } store && _list.Current is { IsFolder: false } current
        && store.Files.Any(path => PathComparison.Comparer.Equals(path, current.FullPath));

    // The parts, for the tests and the browser.
    internal TextField PathBox => _path;
    internal TextField FindField => _find;
    internal ListFindRow FindRow => _findRow;
    internal ContentFindArea ContentFind => _content;
    internal Label StatusLabel => _status;
    internal PreviewHeader PreviewHeaderView => _previewHeader;
    internal FilePreview Preview => _preview;

    /// <summary>Shows the list only for the file types the type shows. Null lists all of them.</summary>
    /// <param name="type">The file type.</param>
    public void SetFileType(FileTypeFilter? type)
    {
        _fileType = type;
        _list.Filter = type?.Shows;
        UpdateStatus();
    }

    /// <summary>Makes the path editable and the pane's path clear, or dims the path of a pane that is not the active one.</summary>
    /// <param name="active">Whether the pane is the active one.</param>
    public void SetActive(bool active)
    {
        _isActive = active;
        if (active) RefreshGit();
        _crumbs.ShowPath(_path.Text, active);
        UpdatePathEnabled();
    }

    // The path is editable only in the active pane, and not while a file's preview shows or a name find does, when the header names the file or the row instead.
    private void UpdatePathEnabled() => _path.Enabled = _isActive && !_preview.IsShown && _recent is null;

    /// <summary>Puts the path's text in the field, unless the user is typing in it. The browser calls it when the folder shown may have changed.</summary>
    public void ShowFolderInPath()
    {
        if (_path.HasFocus || _preview.IsShown) return;
        if (_path.Text != Folder)
        {
            PutPath(Folder);
        }
    }

    /// <summary>Sets the path's text, as the browser does before the first folder is shown.</summary>
    /// <param name="text">The text.</param>
    public void SetPathText(string text) => PutPath(text);

    // A path too long for the field shows its end, which tells folders apart.
    private void PutPath(string text)
    {
        _crumbs.ShowPath(text, _isActive);
        _path.Text = text;
        _path.MoveEnd();
        PlaceStatus();
    }

    // A click on the row beside the folders: the path is typed, in this pane.
    private void EditPath()
    {
        if (!_isActive) _list.SetFocus();
        FocusPath();
    }

    /// <summary>
    /// Alt+D or Ctrl+L: the path takes the focus with its text selected, so that a new path replaces the folder. A shown preview closes first, and a name find
    /// closes, since the path is the folder's.
    /// </summary>
    public void FocusPath()
    {
        _pendingFind = null;
        if (_preview.IsShown) ClosePreview();
        if (_recent is not null) CloseFindRow(focusList: false);
        _path.SetFocus();
        _path.SelectAll();
        _completion.ClearSuggestions();
    }

    /// <summary>
    /// Ctrl+F: shows the name find with the recent files of <paramref name="session"/>, or takes the focus back to its field when it is shown. While a
    /// preview shows, it finds in the preview's text. The find's text is kept, so Find in files hands its name text over to the name find. A pane with no
    /// folder yet remembers the find, which is shown when its first folder has loaded.
    /// </summary>
    /// <param name="session">What the recent files are made of, relative to the folder the find is in.</param>
    /// <param name="text">The text the find starts with, or null to keep the text it has.</param>
    public void ShowFind(RecentSession session, string? text = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_preview.IsShown)
        {
            _preview.OpenFind();
            return;
        }

        // A pane that shows no folder yet has nothing to find in, so the find waits for the folder (see OnListChanged).
        if (Folder.Length == 0)
        {
            _pendingFind = (session, text);
            return;
        }

        if (_findRow.Visible && text is null)
        {
            _find.SetFocus();
            return;
        }

        ShowNameFind(session, text, focus: true);
    }

    // Shows the name find: its row replaces the content find, which keeps its own text. The text is set while the row is hidden, so that the search is run
    // once below. The focus goes to the field when asked.
    private void ShowNameFind(RecentSession session, string? text, bool focus)
    {
        _content.Visible = false;
        _contentWasVisible = false;
        _findRow.Visible = false;
        if (text is not null) _find.Text = text;
        _recent = session;
        _list.GivenCollapsed = session.Collapsed;
        _findRow.Visible = true;
        UpdateListLayout();
        if (focus) _find.SetFocus();
        _list.Search(_find.Text);
        UpdateHeaderRow();
    }

    /// <summary>The text of the open name find, or of the open Find in files, when it has a text that is not blank. The Find in files has results shown or a text.</summary>
    /// <returns>The text, and whether it is the Find in files, or null when no open find has text.</returns>
    internal (string Text, bool InFiles)? OpenFindText
    {
        get
        {
            if (_recent is not null && !string.IsNullOrWhiteSpace(_find.Text)) return (_find.Text, false);
            if (!_content.Visible) return null;
            bool searched = _list.IsSearching && _list.SearchMode == FindMode.Content;
            string text = searched ? _list.SearchTerms : _content.SearchText;
            return !searched && string.IsNullOrWhiteSpace(text) ? null : (text, true);
        }
    }

    /// <summary>The text of the Find in files that is searched, or null when it has none that is not blank: the browser's tab label shows it.</summary>
    internal string? SearchedContentText =>
        _list.IsSearching && _list.SearchMode == FindMode.Content && !string.IsNullOrWhiteSpace(_list.SearchTerms) ? _list.SearchTerms : null;

    /// <summary>
    /// Alt+F: shows the content find, or takes the focus back to its text when it is shown. When the area is shown, its text is kept, and a text that is
    /// not empty is searched at once, which replaces a name search; an empty text ends the name search. Typing does not search (see Enter in
    /// <see cref="ContentFindArea"/>). While a preview shows, nothing happens: the preview has its own find.
    /// </summary>
    public void ShowContentFind()
    {
        _pendingFind = null;
        if (_preview.IsShown) return;
        if (_content.Visible)
        {
            _content.FocusText();
            return;
        }

        // The name row gives way with its text kept, as the content find keeps its own. The name find ends, so no owner's rows are shown with the content.
        _recent = null;
        _findRow.Visible = false;
        _content.Visible = true;
        UpdateListLayout();
        _content.FocusText();
        if (_content.SearchText.Length > 0) _list.SearchContent(_content.Query);
        else _list.EndFind();
        UpdateHeaderRow();
    }

    /// <summary>
    /// One step of Esc in this pane, and whether there was one: a read of a preview is cancelled, the preview's find bar closes, then the
    /// preview closes; in a name find the text is cleared, then the find closes; the path restores the folder, the content find closes, the list's typed
    /// prefix is cleared, a load or a running search is cancelled, and the marks are cleared. False when there is nothing to undo.
    /// </summary>
    public bool EscapeStep()
    {
        // A find that waits for its folder is dropped first.
        if (_pendingFind is not null)
        {
            _pendingFind = null;
            return true;
        }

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

        // Before the list's own cancel, which would end the find as a search ends.
        if (_recent is not null)
        {
            _findRow.Escape(() => CloseFindRow(focusList: true));
            return true;
        }

        if (_path.HasFocus)
        {
            PutPath(Folder);
            _list.SetFocus();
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

        if (_list.IsSearching)
        {
            _list.EndFind();
            return true;
        }

        if (_list.MarkedCount > 0)
        {
            _list.ClearMarks();
            return true;
        }

        return false;
    }

    /// <summary>Closes the name find: its text is cleared and the list ends its find, showing the folder again. The focus goes to the list when it was in the row, or when asked.</summary>
    /// <param name="focusList">Whether the focus goes to the list.</param>
    public void CloseFindRow(bool focusList)
    {
        _pendingFind = null;
        bool hadFocus = _find.HasFocus;

        // The row is hidden first, so that clearing its text does not search again, and the find's session is ended by the list.
        _findRow.Visible = false;
        _findRowWasVisible = false;
        _recent = null;
        UpdateListLayout();
        if (_find.Text.Length > 0) _find.Text = string.Empty;
        _list.EndFind();
        UpdateHeaderRow();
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
        _list.EndFind();
        if (focusList || hadFocus) _list.SetFocus();
    }

    /// <summary>
    /// Removes the cursor's file from the recent files, which unpins it too, and saves the list. Nothing happens when the cursor's row is not a recent file.
    /// </summary>
    internal void RemoveCursorFromRecent()
    {
        if (_recent?.Store is not { } store || !CursorInRecent || _list.Current is not { } current) return;
        store.Remove(current.FullPath);
        store.TrySave();
        _list.RefreshGiven();
    }

    /// <summary>
    /// The owner's rows of the name find, which the list asks for as the words, the scope, the hidden folders or the filter change: the recent files
    /// relative to the find's folder, and the header's text. A find in a folder other than this pane's shows only the files under it. Without a session
    /// there are no rows.
    /// </summary>
    private GivenRows GivenRowsOf(GivenRequest request)
    {
        if (_recent is not { } session) return new GivenRows([], string.Empty, string.Empty, string.Empty);

        bool narrowed = !PathComparison.Comparer.Equals(request.Scope, _list.Folder);
        bool Keep(string path, bool isFolder)
        {
            if (request.Hidden.Any(folder => RecentTree.IsUnder(path, folder))) return false;
            if (narrowed && !RecentTree.IsUnder(path, request.Scope)) return false;
            return isFolder || _fileType?.Shows is not { } shows || shows(RecentEntryOf(path, false));
        }

        IReadOnlySet<string> pinned = session.Store?.Pinned ?? new HashSet<string>();
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(
            session.Store?.Files ?? [],
            session.Context,
            session.RepoRootOf,
            session.Exists,
            session.FolderExists,
            pinned,
            session.Home,
            request.Terms,
            Keep);
        IReadOnlyList<GivenRow> rows = RecentRows.Build(groups, RecentEntryOf);
        _recentFiles = rows.Count(row => !row.IsDirectory);
        return new GivenRows(rows, "Found in ", RecentTree.ShortenHome(request.Scope, session.Home), "No recent files.");
    }

    // The pinned paths of the recent list, for the path's suggestions. A pin that is one of the recent files is a file, and any other is a folder (see
    // RecentFiles). The disk is not checked.
    private static IEnumerable<PinnedPath> PinsOf(RecentFiles? store)
    {
        if (store is null) return [];
        var files = store.Files.ToHashSet(PathComparison.Comparer);
        return store.Pinned.Select(pin => new PinnedPath(pin, !files.Contains(pin)));
    }

    /// <summary>Reads the folder again, keeping the selection, and the shown file again when it changed on disk, or closes its preview when it is gone. The browser calls it when its tab is shown again.</summary>
    public void Reread()
    {
        _list.Refresh();
        RefreshGit();
        _preview.CheckDisk();
    }

    // A click on the status, the label or the header's part of it. The branch and the gap after it edit the path, as a click after the last folder does.
    // The count, the marks and the filter open the file types. In a pane that is not the active one, the list takes the focus first, which makes the
    // pane active. In the header a click on the branch is left to the pane, as one on the header's path is. Other clicks, and any while a preview
    // shows or is read, are left to the pane.
    private void OnStatusMouse(object? sender, Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || _preview.IsShown || _preview.IsPending) return;
        bool inHeader = sender == _previewHeader;
        System.Drawing.Rectangle status = inHeader ? _previewHeader.StatusBounds : _status.FrameToScreen();
        if (inHeader && !status.Contains(mouse.ScreenPosition)) return;
        if (!CountOf(status).Contains(mouse.ScreenPosition))
        {
            if (inHeader) return;
            mouse.Handled = true;
            EditPath();
            return;
        }

        mouse.Handled = true;
        if (!HasFocus) _list.SetFocus();
        FileTypesRequested?.Invoke();
    }

    // The part of a status's place after its branch and the gap, which a header may have cut shorter than the branch.
    private System.Drawing.Rectangle CountOf(System.Drawing.Rectangle status)
    {
        int branch = Math.Min(_status.Status.BranchColumns, status.Width);
        return new System.Drawing.Rectangle(status.X + branch, status.Y, status.Width - branch, status.Height);
    }

    /// <summary>
    /// A click that no part of the pane used, such as on the dimmed path or right of the status, gives the list the focus, so that a click anywhere
    /// makes the pane the active one.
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

        // The find that waited for the first folder is shown once that folder has loaded.
        if (_pendingFind is { } pending && Folder.Length > 0 && !_list.IsLoading)
        {
            _pendingFind = null;
            ShowNameFind(pending.Session, pending.Text, focus: HasFocus);
        }

        bool searchEnded = _wasSearching && !_list.IsSearching;
        _wasSearching = _list.IsSearching;

        // While a preview shows, its rows are hidden and only remembered, so a search that ends then closes the remembered row too. Otherwise the
        // preview's close would bring the row back with its text over the plain listing.
        if (searchEnded && (_findRow.Visible || _findRowWasVisible)) CloseFindRow(focusList: false);
        if (searchEnded && (_content.Visible || _contentWasVisible) && _content.SearchText.Length > 0) CloseContentFind(focusList: false);
        if (_gitFolder != Folder) RefreshGit();
        ShowFolderInPath();
        UpdateStatus();
        Changed?.Invoke();
    }

    // Up on the first row takes the focus to the field above the list: the name find's field, or the content find's field that had the focus last. The
    // field keeps its text and its caret, and loses the selection that a field takes when the keyboard gives it the focus, so typing goes on the text.
    private void OnListUpFromTop()
    {
        TextField? field = _findRow.Visible ? _find : _content.Visible ? _content.LastFocusedField : null;
        if (field is null)
        {
            return;
        }

        ListFindRow.ResumeEditing(field);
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

    // The preview is closed: the list is back with its state, and has the focus. The path row is the path field again, or the header of the name find.
    private void OnPreviewClosed()
    {
        _findRow.Visible = _findRowWasVisible;
        _content.Visible = _contentWasVisible;
        _findRowWasVisible = false;
        _contentWasVisible = false;
        _list.Visible = true;
        PutPath(Folder);
        UpdateHeaderRow();
        _list.SetFocus();
        PreviewChanged?.Invoke();
    }

    // The path row, or the header that takes its place: while a preview shows, which names its file, and while the name find is open, which names the row
    // under the cursor. The find row shows in the name find and the content find, and the name find's rows are the list's.
    private void UpdateHeaderRow()
    {
        bool header = _preview.IsShown || _recent is not null;
        _path.Visible = !header;
        _crumbs.Visible = !header && !_path.HasFocus;
        _status.Visible = !header;
        _previewHeader.Visible = header;
        UpdateListLayout();
        UpdatePathEnabled();
        UpdateStatus();
    }

    private void OnPreviewChanged()
    {
        UpdateStatus();
        PreviewChanged?.Invoke();
    }

    // Enter in the preview: the preview is closed, as the list closes a file it opens, and the file goes to the host, at the match when there is one.
    private void OnPreviewOpenRequested(string path, FilePlace? place)
    {
        ClosePreview();
        PreviewOpenRequested?.Invoke(path, place);
    }

    /// <summary>Closes the shown preview, and the list is back with the focus. Does nothing when no preview shows.</summary>
    public void ClosePreview() => _preview.Close();

    // The entry of a path in the rows of the name find, read from the disk as a listing reads it. A path that does not exist has an entry with no size
    // or time.
    internal static FolderEntry RecentEntryOf(string path, bool isFolder) => FolderListing.WithDetails(
        new FolderEntry(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path, isFolder, false, null, null));

    // The status in the path row: the branch, then loading, the search, or the count, then the marks and the type filter. The path field gets the width
    // that is left. While the header of the name find shows, the status is the header's.
    private void UpdateStatus()
    {
        var (body, filter) = StatusText();
        BrowserStatus status = BrowserStatus.Of(body, filter, _gitBranch, Viewport.Width);
        int width = TextWidth.Columns(status.Full);
        if (width != _statusWidth)
        {
            _statusWidth = width;
            _status.Width = width;
            _path.Width = _crumbs.Width = Dim.Fill(width == 0 ? 1 : width + 1);
        }

        _status.Status = status;
        PlaceStatus();

        // While the preview shows, the header carries the same status and the file's path. In the name find it names the row under the cursor.
        if (_preview.IsShown)
        {
            string path = _preview.FilePath ?? string.Empty;
            if (_preview.LinkTarget is { } target) _previewHeader.Set(target, isFolder: false, status, path);
            else _previewHeader.Set(path, isFolder: false, status);
        }
        else if (_recent is not null) _previewHeader.Set(_list.Current?.FullPath ?? string.Empty, _list.Current?.IsFolder ?? false, status);
    }

    // The status follows the last folder of the path. While the path is typed it is at the right edge, since the completion's border is drawn after the
    // caret and would cut it. A row too narrow for the place after the folders has it at the right edge too.
    private void PlaceStatus()
    {
        int right = Viewport.Width - _statusWidth;
        int column = _crumbs.Visible ? Math.Min(_crumbs.ContentEnd(right - 1) + StatusGap, right) : right;

        // The breadcrumbs reach under and beyond the status, where a click is not the path's.
        _crumbs.ClickEnd = column;
        if (column == _statusColumn) return;
        _statusColumn = column;
        _status.X = column;
    }

    // The status without the branch: the text, and the name of the file type filter that ends it, or an empty name.
    private (string Body, string Filter) StatusText()
    {
        if (_preview.IsPending || _preview.IsShown) return (_preview.StatusText(), string.Empty);

        // An empty find has no words, so its status counts the recent files alone.
        if (_recent is not null && _list.SearchTerms.Length == 0)
        {
            return WithFilter(_recentFiles == 1 ? "Recent, 1 file" : $"Recent, {_recentFiles.ToString("N0", CultureInfo.InvariantCulture)} files");
        }

        if (_list.IsLoading) return ("Reading…", string.Empty);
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
            if (_recent is not null && _recentFiles > 0) parts.Add($"{_recentFiles.ToString("N0", CultureInfo.InvariantCulture)} recent");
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
        return WithFilter(string.Join(", ", parts));
    }

    private (string Body, string Filter) WithFilter(string counts) =>
        _fileType is { } type ? (counts + ", ", type.Name) : (counts, string.Empty);

    // The counts of a content search: the matching lines and the files that the list keeps. One is said in the singular.
    private string ContentCounts()
    {
        int lines = _list.MatchCount;
        int files = _list.ContentFileCount;
        return $"{lines.ToString("N0", CultureInfo.InvariantCulture)} {(lines == 1 ? "line" : "lines")} in "
            + $"{files.ToString("N0", CultureInfo.InvariantCulture)} {(files == 1 ? "file" : "files")}";
    }

    // The list starts below the find row, when it is shown: one row for the name find, two for the content find. Both are directly below the path row, so
    // the list's top moves with them and its height is the rest of the pane. The hints are the browser's.
    private void UpdateListLayout()
    {
        int reserve = _content.Visible ? 2 : _findRow.Visible ? 1 : 0;
        if (reserve == _listReserve) return;
        _listReserve = reserve;
        _list.Y = 2 + reserve;
        _list.Height = Dim.Fill();
    }

    private bool IsActuallyVisible()
    {
        for (View? view = this; view is not null; view = view.SuperView)
            if (!view.Visible) return false;
        return true;
    }

    internal void RefreshGit()
    {
        string folder = Folder;
        if (_gitFolder != folder)
        {
            _gitFolder = folder;
            _gitBranch = null;
            _gitGeneration++;
            UpdateStatus();
        }
        if (folder.Length == 0 || _disposed || !_gitPending.Add(folder)) return;
        int generation = _gitGeneration;
        _ = Task.Run(() => BrowserGitMetadata.Branch(folder)).ContinueWith(task =>
        {
            if (_disposed) return;
            _app.Invoke(() =>
            {
                _gitPending.Remove(folder);
                if (_disposed || !task.IsCompletedSuccessfully || !PathComparison.Comparer.Equals(Folder, folder)) return;
                // A quick trip away and back may have reused the pending read. Fetch a fresh HEAD.
                if (generation != _gitGeneration) { RefreshGit(); return; }
                if (_gitBranch == task.Result) return;
                _gitBranch = task.Result;
                UpdateStatus();
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            _gitGeneration++;
            if (_gitTimer is not null) { _app.RemoveTimeout(_gitTimer); _gitTimer = null; }
        }
        base.Dispose(disposing);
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
}
