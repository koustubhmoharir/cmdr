using Shared.Core;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>What the result search needs from the window that owns it: the bar's row, the focus and the message line.</summary>
internal interface IResultSearchHost
{
    /// <summary>Shows or hides the search bar's row, above the hints row. The results pane gives it its last row while it is open.</summary>
    /// <param name="open">True to show the bar.</param>
    void ShowSearchBar(bool open);

    /// <summary>Gives the focus back to the results pane.</summary>
    void FocusResults();

    /// <summary>Shows a message in place of the hints, until the next key.</summary>
    /// <param name="text">The message.</param>
    void ShowMessage(string text);
}

/// <summary>
/// The search of the shown result set: the search bar, its query and compiled pattern, the highlights of the visible cells that match, and the
/// moves to the next and previous matches. It follows the search of the tree (<c>TreeSearch</c> in cfgedit).
/// </summary>
/// <remarks>
/// <para>
/// <b>Scope.</b> The selected columns of the shown result set, or every column when none is selected. A text matches by its full value
/// (<see cref="GridSearch.IsMatch"/>), and a NULL never matches. The scope is read at each use, so a column selected while the bar is open
/// changes the highlights and the moves. The search follows the shown grid: a sub-tab or a query tab that changes keeps the bar open, and
/// the search applies to what is shown then. Messages shows no highlights.
/// </para>
/// <para>
/// <b>Query.</b> The bar's text and options. Each change compiles the pattern; an invalid one is shown in the bar and matches nothing. Closing
/// the bar keeps the last non-empty query for F3 and Shift+F3, which reopen the bar with it.
/// </para>
/// <para>
/// <b>Highlights.</b> The grid asks, at each draw, only for the cells on the screen, so a search costs nothing per keystroke for the rows that
/// are not shown. A match is drawn in the match colours; the cursor's cell keeps the cursor's colours.
/// </para>
/// <para>
/// <b>Moves.</b> The next match is the first one after the cursor cell, in row order and then column order; the previous one the last one
/// before it. The search wraps at either end and says so, and a set with no match says so. The found cell becomes the cursor. A pattern that
/// times out stops the search with a message.
/// </para>
/// </remarks>
internal sealed class ResultSearch
{
    /// <summary>The bar's status for a pattern that does not compile.</summary>
    internal const string InvalidPattern = "invalid pattern";

    /// <summary>The message of a search with no match in the result set.</summary>
    internal const string NoMatches = "No matches";

    /// <summary>The message of a move that wrapped past the end (or the start, going backward).</summary>
    internal const string Wrapped = "Search wrapped";

    /// <summary>The message of a search whose pattern timed out.</summary>
    internal const string TimedOut = "Search pattern timed out";

    private readonly IResultSearchHost _host;
    private readonly ResultsPane _pane;
    private SearchQuery _lastQuery = new(string.Empty, false, false, false);
    private SearchPattern? _pattern;
    private bool _open;

    /// <summary>Creates the search of a results pane. The bar is hidden until a search opens.</summary>
    /// <param name="host">The window that owns the search.</param>
    /// <param name="pane">The results pane, whose grid is searched and highlighted.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public ResultSearch(IResultSearchHost host, ResultsPane pane)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(pane);

        _host = host;
        _pane = pane;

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
            _pane.SetHighlights(IsMatchAt);
        }

        if (focusBar)
        {
            Bar.FocusField(selectAll: true);
        }
    }

    /// <summary>
    /// Moves to the next (or previous) match and makes its cell the cursor. When the bar is closed and a query was used before, the bar reopens
    /// with it, without taking the focus. Does nothing without a shown result set or a pattern.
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

        if (_pattern is not { } pattern || _pane.ShownSet is not { } set)
        {
            return;
        }

        GridCell cursor = new(set.Position.Row, set.Position.Column);
        GridCell? found = GridSearch.Find(set.Rows, set.SearchColumns, text => pattern.Count(text) > 0, cursor, next, out bool wrapped);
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

        set.Position.Row = match.Row;
        set.Position.Column = match.Column;
        _pane.RedrawGrid();
        if (wrapped)
        {
            _host.ShowMessage(Wrapped);
        }
    }

    /// <summary>
    /// Closes the bar: remembers the text, keeps the last non-empty query for F3 and Shift+F3 (with the bar's options), clears the highlights and
    /// hides the bar. The focus goes back to the results pane when the bar had it. Does nothing when the bar is closed.
    /// </summary>
    public void Close()
    {
        if (!_open)
        {
            return;
        }

        Bar.RememberQuery();
        SearchQuery query = Bar.Query;
        _lastQuery = query.Text.Length > 0
            ? query
            : _lastQuery with { CaseSensitive = query.CaseSensitive, WholeWord = query.WholeWord, Regex = query.Regex };

        bool hadFocus = Bar.HasFieldFocus;
        _open = false;
        _pattern = null;
        Bar.SetStatus(string.Empty);
        _pane.SetHighlights(null);
        if (hadFocus)
        {
            _host.FocusResults();
        }

        _host.ShowSearchBar(false);
    }

    /// <summary>Every change of the bar's text or options: compiles the query. The highlights follow at the next draw; nothing moves.</summary>
    /// <param name="query">The query of the bar.</param>
    private void OnQueryChanged(SearchQuery query)
    {
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        _pattern = Compile(query);
        _pane.SetHighlights(IsMatchAt);
    }

    /// <summary>Enter, Tab and Shift+Tab in the bar: the focus goes back to the results pane, and the search moves to the next match.</summary>
    private void OnFocusPaneRequested()
    {
        _host.FocusResults();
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
    /// Whether the visible cell at a row and a column of the shown result set is a match: in the scope, not NULL, and its full text matches the
    /// pattern. False without a pattern or a shown result set.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    private bool IsMatchAt(int row, int column)
    {
        if (_pattern is not { } pattern || _pane.ShownSet is not { } set || !set.InSearchScope(column))
        {
            return false;
        }

        return GridSearch.IsMatch(set.Rows[row][column], text => pattern.Count(text) > 0);
    }
}
