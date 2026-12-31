using System.Globalization;
using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.FileServices;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Point = System.Drawing.Point;

namespace Shared.Tui.Files;

/// <summary>
/// One folder as a list with columns: the name, then the columns given (by default size and modified time). It keeps a history of the
/// folders it has shown, the marks of the entries, and a search below the folder. It knows nothing about tabs, documents, dialogs or file
/// operations: the owner reacts through its events and calls its methods.
/// </summary>
/// <remarks>
/// <para>
/// <b>Loading.</b> A folder is read on the thread pool. The view waits for the read up to a short grace period and applies it at once when it
/// is done, so an ordinary folder appears straight away. A slower read is applied later, on the UI thread, with <see cref="IsLoading"/> true
/// meanwhile. Until a result is applied the folder, its entries and the cursor stay as they were, and Enter, Right and the marks do nothing;
/// moving the cursor, Back, Up and Cancel still work. A newer load supersedes an older one, and a superseded, cancelled or late result after
/// <see cref="Dispose(bool)"/> is never applied.
/// </para>
/// <para>
/// <b>Selection memory.</b> For the life of the view each folder remembers its cursor entry, its row and its scroll offset, when the view leaves
/// it or starts a search in it. Showing a folder again selects the explicitly named entry, else the remembered one (or the remembered row when
/// the entry is gone), else the child the view came up from, else the first row.
/// </para>
/// <para>
/// <b>Search.</b> The search runs below the folder on the thread pool and its results are published on the UI thread at most every publish
/// interval, and at the end. While the cursor has not moved it stays on the first match; once the user moves it, it follows its row. The
/// results are shown grouped by folder (see <see cref="FindRows"/>), below the rows the owner gives a name find (see <see cref="GivenSource"/>).
/// A find session keeps the folders it has searched, the folders hidden from it and the directory rows collapsed until the find ends (see the find
/// partial, <c>FileListView.Find.cs</c>).
/// </para>
/// <para>
/// <b>Type-ahead.</b> Typed characters make a prefix that the cursor jumps by (see <see cref="NameTypeAhead"/>), and the rows whose names start with
/// it show those characters as matched ones. The prefix lives while the cursor's row matches it, which is checked whenever the cursor or the rows
/// change. Marking, opening, a change of folder, the start and the end of a find and the loss of the focus end it too, as does
/// <see cref="Cancel"/>. A name find has none, as the letters are its owner's.
/// </para>
/// </remarks>
public sealed partial class FileListView : View
{
    private static readonly System.IO.Abstractions.FileSystem Files = new();
    private static readonly Color LightGray = new(0xD0, 0xD0, 0xD0);
    private static readonly TimeSpan DefaultGrace = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan DefaultPublishInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultSearchDelay = TimeSpan.FromMilliseconds(150);

    // The room added to the widest name on the screen, in columns, so that a name a little longer than those seen does not move the columns.
    private const int NameMargin = 8;

    private readonly IApplication _app;
    private IReadOnlyList<FileListColumn> _columns;
    private readonly Func<string, CancellationToken, FolderContents> _read;

    // The source of the folders, when they are not on the disk. Null for the disk: the list then reads and searches the file system.
    private readonly FileListSource? _source;
    private readonly Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun> _searchFunction;
    private readonly Func<string, ContentQuery, IReadOnlyList<string>, (ContentSearchRun? Run, string? Error)> _contentSearchFunction;
    private readonly Action<Action> _post;
    private readonly TimeSpan _grace;
    private readonly TimeSpan _publishInterval;
    private readonly TimeSpan _searchDelay;
    private readonly FileSystemIconProvider _icons = new() { UseNerdIcons = NerdFontDetector.Detect() };
    private readonly FolderHistory _history = new();
    private readonly Dictionary<string, Memo> _memos = new(PathComparison.Comparer);
    private readonly HashSet<string> _marks = new(PathComparison.Comparer);
    private readonly NameTypeAhead _typeAhead = new();
    private readonly RowsView _rows;

    private IDriver? _subscribedDriver;
    private bool _disposed;
    private Func<FolderEntry, bool>? _filter;

    // The folder as it was read (or as the search found it), before the filter and the sort; and what is shown of it.
    private IReadOnlyList<FolderEntry> _raw = [];
    private FolderEntry?[] _entries = [];
    private int[] _widest = [];
    private bool[] _present = [];

    // The search results as they were found, best first; the rows they are listed as, all of them; and the rows shown, which leave out those below
    // a collapsed folder (see FindRows). A plain listing has one row per entry, and _shown is parallel to _entries.
    private IReadOnlyList<FolderSearchResult> _results = [];
    private IReadOnlyList<FindRow> _listed = [];
    private FindRow[] _shown = [];

    // The find session: the directory rows collapsed in the results (with their header), and in the owner's rows of a find with words; the folders left out
    // of the search; and the folders searched in order, with the one searched now. The owner's rows last given are listed above the results (see GivenSource).
    private readonly HashSet<string> _collapsed = new(PathComparison.Comparer);
    private readonly HashSet<string> _givenCollapsed = new(PathComparison.Comparer);
    private readonly List<string> _excluded = [];
    private readonly List<string> _scopes = [];
    private int _scopeIndex;
    private GivenRows? _given;

    // The width the name region is kept at, gutter included, with its margin: zero until the rows have been fitted. See FitName.
    private int _nameWanted;

    // Set while the rows are put in place, so that the scroll they go through does not fit the names of a position the list does not keep.
    private bool _holdFit;
    private int _cursor;
    private FolderSortColumn _sortColumn = FolderSortColumn.Name;
    private bool _sortAscending = true;
    private string? _launchFolder;

    // The load in progress: its sequence number (a result is applied only when it is still the latest), and its cancellation.
    private int _loadSeq;
    private CancellationTokenSource? _loadCts;

    // The search: its sequence number, its cancellation, whether it still runs, and whether the cursor stays on its entry as results arrive (the
    // user moved it, or the search is a repeat) or on the first row.
    private int _searchSeq;
    private CancellationTokenSource? _searchCts;
    private FolderSearchRun? _searchRun;
    private bool _searchRunning;
    private bool _searchKeepsCursor;

    // The content search of a find session: the files it has found, as the rows show them, and the width of the line numbers of the line rows shown.
    private IReadOnlyList<ContentFileMatch> _contentFiles = [];
    private int _lineNumberWidth;

    // The delayed start of a search, while the user types: the timer, and the sequence number that a start must still match to run (see CancelSearchWorker).
    private Timer? _searchDelayTimer;
    private int _searchDelaySeq;

    // The run of a Shift selection: the row it started on, and the marks it started with.
    private (int Anchor, HashSet<string> Base)? _run;

    /// <summary>Creates a list of the standard columns, which reads folders with <see cref="FolderListing"/> and searches with <see cref="FolderSearch"/>.</summary>
    /// <param name="app">The application the list runs in. Its driver supplies the terminal's default colours and its UI thread the results.</param>
    /// <param name="columns">The columns after the name. Null shows the standard columns (size and modified time).</param>
    /// <param name="readDetails">
    /// Reads the details of an entry (see <see cref="FileDetailsReader"/>). The details of the entries shown are read after they are shown, on the
    /// thread pool. Null shows no details.
    /// </param>
    public FileListView(IApplication app, IReadOnlyList<FileListColumn>? columns = null, Func<FolderEntry, FileDetails>? readDetails = null)
        : this(app, columns, null, null, null, null, null, null, readDetails)
    {
    }

    /// <summary>
    /// Creates a list of the folders of a source that are not on the disk (see <see cref="FileListSource"/>). The list starts at the source's root, and
    /// it never leaves the root, nor reads or searches the disk.
    /// </summary>
    /// <param name="app">The application the list runs in.</param>
    /// <param name="source">The folders the list shows.</param>
    /// <param name="columns">The columns after the name, or null for the standard ones.</param>
    /// <param name="readDetails">Reads the details of an entry for the list. Null shows no details.</param>
    public FileListView(IApplication app, FileListSource source, IReadOnlyList<FileListColumn>? columns = null, Func<FolderEntry, FileDetails>? readDetails = null)
        : this(app, columns, null, null, null, null, null, null, readDetails, null, null, source)
    {
        ArgumentNullException.ThrowIfNull(source);
    }

    /// <summary>The constructor the tests use to replace the file system, the posting to the UI thread, and the timing.</summary>
    /// <param name="app">The application the list runs in.</param>
    /// <param name="columns">The columns after the name, or null for the standard ones.</param>
    /// <param name="read">Reads a folder. Null reads the disk with <see cref="FolderListing.Read"/>.</param>
    /// <param name="search">Starts a search below a folder for the words, with the filter. Null starts it with <see cref="FolderSearch.Start"/>.</param>
    /// <param name="post">Runs an action on the UI thread. Null invokes it on the application's UI thread.</param>
    /// <param name="grace">How long the UI waits for a read before it returns. Null uses 50 ms.</param>
    /// <param name="publishInterval">How often search results are published. Null uses 250 ms.</param>
    /// <param name="clock">The clock for the ages of entries. Null uses the local time.</param>
    /// <param name="readDetails">The reader of the details of an entry. Null shows no details.</param>
    /// <param name="searchDelay">
    /// How long the typing of words must pause before a search starts. Null uses 150 ms; zero starts the search at once.
    /// </param>
    /// <param name="contentSearch">
    /// Starts a content search below a folder for the query, excluding the folders given, and returns its run or the error. Null starts it with
    /// <see cref="ContentSearch.Start"/>.
    /// </param>
    /// <param name="source">The folders the list shows instead of the disk, or null for the disk (see <see cref="FileListSource"/>).</param>
    internal FileListView(
        IApplication app,
        IReadOnlyList<FileListColumn>? columns,
        Func<string, CancellationToken, FolderContents>? read,
        Func<string, string, IReadOnlyList<string>, Func<FolderEntry, bool>?, FolderSearchRun>? search,
        Action<Action>? post,
        TimeSpan? grace,
        TimeSpan? publishInterval,
        Func<DateTime>? clock,
        Func<FolderEntry, FileDetails>? readDetails = null,
        TimeSpan? searchDelay = null,
        Func<string, ContentQuery, IReadOnlyList<string>, (ContentSearchRun? Run, string? Error)>? contentSearch = null,
        FileListSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        _source = source;
        _columns = columns ?? FileListColumns.Standard(clock ?? (() => DateTime.Now));
        _readDetails = readDetails;
        Measure();
        _read = read ?? ((folder, cancellation) => source is null ? FolderListing.Read(folder, cancellation) : source.Read(folder, cancellation));
        _searchFunction = search ?? ((folder, terms, excluded, filter) => source is null
            ? FolderSearch.Start(folder, terms, new FolderSearchOptions { Filter = filter, ExcludedFolders = excluded, Source = CandidateSources.ForSearch() })
            : FolderSearch.Start(folder, terms, new FolderSearchOptions { Filter = filter, ExcludedFolders = excluded, Source = source.Search, ReadDetails = entry => entry }));
        _contentSearchFunction = contentSearch ?? ((folder, query, excluded) => StartContentSearch(folder, query, excluded));
        _post = post ?? (action => _app.Invoke(action));
        _grace = grace ?? DefaultGrace;
        _publishInterval = publishInterval ?? DefaultPublishInterval;
        _searchDelay = searchDelay ?? DefaultSearchDelay;

        CanFocus = true;
        _rows = new RowsView(this)
        {
            X = 0,
            Y = 1,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            ViewportSettings = ViewportSettingsFlags.HasVerticalScrollBar,
        };
        Add(_rows);
        _rows.SetContentHeight(0);

        // The driver, and so the terminal's default colours, is known once the view is initialized in the application.
        Initialized += (_, _) => Subscribe();
    }

    /// <summary>Raised when any of the state of the list changed. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>Raised when Enter or a double click is used on a file. The list does not open files itself.</summary>
    public event Action<FolderEntry>? FileActivated;

    /// <summary>
    /// Raised when Enter or a double click is used on a folder row, or a header, of an empty find (see <see cref="Search"/>). The owner decides what to
    /// show: the list does not open the folder itself, and does not narrow a search to it, since an empty find runs none.
    /// </summary>
    public event Action<FolderEntry>? FolderActivated;

    /// <summary>
    /// Raised when Right is pressed on a file that the cursor is on, while no folder is loading. The owner decides what to show of the file; the
    /// list does nothing else with the key.
    /// </summary>
    public event Action<FolderEntry>? PreviewRequested;

    /// <summary>
    /// Raised when Right is pressed on a line row of a content search. The owner shows the file with the line's match under the cursor. The list
    /// does nothing else with the key.
    /// </summary>
    public event Action<FolderEntry, ContentLine>? LinePreviewRequested;

    /// <summary>
    /// Raised when Up is pressed on the first row, or with no rows, in any mode. The owner may move the focus to a field above the list, such as a find's.
    /// The list handles the key as it does otherwise: the cursor stays on the first row.
    /// </summary>
    public event Action? UpFromTop;

    /// <summary>
    /// Raised when Enter or a double click is used on a line row of a content search, and the list does not open files itself. A file row raises
    /// <see cref="FileActivated"/> instead.
    /// </summary>
    public event Action<FolderEntry, ContentLine>? LineActivated;

    /// <summary>
    /// Raised when the context key (<see cref="PopoverMenu.DefaultKey"/>, F10) is pressed, and on a right click. The point is on the screen:
    /// the cursor row's name for a key, the clicked row, or the click itself on blank space when <see cref="BlankContextRequested"/> has no handler.
    /// </summary>
    public event Action<Point>? ContextRequested;

    /// <summary>
    /// Raised on a right click on blank space, below the rows, with the point of the click on the screen. It changes neither the cursor nor the
    /// marks. While it has no handler, <see cref="ContextRequested"/> is raised instead.
    /// </summary>
    public event Action<Point>? BlankContextRequested;

    /// <summary>
    /// Raised on a right click on the header of a column that has a <see cref="FileListColumn.Menu"/>, and on the Name header, which asks for
    /// <see cref="FileListColumnMenu.Sort"/>, except in a name find, whose rows are not sorted. The rectangle is the header cell's on the screen (see
    /// <see cref="HeaderBounds"/>), so the owner can open the menu beside it. A right click elsewhere on the header does nothing.
    /// </summary>
    public event Action<FileListColumnMenu, System.Drawing.Rectangle>? HeaderContextRequested;

    /// <summary>Raised with a message for the user, such as that a folder is unavailable and another one is shown.</summary>
    public event Action<string>? Notice;

    /// <summary>The typed prefix (see <see cref="NameTypeAhead"/>), or empty while there is none.</summary>
    internal string TypedPrefix => _typeAhead.Prefix;

    /// <summary>The folder shown, as a full path. Empty until a folder is opened.</summary>
    public string Folder { get; private set; } = string.Empty;

    /// <summary>
    /// The entries of the last listing of <see cref="Folder"/> as it was read, before the filter and the sort. They stay during a find, whose rows are its
    /// results. Their details may be unread.
    /// </summary>
    public IReadOnlyList<FolderEntry> FolderEntries { get; private set; } = [];

    /// <summary>
    /// The entries of the rows shown, after the filter and the sort, one per row, so that a row's index is its entry's. While searching the rows are the
    /// owner's rows, then with words a header and the results grouped by folder (see <see cref="FindRows"/>), which include a directory row for each folder
    /// with results, and leave out the rows below a collapsed one. A header's entry is its folder, and it is null for a header with no folder.
    /// </summary>
    public IReadOnlyList<FolderEntry?> Entries => _entries;

    /// <summary>The entry under the cursor, or null when no row is shown.</summary>
    public FolderEntry? Current => _cursor >= 0 && _cursor < _entries.Length ? _entries[_cursor] : null;

    /// <summary>
    /// The entries to act on: the marked ones in the order listed, including those under a collapsed folder, without a header. When nothing is marked,
    /// the cursor's entry alone, or none when the cursor is on a header or no row is shown.
    /// </summary>
    public IReadOnlyList<FolderEntry> Selected
    {
        get
        {
            if (_marks.Count == 0)
            {
                return Current is { } current && !_shown[_cursor].IsHeader ? [current] : [];
            }

            // A file's line rows stand for the file, so each file is listed once, at its first row.
            return _listed
                .Where(IsMarked)
                .Select(row => row.Entry)
                .OfType<FolderEntry>()
                .DistinctBy(entry => entry.FullPath, PathComparison.Comparer)
                .ToArray();
        }
    }

    /// <summary>
    /// Whether entries can be marked, by key or by click. False for a list that picks one entry: the marking keys are left unused, and Shift only
    /// moves the cursor.
    /// </summary>
    public bool CanMark { get; init; } = true;

    /// <summary>The number of marked entries.</summary>
    public int MarkedCount => _marks.Count;

    /// <summary>The message for a folder that could not be read, or null. It is shown in the list when there are no rows.</summary>
    public string? Error { get; private set; }

    /// <summary>True while a folder is being read and its result is not applied yet.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>The words of the search shown, running or finished, or empty when the folder is listed. In a content search, the text searched for.</summary>
    public string SearchTerms { get; private set; } = string.Empty;

    /// <summary>
    /// The mode of the find session: the names, with the owner's rows (<see cref="FindMode.Name"/>), or the content of the files
    /// (<see cref="FindMode.Content"/>). It is a name search when no find session runs.
    /// </summary>
    public FindMode SearchMode { get; private set; } = FindMode.Name;

    /// <summary>The query of the content search shown, or null outside a content search (see <see cref="SearchContent"/>).</summary>
    public ContentQuery? ContentQuery { get; private set; }

    /// <summary>
    /// The state of the content search shown at its last applied snapshot: the files, the counts and whether it has finished. Null outside a content
    /// search.
    /// </summary>
    public ContentSearchSnapshot? ContentStatus { get; private set; }

    /// <summary>True from the start of a search until a folder is listed again. It stays true when the search has finished.</summary>
    public bool IsSearching { get; private set; }

    /// <summary>True while the search shown is still looking for results.</summary>
    public bool IsSearchRunning => IsSearching && _searchRunning;

    /// <summary>The number of matches of the search shown, whether or not their folder is collapsed. Directory rows are not counted apart from the matches.</summary>
    public int MatchCount { get; private set; }

    /// <summary>
    /// The number of files a content search lists: those with matching lines, less those in hidden folders and those the filter refuses. Zero
    /// outside a content search.
    /// </summary>
    public int ContentFileCount { get; private set; }

    /// <summary>The screen area of the cursor's row, to open a menu beside it, or null when the row is not on the screen.</summary>
    public System.Drawing.Rectangle? CursorBounds
    {
        get
        {
            int y = _cursor - _rows.Viewport.Y;
            if (Current is null || y < 0 || y >= _rows.Viewport.Height)
            {
                return null;
            }

            return new System.Drawing.Rectangle(_rows.ViewportToScreen(new Point(0, y)), new System.Drawing.Size(_rows.Viewport.Width, 1));
        }
    }

    /// <summary>True when more matches exist than the search keeps (see <see cref="FolderSearchSnapshot.Truncated"/>).</summary>
    public bool IsSearchTruncated { get; private set; }

    /// <summary>
    /// Where the candidates of the current search come from, such as <c>via Everything</c>, or null when the folder walk supplies them. The
    /// browser shows it in the status while a search runs.
    /// </summary>
    public string? SearchSourceNote => _searchRun?.SourceNote;

    /// <summary>
    /// The folder the search runs in: the folder shown, or the folder a directory row narrowed the search to (see <see cref="Narrow"/>). It is the
    /// folder shown when no search runs.
    /// </summary>
    public string SearchScope => IsSearching && _scopes.Count > 0 ? _scopes[_scopeIndex] : Folder;

    /// <summary>True while a search can go back to the folder it searched before the one shown (see <see cref="ScopeBack"/>).</summary>
    public bool CanScopeBack => IsSearching && _scopeIndex > 0;

    /// <summary>True while a search can go forward to a folder it searched before (see <see cref="ScopeForward"/>).</summary>
    public bool CanScopeForward => IsSearching && _scopeIndex + 1 < _scopes.Count;

    /// <summary>The column the entries are sorted by.</summary>
    public FolderSortColumn SortColumn => _sortColumn;

    /// <summary>Whether the sort is ascending. Folders always come first.</summary>
    public bool SortAscending => _sortAscending;

    /// <summary>True when there is a folder to go back to. Back with no history goes up instead.</summary>
    public bool CanGoBack => _history.PeekBack is not null;

    /// <summary>True when there is a folder to go forward to.</summary>
    public bool CanGoForward => _history.PeekForward is not null;

    /// <summary>Whether the icons are Nerd Font glyphs. Defaults to <see cref="NerdFontDetector.Detect"/>.</summary>
    public bool UseNerdIcons
    {
        get => _icons.UseNerdIcons;
        set
        {
            if (_icons.UseNerdIcons == value)
            {
                return;
            }

            _icons.UseNerdIcons = value;
            FitName();
            Redraw();
        }
    }

    /// <summary>
    /// The screen rectangle of the header cell of the column with the menu, or null when that column is not shown, or in a content search, which
    /// has no header. Its width is the column's width, and it is one row high. The sort menu's cell is the Name header's, which is always shown
    /// when there is a header.
    /// </summary>
    /// <param name="menu">The menu of the column.</param>
    public System.Drawing.Rectangle? HeaderBounds(FileListColumnMenu menu)
    {
        if (menu == FileListColumnMenu.Sort)
        {
            return RowsTop == 0 ? null : HeaderCell(0, LayoutFor(_rows.Viewport.Width).NameWidth);
        }

        foreach (FileListLayout.Shown shown in LayoutFor(_rows.Viewport.Width).Columns)
        {
            if (_columns[shown.Index].Menu == menu)
            {
                return HeaderCell(shown);
            }
        }

        return null;
    }

    /// <summary>
    /// Replaces the columns after the name. The cursor, the marks, the scroll, the sort and the width the name is kept at stay; the columns are
    /// measured again and the list is redrawn.
    /// </summary>
    /// <param name="columns">The columns, in order after the name.</param>
    public void SetColumns(IReadOnlyList<FileListColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (_disposed)
        {
            return;
        }

        _columns = columns;
        Measure();
        Notify();
    }

    /// <summary>
    /// Decides which entries are listed. The cursor stays on its entry when it is still listed, else goes to the first row. While searching, the
    /// search runs again with the filter, and the owner's rows are asked for again (see <see cref="GivenSource"/>), which the filter does not apply to.
    /// </summary>
    public Func<FolderEntry, bool>? Filter
    {
        get => _filter;
        set
        {
            if (ReferenceEquals(_filter, value))
            {
                return;
            }

            _filter = value;
            if (_disposed)
            {
                return;
            }

            if (IsSearching)
            {
                RepeatSearch(CursorKey, _cursor);
            }
            else
            {
                Reapply();
            }

            Notify();
        }
    }

    /// <summary>
    /// Shows a folder. It is recorded in the history when it differs from the folder shown. A folder that does not exist shows the nearest
    /// folder that can be read, and <see cref="Notice"/> says so. A folder that cannot be read is shown empty, with <see cref="Error"/>.
    /// </summary>
    /// <param name="folder">The folder to show.</param>
    /// <param name="select">The name of the entry to put the cursor on, or null to use the selection memory.</param>
    public void Open(string folder, string? select = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (_disposed)
        {
            return;
        }

        StartLoad(folder, Nav.Visit, select);
    }

    /// <summary>Shows the folder of a path, with the path's entry selected.</summary>
    /// <param name="path">A file or a folder. Its parent folder is shown, with the entry selected; a root has no parent and is shown as it is.</param>
    public void Reveal(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_disposed)
        {
            return;
        }

        string trimmed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string? parent = Path.GetDirectoryName(trimmed);
        if (parent is null)
        {
            Open(trimmed);
        }
        else
        {
            Open(parent, Path.GetFileName(trimmed));
        }
    }

    /// <summary>Shows the folder above the one shown. Does nothing at a root.</summary>
    public void Up()
    {
        if (_disposed || Folder.Length == 0)
        {
            return;
        }

        // A source's root is the top: the folder above it is not in the source.
        if (_source is not null && SameFolder(Folder, _source.Root))
        {
            return;
        }

        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Folder));
        if (parent is not null)
        {
            StartLoad(parent, Nav.Visit, null);
        }
    }

    /// <summary>Goes back to the folder shown before this one. With no history, goes up.</summary>
    public void Back()
    {
        if (_disposed || Folder.Length == 0)
        {
            return;
        }

        if (_history.PeekBack is { } target)
        {
            StartLoad(target, Nav.Back, null);
            return;
        }

        Up();
    }

    /// <summary>Goes forward again after a <see cref="Back"/>.</summary>
    public void Forward()
    {
        if (_disposed || Folder.Length == 0)
        {
            return;
        }

        if (_history.PeekForward is { } target)
        {
            StartLoad(target, Nav.Forward, null);
        }
    }

    /// <summary>
    /// Reads the folder again. The cursor stays on its entry when it is still listed; else it goes to the row it was on, clamped. While searching,
    /// the search runs again and keeps the cursor's row when it is found again, and the owner's rows are asked for again (see
    /// <see cref="GivenSource"/>).
    /// </summary>
    public void Refresh()
    {
        if (_disposed || Folder.Length == 0)
        {
            return;
        }

        if (IsSearching)
        {
            RepeatSearch(CursorKey, _cursor);

            // The results found again keep the details they had, so those are read again here, after the search has ended the earlier reads.
            QueueDetails(again: true);
            Notify();
            return;
        }

        StartLoad(Folder, Nav.Refresh, null);
    }

    /// <summary>
    /// Sorts the entries. The cursor stays on its entry, else goes to the first row. Folders always come first. A name find keeps the order of its
    /// rows, the owner's and the results', so the sort does nothing there.
    /// </summary>
    /// <param name="column">The column to sort by.</param>
    /// <param name="ascending">False to reverse the order.</param>
    public void Sort(FolderSortColumn column, bool ascending)
    {
        if (_disposed || IsNameFind)
        {
            return;
        }

        _sortColumn = column;
        _sortAscending = ascending;
        Reapply();
        Notify();
    }

    /// <summary>
    /// Sorts by a column the way a click on its header does: ascending when the list is sorted by another column, and reversed when it is sorted by
    /// this one. The menu of the sort uses it too, so the two agree (see <see cref="Sort"/>).
    /// </summary>
    /// <param name="column">The column to sort by.</param>
    public void SortBy(FolderSortColumn column) => Sort(column, column == _sortColumn ? !_sortAscending : true);

    /// <summary>
    /// Searches below the folder for the words (see <see cref="FolderSearch"/>), with the owner's rows (see <see cref="GivenSource"/>) above the results.
    /// A new search replaces the old one. The search starts once the words have not changed for the search delay, so that typing does not start a
    /// search for each keystroke. Blank words are an empty find when there is a <see cref="GivenSource"/>: the owner's rows are shown, and no search runs.
    /// Without one, blank words end the find (see <see cref="EndFind"/>), and the folder is shown again with the selection it had when the find started.
    /// </summary>
    /// <param name="terms">The words to search for.</param>
    public void Search(string terms)
    {
        ArgumentNullException.ThrowIfNull(terms);
        if (_disposed)
        {
            return;
        }

        string trimmed = terms.Trim();
        if (trimmed.Length == 0 && GivenSource is null)
        {
            EndFind();
            return;
        }

        if (Folder.Length == 0)
        {
            return;
        }

        CancelLoad();
        EndTypeAhead();

        // Going from words to blank starts the find over, as a find that begins does: its folders, hidden folders and collapsed rows are cleared.
        if (trimmed.Length == 0 && SearchTerms.Length > 0)
        {
            ResetSession();
        }

        BeginFindSession();
        IsSearching = true;
        SetSearchMode(FindMode.Name);
        ContentQuery = null;
        ContentStatus = null;
        SearchTerms = trimmed;
        IsSearchTruncated = false;
        Error = null;
        _searchKeepsCursor = false;
        ResetNameWidth();
        CancelSearchWorker();
        AskGiven();
        ClearResults();
        if (trimmed.Length == 0)
        {
            _searchRun = null;
        }
        else if (_searchDelay == TimeSpan.Zero)
        {
            StartSearchWorker(publishPartial: true);
        }
        else
        {
            ScheduleSearchWorker();
        }

        Notify();
    }

    /// <summary>
    /// Ends the find session: the search running is stopped, and the folder shown again, with the selection it had when the find started. Does nothing
    /// outside a find session.
    /// </summary>
    public void EndFind()
    {
        if (_disposed || !IsSearching)
        {
            return;
        }

        CancelSearchWorker();
        EndTypeAhead();
        StartLoad(Folder, Nav.Restore, null);
    }

    /// <summary>Unmarks every entry.</summary>
    public void ClearMarks()
    {
        if (_disposed)
        {
            return;
        }

        _marks.Clear();
        _run = null;
        Notify();
    }

    /// <summary>
    /// Undoes one thing: ends the typed prefix when there is one, else stops the load in progress or the search that is running, whose result is not
    /// shown. A search that has finished is not cancelled (use <see cref="EndFind"/> to end the find).
    /// </summary>
    /// <returns>True when a prefix was ended, or a load or a running search was cancelled.</returns>
    public bool Cancel()
    {
        if (_disposed)
        {
            return false;
        }

        if (_typeAhead.End())
        {
            Notify();
            return true;
        }

        if (IsLoading)
        {
            CancelLoad();
            Notify();
            return true;
        }

        if (IsSearching && _searchRunning)
        {
            EndFind();
            return true;
        }

        return false;
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _loadSeq++;
            _loadCts?.Cancel();
            CancelSearchWorker();
            StopDetails();
            Unsubscribe();
        }

        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);
        if (!newHasFocus)
        {
            _typeAhead.End();
        }

        Redraw();
    }

    // Starts a read of a folder. It is applied at once when it finishes within the grace period, and later otherwise.
    private void StartLoad(string requested, Nav nav, string? select)
    {
        _launchFolder ??= requested;
        string? launch = _launchFolder;
        _loadSeq++;
        _loadCts?.Cancel();
        var cancellation = new CancellationTokenSource();
        _loadCts = cancellation;
        var pending = new PendingLoad(_loadSeq, nav, select);
        Task<Loaded> task = Task.Run(() => ResolveFolder(requested, launch, cancellation.Token), cancellation.Token);

        if (task.Wait(_grace))
        {
            ApplyLoad(pending, task.Result);
            return;
        }

        IsLoading = true;
        Notify();
        task.ContinueWith(
            finished =>
            {
                if (finished.Status == TaskStatus.RanToCompletion)
                {
                    Loaded loaded = finished.Result;
                    _post(() => ApplyLoad(pending, loaded));
                }
            },
            TaskScheduler.Default);
    }

    // Reads the folder on the thread pool. A folder that does not exist is replaced by the nearest one that can be read.
    private Loaded ResolveFolder(string requested, string? launch, CancellationToken cancellation)
    {
        try
        {
            if (_source is { } source)
            {
                return ResolveInSource(source, requested, cancellation);
            }

            if (Directory.Exists(requested))
            {
                return new Loaded(_read(requested, cancellation), null);
            }

            string? nearest = launch is null ? null : FolderListing.NearestReadable(requested, launch);
            if (nearest is null)
            {
                return new Loaded(_read(requested, cancellation), null);
            }

            return new Loaded(_read(nearest, cancellation), requested);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Loaded(new FolderContents(requested, [], ex.Message), null);
        }
    }

    // Reads a folder of a source. A folder that the source does not have is replaced by the nearest one above it that it has, and never by one above the root.
    private static Loaded ResolveInSource(FileListSource source, string requested, CancellationToken cancellation)
    {
        string folder = requested;
        while (!source.Exists(folder) && !SameFolder(folder, source.Root))
        {
            folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)) ?? source.Root;
        }

        return new Loaded(source.Read(folder, cancellation), SameFolder(folder, requested) ? null : requested);
    }

    // Shows a read folder on the UI thread, if it is still the one awaited.
    private void ApplyLoad(PendingLoad pending, Loaded loaded)
    {
        if (_disposed || pending.Id != _loadSeq)
        {
            return;
        }

        IsLoading = false;
        FolderContents contents = loaded.Contents;

        // A folder typed with a separator at its end is the same folder; a root keeps its separator.
        string folder = Path.TrimEndingDirectorySeparator(contents.Folder);
        string old = Folder;
        bool changed = old.Length == 0 || !SameFolder(old, contents.Folder);
        bool wasSearching = IsSearching;
        CancelSearchWorker();

        // A search already keeps the memory of the folder it searched, so the search's cursor is not remembered in its place.
        if (changed && old.Length > 0)
        {
            if (!wasSearching)
            {
                _memos[old] = CaptureMemo();
            }

            switch (pending.Nav)
            {
                case Nav.Visit:
                    _history.Visit(old);
                    break;
                case Nav.Back:
                    _history.MoveBack(old);
                    break;
                case Nav.Forward:
                    _history.MoveForward(old);
                    break;
            }
        }
        else if (pending.Nav == Nav.Back)
        {
            // The folder to go back to is gone and this folder is shown in its place. Without this, Back would stay on it for good.
            _history.DropBack();
        }
        else if (pending.Nav == Nav.Forward)
        {
            _history.DropForward();
        }

        if (changed || wasSearching)
        {
            EndTypeAhead();
        }

        IsSearching = false;
        SearchTerms = string.Empty;
        SetSearchMode(FindMode.Name);
        ContentQuery = null;
        ContentStatus = null;
        _contentFiles = [];
        ContentFileCount = 0;
        IsSearchTruncated = false;
        Folder = folder;
        FolderEntries = contents.Entries;
        Error = contents.Error;
        if (changed || wasSearching || pending.Nav == Nav.Restore || pending.Select is not null)
        {
            // A folder shown anew, or a search that has ended, has its name width fitted afresh.
            if (changed || wasSearching)
            {
                ResetNameWidth();
            }

            ShowListing(contents.Entries, changed ? old : null, pending.Select);
        }
        else
        {
            // The details known are shown until they have been read again, so that their columns do not go blank at each refresh.
            FolderEntry[] entries = [.. contents.Entries];
            CarryDetails(entries);
            Replace(entries, Current?.FullPath, _cursor);
            QueueDetails(again: true);
        }

        Notify();
        if (loaded.Missing is { } requested)
        {
            Notice?.Invoke($"{requested} is unavailable; showing {contents.Folder}.");
        }
    }

    // Shows a listing of a folder just opened, with the selection memory: the named entry, else the remembered one, else the child the view came
    // up from, else the first row.
    private void ShowListing(IReadOnlyList<FolderEntry> raw, string? previous, string? select)
    {
        _marks.Clear();
        string? path = null;
        int fallback = 0;
        bool fromMemory = false;
        int offset = 0;
        if (select is not null)
        {
            path = FindName(raw, select);
        }

        if (path is null && _memos.TryGetValue(Folder, out Memo? memo))
        {
            fromMemory = true;
            offset = memo.Offset;
            fallback = memo.Row;
            if (memo.Name is not null)
            {
                path = FindName(raw, memo.Name);
            }
        }

        if (path is null && !fromMemory && previous is not null && ChildName(Folder, previous) is { } child)
        {
            path = FindName(raw, child);
        }

        // The name width is fitted once the rows are at their final scroll position, not at the one the list passes through on the way.
        _holdFit = true;
        Replace(raw, path, fallback);
        SetOffset(fromMemory ? offset : 0);
        EnsureCursorVisible();
        _holdFit = false;
        FitName();
    }

    // Puts a new list of entries in place: applies the filter and the sort, keeps the marks that are still shown, and puts the cursor on the entry
    // with the path, else on the fallback row (clamped), else on the first row when there is no fallback row.
    private void Replace(IReadOnlyList<FolderEntry> raw, string? keepPath, int fallbackRow)
    {
        _raw = raw;
        Func<FolderEntry, bool>? filter = _filter;
        IEnumerable<FolderEntry> visible = filter is null ? raw : raw.Where(filter);
        PutRows(FindRows.Plain(FolderSort.Sort(visible, _sortColumn, _sortAscending)), keepPath is null ? null : PathKey(keepPath), fallbackRow);
    }

    // The key of a row of a listing, which has no owner's rows and no lines.
    private static RowKey PathKey(string path) => new(false, path, null, -1);

    // Puts search results in place, best first, below the owner's rows and the header (see NameRows). A result in a hidden folder, one the filter refuses,
    // or a file the owner gives, is not listed. The cursor goes to the row of keep, else to fallbackRow, unless keep is null: then it goes to the first
    // match, as a new search does.
    private void ReplaceResults(IReadOnlyList<FolderSearchResult> results, RowKey? keep, int fallbackRow)
    {
        _results = results;
        _raw = [.. results.Select(result => result.Entry)];
        Func<FolderEntry, bool>? filter = _filter;
        HashSet<string> owned = OwnFiles();
        FolderSearchResult[] kept = results
            .Where(result => !IsHidden(result.Entry.FullPath) && !owned.Contains(result.Entry.FullPath) && (filter is null || filter(result.Entry)))
            .ToArray();
        MatchCount = kept.Length;
        List<FindRow> listed = NameRows(kept);
        PutRows(listed, keep, keep is null ? FirstMatchOf(listed) : fallbackRow);
    }

    // Empties the results of the mode of the find session, and the rows with them. The owner's rows stay, as they are given.
    private void ClearResults()
    {
        _results = [];
        _contentFiles = [];
        ContentFileCount = 0;
        ContentStatus = null;
        ReplaceFound(null, 0);
    }

    // Puts the results of the find session's mode in place: the search results of a name search, or the files of a content search.
    private void ReplaceFound(RowKey? keep, int fallbackRow)
    {
        if (SearchMode == FindMode.Content)
        {
            ReplaceContent(_contentFiles, keep, fallbackRow);
        }
        else
        {
            ReplaceResults(_results, keep, fallbackRow);
        }
    }

    // Puts the same entries or results in place again, after the sort changed. The cursor's row is kept.
    private void Reapply()
    {
        if (IsSearching)
        {
            ReplaceFound(CursorKey, 0);
        }
        else
        {
            Replace(_raw, Current?.FullPath, 0);
        }
    }

    // Puts rows in place: the marks that are still listed are kept, and the cursor goes to the row with the key, else to the fallback row (clamped), else to
    // the first row when there is no fallback row. The rows shown are those not below a collapsed row.
    private void PutRows(List<FindRow> listed, RowKey? keep, int fallbackRow)
    {
        _listed = listed;
        ShowRows();

        // A header is never marked, so a mark of a path that only a header shows is dropped.
        var listedPaths = new HashSet<string>(
            _listed.Where(row => !row.IsHeader).Select(row => row.Entry).OfType<FolderEntry>().Select(entry => entry.FullPath),
            PathComparison.Comparer);
        _marks.RemoveWhere(path => !listedPaths.Contains(path));
        _run = null;

        int index = keep is null ? -1 : IndexOfRow(keep);
        _cursor = index >= 0 ? index : Math.Clamp(fallbackRow, 0, Math.Max(0, _entries.Length - 1));
        _typeAhead.Anchor = _cursor;
        Measure();
        _rows.SetContentHeight(_entries.Length);
        EnsureCursorVisible();
        FitName();
        QueueDetails();
    }

    // Derives the rows shown, and their entries, from the rows listed and the directory rows collapsed. The cursor is not moved by it.
    private void ShowRows()
    {
        _shown = [.. VisibleOf(_listed)];
        _entries = [.. _shown.Select(row => row.Entry)];

        // The line numbers are as wide as the widest of the line rows shown, so that they are aligned on the right.
        int widest = 0;
        foreach (FindRow row in _shown)
        {
            if (row.Line is { } line)
            {
                widest = Math.Max(widest, line.LineNumber);
            }
        }

        _lineNumberWidth = widest == 0 ? 0 : widest.ToString(CultureInfo.InvariantCulture).Length;
    }

    // Whether a folder is left out of the search, or is below one that is.
    private bool IsHidden(string path) => _excluded.Any(folder => FindRows.IsUnder(path, folder));

    // Asks the owner for its rows again, and runs the search again, for a change of the words, the scope, the hidden folders or the filter. The rows are
    // put in place at once, with the cursor on keep (else on the fallback row), and what the results show stays until the new search has finished. An
    // empty find runs no search, so only the owner's rows change.
    private void RepeatSearch(RowKey? keep, int fallbackRow)
    {
        _searchKeepsCursor = true;
        AskGiven();
        ReplaceFound(keep, fallbackRow);
        if (!IsEmptyFind)
        {
            StartSearchWorker(publishPartial: false);
        }
    }

    private void CancelLoad()
    {
        _loadSeq++;
        _loadCts?.Cancel();
        IsLoading = false;
    }

    // Stops the search: its results are no longer published, and a search that is scheduled but not started yet does not start.
    // A listing or a search that replaces the shown entries also ends the reads of their details: the entries they were for are going.
    private void CancelSearchWorker()
    {
        _searchSeq++;
        _searchDelaySeq++;
        _searchDelayTimer?.Dispose();
        _searchDelayTimer = null;
        _searchCts?.Cancel();
        _searchRunning = false;
        StopDetails();
    }

    // Schedules the search of the words typed, to start once the search delay has passed. Until then it is shown as running, and the search that
    // ran before is stopped at once. Each call restarts the delay.
    private void ScheduleSearchWorker()
    {
        CancelSearchWorker();
        _searchRunning = true;
        int pending = _searchDelaySeq;
        _searchDelayTimer = new Timer(_ => PostScheduledSearch(pending), null, _searchDelay, System.Threading.Timeout.InfiniteTimeSpan);
    }

    // The delay's end, on a timer thread. The list may be gone by then, or the application ended, as when it quits right after a keystroke: the
    // search then no longer matters, and posting to an application that has ended throws, which on a timer thread would end the process.
    private void PostScheduledSearch(int pending)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _post(() => StartScheduledSearch(pending));
        }
        catch (NotInitializedException)
        {
            // The application has ended.
        }
    }

    // Starts the search that was scheduled as the pending one, on the UI thread, unless a later call has replaced it or ended the search.
    private void StartScheduledSearch(int pending)
    {
        if (_disposed || pending != _searchDelaySeq || !IsSearching)
        {
            return;
        }

        StartSearchWorker(publishPartial: true);
    }

    // With publishPartial the results are shown as they are found; without it only when the search has finished. A content search that cannot start
    // (an invalid pattern) shows its error and no rows.
    private void StartSearchWorker(bool publishPartial)
    {
        CancelSearchWorker();
        _searchRunning = true;
        int id = _searchSeq;
        var cancellation = new CancellationTokenSource();
        _searchCts = cancellation;
        string folder = SearchScope;
        IReadOnlyList<string> excluded = [.. _excluded];
        SearchWork? work = SearchMode == FindMode.Content ? StartContentWork(folder, excluded) : StartNameWork(folder, excluded);
        if (work is null)
        {
            return;
        }

        Task.Run(() => RunSearch(id, work, publishPartial, cancellation.Token), cancellation.Token);
    }

    // The name search of the words in the folder, with the filter, as a work for the worker.
    private SearchWork StartNameWork(string folder, IReadOnlyList<string> excluded)
    {
        FolderSearchRun search = _searchFunction(folder, SearchTerms, excluded, _filter);
        _searchRun = search;
        return new SearchWork(
            cancellation => search.Run(cancellation),
            () =>
            {
                FolderSearchSnapshot snapshot = search.Snapshot();
                FolderSearchResult[] results = [.. snapshot.Results];
                return new Found(
                    snapshot.Matched,
                    snapshot.Truncated,
                    () =>
                    {
                        CarryDetails(results);
                        ReplaceResults(results, _searchKeepsCursor ? CursorKey : null, _cursor);
                    });
            });
    }

    // The search on the thread pool. A timer publishes the best results so far whenever the number of matches has changed since the last time, so
    // that a match is shown also when the search goes on for long without finding another. The posts are made under the lock, so none can follow
    // the final one.
    private void RunSearch(int id, SearchWork work, bool publishPartial, CancellationToken cancellation)
    {
        var gate = new Lock();
        long published = -1;
        bool finished = false;
        string? error = null;

        void Publish(bool final)
        {
            lock (gate)
            {
                Found found = work.Take();
                if (finished || (!final && found.Matched == published))
                {
                    return;
                }

                finished = final;
                published = found.Matched;
                _post(() => ApplySearch(id, found, final, error));
            }
        }

        using Timer? timer = publishPartial ? new Timer(_ => Publish(final: false), null, _publishInterval, _publishInterval) : null;
        try
        {
            work.Run(cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return; // superseded or ended: ApplySearch ignores what the timer may still post
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        Publish(final: true);
    }

    // Shows the results published so far, on the UI thread. They are in the order of their score, so they are not sorted by a column.
    private void ApplySearch(int id, Found found, bool final, string? error)
    {
        if (_disposed || id != _searchSeq || !IsSearching)
        {
            return;
        }

        if (final)
        {
            _searchRunning = false;
            IsSearchTruncated = found.Truncated;
            Error = error;
        }

        found.Show();
        Notify();
    }

    private void SetOffset(int y)
    {
        int clamped = ListScroll.ClampOffset(y, _entries.Length, _rows.Viewport.Height);
        if (clamped != _rows.Viewport.Y)
        {
            _rows.Viewport = _rows.Viewport with { Y = clamped };
        }
    }

    // Scrolls the smallest amount that brings the cursor's row on the screen.
    private void EnsureCursorVisible()
    {
        int visible = Math.Max(1, _rows.Viewport.Height);
        int y = _rows.Viewport.Y;
        if (_cursor < y)
        {
            y = _cursor;
        }
        else if (_cursor >= y + visible)
        {
            y = _cursor - visible + 1;
        }

        SetOffset(y);
    }

    // Moves the cursor to a row, clamped to the rows shown, and keeps it on the screen. The row is the typed prefix's anchor, except for a jump that
    // the prefix itself makes.
    private void MoveCursorTo(int row, bool anchors = true)
    {
        _cursor = Math.Clamp(row, 0, Math.Max(0, _entries.Length - 1));
        _searchKeepsCursor = true;
        if (anchors)
        {
            _typeAhead.Anchor = _cursor;
        }

        EnsureCursorVisible();
        Notify();
    }

    // Every change of the cursor or the rows ends here, so this is where a typed prefix that the cursor's row does not match ends.
    private void Notify()
    {
        if (!MatchesTyped(_cursor))
        {
            _typeAhead.End();
        }

        Redraw();
        Changed?.Invoke();
    }

    // The name of a row that a typed prefix is matched against, or an empty one for a row that never matches: a line row of a content search, which
    // stands for its file, so that a jump lands on the file's own row, and a header with no folder, which has no entry.
    private string TypedName(int row) =>
        row >= 0 && row < _shown.Length && _shown[row] is { Line: null, Entry: { } entry } ? entry.Name : string.Empty;

    private bool MatchesTyped(int row) => _typeAhead.Matches(TypedName(row));

    private IReadOnlyList<string> TypedNames() => [.. Enumerable.Range(0, _shown.Length).Select(TypedName)];

    private void EndTypeAhead()
    {
        if (_typeAhead.End())
        {
            Redraw();
        }
    }

    private void Redraw()
    {
        SetNeedsDraw();
        _rows.SetNeedsDraw();
    }

    /// <summary>The current row and scroll offset for workspace persistence.</summary>
    public int SessionRow => _cursor;
    /// <summary>The current vertical scroll offset.</summary>
    public int SessionScroll => _rows.Viewport.Y;
    /// <summary>Remembers a position for the next opening of the folder.</summary>
    public void RestoreSessionPosition(string folder, string? entry, int row, int scroll) =>
        _memos[folder] = new Memo(entry, Math.Max(0, row), Math.Max(0, scroll));

    private Memo CaptureMemo() => new(Current?.Name, _cursor, _rows.Viewport.Y);

    private static string? FindName(IReadOnlyList<FolderEntry> entries, string name) =>
        entries.FirstOrDefault(entry => PathComparison.Comparer.Equals(entry.Name, name))?.FullPath;

    // The name of the child of a parent folder that a folder is, or null when it is not a direct child.
    private static string? ChildName(string parent, string child)
    {
        string trimmed = Path.TrimEndingDirectorySeparator(child);
        string? folder = Path.GetDirectoryName(trimmed);
        return folder is not null && SameFolder(folder, parent) ? Path.GetFileName(trimmed) : null;
    }

    private static bool SameFolder(string a, string b) =>
        PathComparison.Comparer.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b));

    // The header of the name column, with the arrow when the list is sorted by it. Sorted by the extension, it says so in brackets, and its arrow is the
    // extension's. A name find is not sorted, so it has the plain header.
    private string NameTitle => _sortColumn == FolderSortColumn.Type && !IsNameFind
        ? "  Name (Type)" + SortMark(FolderSortColumn.Type)
        : "  Name" + SortMark(FolderSortColumn.Name);

    // The widest text of each column over its header and the entries shown, and whether each column is a candidate for the layout: a column that
    // hides when empty is one while some entry has text in it.
    private void Measure()
    {
        var widest = new int[_columns.Count];
        var hasText = new bool[_columns.Count];
        for (int i = 0; i < _columns.Count; i++)
        {
            string title = _columns[i].Sort is null ? _columns[i].Title : _columns[i].Title + " ▲";
            widest[i] = TextWidth.Columns(FileListText.Printable(title));
        }

        // Formatting every cell is the slow part of showing a large folder, so it stops where a column is already as wide as it can be, and for a
        // column that hides when empty, once an entry has text in it.
        for (int i = 0; i < _columns.Count; i++)
        {
            FileListColumn column = _columns[i];
            int enough = column.MaxWidth <= column.MinWidth ? 0 : column.MaxWidth;
            foreach (FindRow found in _shown)
            {
                if (widest[i] >= enough && (!column.HideWhenEmpty || hasText[i]))
                {
                    break;
                }

                // A line row stands for its file, whose columns it does not show, so the file is measured at its name's row only. A header with no folder
                // has no entry, so it has no columns.
                if (found.Line is not null || found.Entry is not { } entry)
                {
                    continue;
                }

                string text = FileListText.Printable(column.Text(entry));
                hasText[i] |= text.Length > 0;
                widest[i] = Math.Max(widest[i], TextWidth.Columns(text));
            }
        }

        _widest = widest;
        _present = _columns.Select((column, i) => !column.HideWhenEmpty || hasText[i]).ToArray();
    }

    // A content search has no columns, so its name region is the whole width, and it has no header cells (see HeaderBounds).
    private FileListLayout.Result LayoutFor(int width) => RowsTop == 0
        ? new FileListLayout.Result(width, [])
        : FileListLayout.Compute(width, _columns, _widest, _present, _nameWanted);

    // Keeps the name region as wide as the widest name on the screen, with the margin. The rows now visible are measured, and when one needs more
    // than the width kept, the width kept becomes what it needs plus the margin. A narrower need keeps the width, so scrolling within the margin
    // does not move the columns. Nothing is fitted while the view has no height, or while the rows are being put in place. Only the UI thread
    // calls it, and it never changes the layout while drawing: the views call it before they draw.
    private void FitName()
    {
        if (_disposed || _holdFit || _rows.Viewport.Height <= 0)
        {
            return;
        }

        int need = TextWidth.Columns(FileListText.Printable(NameTitle));
        int top = Math.Max(0, _rows.Viewport.Y);
        int end = Math.Min(_entries.Length, top + _rows.Viewport.Height);
        for (int row = top; row < end; row++)
        {
            // A line row is not a name: it spans the width, so it does not widen the name region.
            if (_shown[row].Line is null)
            {
                need = Math.Max(need, NameGutter + TextWidth.Columns(NameCell(row)));
            }
        }

        if (need <= _nameWanted)
        {
            return;
        }

        _nameWanted = need + NameMargin;
        Redraw();
    }

    // Forgets the name width, so that the next fit measures the rows shown afresh. See FitName.
    private void ResetNameWidth() => _nameWanted = 0;

    // The screen rectangle of a shown header cell: its text's columns, one row high.
    private System.Drawing.Rectangle HeaderCell(FileListLayout.Shown shown) => HeaderCell(shown.X, shown.Width);

    // The screen rectangle of a header cell at an x position of the header, of the given width, one row high.
    private System.Drawing.Rectangle HeaderCell(int x, int width) => new(
        ViewportToScreen(new Point(x, 0)),
        new System.Drawing.Size(width, 1));

    // The shown column at an x position of the header, or null where there is none: the name's area, a separator, or the blank right of the last column.
    private static FileListLayout.Shown? ShownAt(FileListLayout.Result layout, int x)
    {
        foreach (FileListLayout.Shown shown in layout.Columns)
        {
            if (x >= shown.X && x < shown.X + shown.Width)
            {
                return shown;
            }
        }

        return null;
    }

    private void Subscribe()
    {
        IDriver? driver = App?.Driver;
        if (driver is null || ReferenceEquals(driver, _subscribedDriver))
        {
            return;
        }

        Unsubscribe();
        driver.DefaultAttributeChanged += OnDefaultAttributeChanged;
        _subscribedDriver = driver;
    }

    private void Unsubscribe()
    {
        if (_subscribedDriver is { } driver)
        {
            driver.DefaultAttributeChanged -= OnDefaultAttributeChanged;
            _subscribedDriver = null;
        }
    }

    private void OnDefaultAttributeChanged(object? sender, ValueChangedEventArgs<Attribute?> e) => Redraw();

    // A search as the worker runs it: how to run it, and how to take what it has found so far, as a Found (see RunSearch).
    private sealed record SearchWork(Action<CancellationToken> Run, Func<Found> Take);

    // What a search has found at one moment: its matches, whether it was cut short, and how the UI thread shows them.
    private sealed record Found(long Matched, bool Truncated, Action Show);

    // The state of a folder when it was left: the cursor's entry, its row and its scroll offset.
    private sealed record Memo(string? Name, int Row, int Offset);

    // A load requested and not yet applied: its sequence number, what to do with the history, and the entry to select.
    private sealed record PendingLoad(int Id, Nav Nav, string? Select);

    // The result of a read: the folder read, and the folder that was asked for when a different one was read in its place.
    private sealed record Loaded(FolderContents Contents, string? Missing);

    private enum Nav
    {
        Refresh,
        Visit,
        Back,
        Forward,
        Restore,
    }
}
