using Shared.Core;

namespace Shared.Tui.Grid;

/// <summary>What the grid search needs from the window that owns it: the bar's row, the focus, the message line, the shown grid and its highlights.</summary>
public interface IGridSearchHost
{
    /// <summary>Shows or hides the search bar's row, above the hints row. The panes give it their last row while it is open.</summary>
    /// <param name="open">True to show the bar.</param>
    void ShowSearchBar(bool open);

    /// <summary>Gives the focus back to the grid.</summary>
    void FocusGrid();

    /// <summary>Shows a message in place of the hints, until the next key.</summary>
    /// <param name="text">The message.</param>
    void ShowMessage(string text);

    /// <summary>The model of the grid shown, or null when no grid is shown (dbx: the Messages tab).</summary>
    IGridModel? ShownModel { get; }

    /// <summary>Sets the cells the grid draws as search matches. Null draws none.</summary>
    /// <param name="match">The function that says whether the visible cell at a row and a column matches, or null.</param>
    void SetHighlights(Func<int, int, bool>? match);

    /// <summary>Draws the grid again, after its cursor was moved by the search.</summary>
    void RedrawGrid();

    /// <summary>
    /// A counter the host increments whenever the shown grid's model changes: the shown result set, or a document's version. An asynchronous search
    /// takes it when it starts, and drops its result when it has changed at the end. The value is only compared, never shown.
    /// </summary>
    long ModelVersion { get; }
}

/// <summary>
/// The search of the shown grid: the search bar, its query and compiled pattern, the highlights of the visible cells that match, and the
/// moves to the next and previous matches. It follows the search of the tree (<c>TreeSearch</c> in cfgedit).
/// </summary>
/// <remarks>
/// <para>
/// <b>Scope.</b> The selected columns of the shown grid, or every column when none is selected. A text matches by its full value
/// (<see cref="GridSearch.IsMatch"/>), and a dim cell (for dbx, a NULL) never matches. The scope is read at each use, so a column selected while the bar is open
/// changes the highlights and the moves. The search follows the shown grid: a sub-tab or a query tab that changes keeps the bar open, and
/// the search applies to what is shown then. A host with no grid shown (dbx's Messages) shows no highlights.
/// </para>
/// <para>
/// <b>Query.</b> The bar's text and options. Each change compiles the pattern; an invalid one is shown in the bar and matches nothing. Closing
/// the bar keeps the last non-empty query for F3 and Shift+F3, which reopen the bar with it.
/// </para>
/// <para>
/// <b>Highlights.</b> The grid asks, at each draw, only for the cells on the screen, so a search costs nothing per keystroke for the rows that
/// are not shown. A match is drawn in the match colours; the cursor's cell, when it is a match, in the active colours.
/// </para>
/// <para>
/// <b>Moves.</b> The next match is the first one after the cursor cell, in row order and then column order; the previous one the last one
/// before it. The search wraps at either end and says so, and a grid with no match says so. The found cell becomes the cursor. A pattern that
/// times out stops the search with a message.
/// </para>
/// </remarks>
public sealed class GridSearchController
{
    /// <summary>The bar's status for a pattern that does not compile.</summary>
    public const string InvalidPattern = "invalid pattern";

    /// <summary>The message of a search with no match in the grid.</summary>
    public const string NoMatches = "No matches";

    /// <summary>The message of a move that wrapped past the end (or the start, going backward).</summary>
    public const string Wrapped = "Search wrapped";

    /// <summary>The message of a search whose pattern timed out.</summary>
    public const string TimedOut = "Search pattern timed out";

    /// <summary>The message while an asynchronous search runs (see <see cref="FindAsync"/>).</summary>
    public const string Searching = "Searching…";

    /// <summary>The message of a running search that was cancelled (see <see cref="CancelSearch"/>).</summary>
    public const string Cancelled = "Search cancelled";

    private readonly IGridSearchHost _host;
    private SearchQuery _lastQuery = new(string.Empty, false, false, false);
    private SearchPattern? _pattern;
    private bool _open;

    // The asynchronous search running, or null. Its completion applies only while it is the running one.
    private CancellationTokenSource? _running;

    /// <summary>Creates the search of a grid. The bar is hidden until a search opens.</summary>
    /// <param name="host">The window that owns the search, whose grid is searched and highlighted.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is <c>null</c>.</exception>
    public GridSearchController(IGridSearchHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        Bar = new SearchBar();
        Bar.QueryChanged += OnQueryChanged;
        Bar.FocusPaneRequested += OnFocusPaneRequested;
        Bar.Closed += Close;
        Bar.FindRequested += backward => Find(next: !backward);
    }

    /// <summary>The search bar. The window places it above the hints row.</summary>
    public SearchBar Bar { get; }

    /// <summary>Whether the search bar is open. A closed bar has no highlights.</summary>
    public bool IsOpen => _open;

    /// <summary>
    /// The finder of an asynchronous search, or null for the synchronous search (dbx). When set, <see cref="Find"/> starts it on the pattern, the
    /// columns of the scope, the cursor cell and the direction, with a token that <see cref="CancelSearch"/> and a new search cancel. It returns the
    /// next (or previous) match, or null, and whether the search wrapped; it throws <see cref="TimeoutException"/> when the pattern times out. It is
    /// called on the UI thread; its task may complete on another thread.
    /// </summary>
    public Func<SearchPattern, IReadOnlyList<int>, GridCell, bool, CancellationToken, Task<(GridCell? Cell, bool Wrapped)>>? FindAsync { get; set; }

    /// <summary>
    /// Runs an action on the UI thread, which is where a completed asynchronous search applies its result. Null runs it on the thread that completed
    /// the search (tests with a fake host). The window passes its invoke.
    /// </summary>
    public Action<Action>? Invoke { get; set; }

    /// <summary>Whether an asynchronous search is running.</summary>
    public bool IsSearching => _running is not null;

    /// <summary>The compiled pattern of the open bar, or null when the bar is closed or its query is empty or invalid.</summary>
    public SearchPattern? Pattern => _open ? _pattern : null;

    /// <summary>
    /// Cancels the running asynchronous search, if any, and shows <see cref="Cancelled"/>. Does nothing when no search runs. The bar stays open.
    /// </summary>
    public void CancelSearch()
    {
        if (_running is null)
        {
            return;
        }

        CancelRunning();
        _host.ShowMessage(Cancelled);
    }

    /// <summary>
    /// Opens the bar with the last query, and highlights the matches. Focuses its field with the text selected when <paramref name="focusBar"/> is
    /// true. Opening an open bar only focuses it.
    /// </summary>
    /// <param name="focusBar">True to give the focus to the bar's field.</param>
    public void Open(bool focusBar)
    {
        if (!_open)
        {
            _open = true;
            _host.ShowSearchBar(true);
            Bar.SetQuery(_lastQuery);
            _pattern = Compile(_lastQuery);
            _host.SetHighlights(IsMatchAt);
        }

        if (focusBar)
        {
            Bar.FocusField(selectAll: true);
        }
    }

    /// <summary>
    /// Moves to the next (or previous) match and makes its cell the cursor. When the bar is closed and a query was used before, the bar reopens
    /// with it, without taking the focus. Does nothing without a shown grid or a pattern.
    /// </summary>
    /// <param name="next">True for the next match, false for the previous one.</param>
    public void Find(bool next)
    {
        if (!_open)
        {
            if (_lastQuery.Text.Length == 0)
            {
                return;
            }

            Open(focusBar: false);
        }

        if (_pattern is not { } pattern || _host.ShownModel is not { } model)
        {
            return;
        }

        if (FindAsync is { } finder)
        {
            StartSearch(finder, pattern, model, next);
            return;
        }

        GridCell cursor = new(model.Position.Row, model.Position.Column);
        GridCell? found = GridSearch.Find(model.Layout.Data, model.Selection.SearchColumns, text => pattern.Count(text) > 0, cursor, next, out bool wrapped);
        if (pattern.TimedOut)
        {
            _host.ShowMessage(TimedOut);
            return;
        }

        if (found is not { } match)
        {
            _host.ShowMessage(NoMatches);
            return;
        }

        model.Position.Row = match.Row;
        model.Position.Column = match.Column;
        model.Position.ClearRange();
        model.Position.RequestCentredRow();
        _host.RedrawGrid();
        if (wrapped)
        {
            _host.ShowMessage(Wrapped);
        }
    }

    // Starts the asynchronous search, cancelling one that runs, and shows Searching. Its completion is run on the UI thread (see Invoke).
    private void StartSearch(
        Func<SearchPattern, IReadOnlyList<int>, GridCell, bool, CancellationToken, Task<(GridCell? Cell, bool Wrapped)>> finder,
        SearchPattern pattern,
        IGridModel model,
        bool next)
    {
        CancelRunning();
        var running = new CancellationTokenSource();
        _running = running;
        long version = _host.ModelVersion;
        GridCell cursor = new(model.Position.Row, model.Position.Column);
        Task<(GridCell? Cell, bool Wrapped)> task;
        try
        {
            task = finder(pattern, model.Selection.SearchColumns, cursor, next, running.Token);
        }
        catch (Exception ex)
        {
            task = Task.FromException<(GridCell? Cell, bool Wrapped)>(ex);
        }

        _host.ShowMessage(Searching);
        task.ContinueWith(
            finished => Deliver(() => Complete(running, version, model, finished)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Applies a completed asynchronous search: a result that is not the running search, or whose host changed meanwhile, is dropped. The
    // outcomes are the synchronous path's: the cursor moves, or the messages No matches, Search wrapped and Search pattern timed out show.
    private void Complete(CancellationTokenSource running, long version, IGridModel model, Task<(GridCell? Cell, bool Wrapped)> finished)
    {
        if (!ReferenceEquals(_running, running))
        {
            return;
        }

        _running = null;
        if (finished.IsCanceled || _host.ModelVersion != version || !ReferenceEquals(_host.ShownModel, model))
        {
            return;
        }

        if (finished.IsFaulted)
        {
            // A timeout is the pattern's; a read that failed because the document was disposed or its generation dropped is stale.
            Exception? error = finished.Exception?.InnerException;
            if (error is TimeoutException)
            {
                _host.ShowMessage(TimedOut);
            }
            else if (error is not (IOException or ObjectDisposedException))
            {
                _host.ShowMessage(error?.Message ?? "The search failed.");
            }

            return;
        }

        (GridCell? found, bool wrapped) = finished.Result;
        if (found is not { } match)
        {
            _host.ShowMessage(NoMatches);
            return;
        }

        model.Position.Row = match.Row;
        model.Position.Column = match.Column;
        model.Position.ClearRange();
        model.Position.RequestCentredRow();
        _host.RedrawGrid();
        _host.ShowMessage(wrapped ? Wrapped : string.Empty);
    }

    // Runs a completion on the UI thread when the host gives an invoke, else where it is.
    private void Deliver(Action action)
    {
        if (Invoke is { } invoke)
        {
            invoke(action);
        }
        else
        {
            action();
        }
    }

    // Cancels the running search without a message. Its completion is then not the running one, and is dropped.
    private void CancelRunning()
    {
        if (_running is not { } running)
        {
            return;
        }

        _running = null;
        running.Cancel();
    }

    /// <summary>
    /// Closes the bar: remembers the text, keeps the last non-empty query for F3 and Shift+F3 (with the bar's options), clears the highlights and
    /// hides the bar. The focus goes back to the grid when the bar had it. Does nothing when the bar is closed.
    /// </summary>
    public void Close()
    {
        if (!_open)
        {
            return;
        }

        CancelRunning();
        Bar.RememberQuery();
        SearchQuery query = Bar.Query;
        _lastQuery = query.Text.Length > 0
            ? query
            : _lastQuery with { CaseSensitive = query.CaseSensitive, WholeWord = query.WholeWord, Regex = query.Regex };

        bool hadFocus = Bar.HasFieldFocus;
        _open = false;
        _pattern = null;
        Bar.SetStatus(string.Empty);
        _host.SetHighlights(null);
        if (hadFocus)
        {
            _host.FocusGrid();
        }

        _host.ShowSearchBar(false);
    }

    /// <summary>
    /// Sets the query of the search in code, as a change of the bar's text or options would: the bar shows it, the text is remembered as a term
    /// (see <see cref="SearchBar.History"/>), and the next Find or Count uses it. A running search is cancelled, as it is by a change of the bar.
    /// When the bar is open, the pattern is compiled again and the highlights follow it at once; when it is closed, the next Find opens the bar with it.
    /// An empty text is not kept as the last query (see <see cref="CurrentQuery"/>).
    /// </summary>
    /// <param name="query">The text and the options of the search.</param>
    public void SetQuery(SearchQuery query)
    {
        CancelRunning();
        Bar.SetQuery(query);
        Bar.RememberQuery();
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        if (_open)
        {
            _pattern = Compile(query);
            _host.SetHighlights(IsMatchAt);
        }
    }

    /// <summary>
    /// The query the search uses now: the bar's query when the bar is open and its text is not empty; otherwise the last non-empty query, which a
    /// closed bar keeps for F3 and Shift+F3 (and which is kept when the bar's text is cleared).
    /// </summary>
    public SearchQuery CurrentQuery => _open && Bar.Query is { Text.Length: > 0 } open ? open : _lastQuery;

    /// <summary>Every change of the bar's text or options: compiles the query. The highlights follow at the next draw; nothing moves.</summary>
    /// <param name="query">The query of the bar.</param>
    private void OnQueryChanged(SearchQuery query)
    {
        // A running search is for the query it started with: it is cancelled (without a message), and a new Find starts another.
        CancelRunning();
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        _pattern = Compile(query);
        _host.SetHighlights(IsMatchAt);
    }

    /// <summary>Enter, Tab and Shift+Tab in the bar: the focus goes back to the grid, and the search moves to the next match.</summary>
    private void OnFocusPaneRequested()
    {
        _host.FocusGrid();
        Find(next: true);
    }

    /// <summary>
    /// Compiles a query for the bar. An invalid pattern is shown in the bar and matches nothing; an empty query compiles to null, without a
    /// message.
    /// </summary>
    /// <param name="query">The query.</param>
    private SearchPattern? Compile(SearchQuery query)
    {
        SearchPattern? pattern = SearchPattern.Create(query, out string? error);
        Bar.SetStatus(error is null ? string.Empty : InvalidPattern);
        return pattern;
    }

    /// <summary>
    /// Whether the visible cell at a row and a column of the shown grid is a match: in the scope, not dim, and its full text matches the
    /// pattern. False without a pattern or a shown grid.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    private bool IsMatchAt(int row, int column)
    {
        if (_pattern is not { } pattern || _host.ShownModel is not { } model || !model.Selection.InSearchScope(column))
        {
            return false;
        }

        return GridSearch.IsMatch(model.Layout.Data, row, column, text => pattern.Count(text) > 0);
    }
}
