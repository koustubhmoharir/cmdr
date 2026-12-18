using Shared.Core;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Dbx.Tui;

/// <summary>
/// The search of the Tables and views tab, as the results grid's search (<see cref="GridSearchController"/>) and cfgedit's tree search: Ctrl+F opens
/// the tab's search bar on its last row with the field focused; F3 and Shift+F3 go to the next and previous match after and before the cursor's line,
/// wrapping and saying so. The matches of the open bar are highlighted in the outline; the current match is the one the last move went to.
/// </summary>
/// <remarks>
/// The search reads the loaded text of the outline, collapsed parts included (see <see cref="CatalogOutline.Targets"/>), and never loads anything.
/// A match inside a collapsed object or section opens it. The bar keeps its query when the outline changes (details arriving, the filter, a refresh);
/// only the current match is dropped then, and the highlights follow the lines at the next draw.
/// </remarks>
internal sealed partial class TablesAndViewsView
{
    // The search bar: the tab's last row, hidden until a search opens. The outline gives it the row while it is open (see OpenSearch).
    private readonly SearchBar _bar = new();

    // The last non-empty query, kept for F3 and Shift+F3 after the bar closes; the pattern of the open bar, null when its query is empty or invalid.
    private SearchQuery _lastQuery = new(string.Empty, false, false, false);
    private SearchPattern? _pattern;
    private bool _searchOpen;

    // The line the last move went to, or -1. It is dropped by any change of the outline and of the query, and when the bar closes.
    private int _currentMatch = -1;

    /// <summary>Whether the search bar is open, for the tests.</summary>
    internal bool SearchOpen => _searchOpen;

    /// <summary>The search bar, for the tests.</summary>
    internal SearchBar SearchBox => _bar;

    /// <inheritdoc/>
    public override SearchBar? FindBar => _bar;

    /// <summary>The line of the current match, or -1 when there is none; the outline draws it in the current-match colours.</summary>
    internal int CurrentMatchLine => _currentMatch;

    /// <summary>
    /// The matches of the open search in the text of a line, as the outline draws the text; none when the bar is closed or its query is empty or
    /// invalid. The outline draws them, and the tests read them.
    /// </summary>
    /// <param name="line">The index of the line.</param>
    internal IReadOnlyList<SearchMatch> MatchesOf(int line)
    {
        if (_pattern is not { } pattern)
        {
            return [];
        }

        IReadOnlyList<OutlineLine> lines = Lines();
        return line < 0 || line >= lines.Count ? [] : pattern.Matches(lines[line].Text);
    }

    // Places the bar on the tab's last row, hidden. Called once by the constructor, after the filter and the outline are added.
    private void InitSearch()
    {
        _bar.X = 0;
        _bar.Y = Pos.AnchorEnd(1);
        _bar.Width = Dim.Fill();
        _bar.Height = 1;
        _bar.Visible = false;
        Add(_bar);

        // The bar's events, as the grid's search takes them: Enter, Tab and Shift+Tab give the focus to the outline and move to the next match.
        _bar.QueryChanged += OnSearchQuery;
        _bar.FocusPaneRequested += () =>
        {
            _ = _area.SetFocus();
            Find(next: true);
        };
        _bar.Closed += CloseSearch;
        _bar.FindRequested += backward => Find(next: !backward);
    }

    // The keys of the search, whichever part of the tab has the focus. Ctrl+F opens the bar with its field focused; F3 and Shift+F3 move to a match.
    private bool OnSearchKey(Key key)
    {
        if (key == Key.F.WithCtrl)
        {
            OpenSearch(focusBar: true);
            return true;
        }

        if (key == Key.F3)
        {
            Find(next: true);
            return true;
        }

        if (key == Key.F3.WithShift)
        {
            Find(next: false);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Opens the bar with the last query, and gives the bar's field the focus with its text selected when <paramref name="focusBar"/> is true. An open
    /// bar is only focused. The outline gives the bar its row, so it shrinks by one.
    /// </summary>
    /// <param name="focusBar">True to focus the field.</param>
    private void OpenSearch(bool focusBar)
    {
        if (!_searchOpen)
        {
            _searchOpen = true;
            _bar.SetQuery(_lastQuery);
            _pattern = Compile(_lastQuery);
            _bar.Visible = true;
            _area.Height = Dim.Fill(1);
            SetNeedsLayout();
            EnsureCursorVisible();
        }

        if (focusBar)
        {
            _bar.FocusField(selectAll: true);
        }

        _area.SetNeedsDraw();
    }

    /// <summary>
    /// Closes the bar: its text is remembered, the last non-empty query is kept for F3 and Shift+F3 (with the bar's options), the current match is
    /// dropped and the outline takes its row back. The focus goes to the outline when the bar had it. Does nothing when the bar is closed.
    /// </summary>
    private void CloseSearch()
    {
        if (!_searchOpen)
        {
            return;
        }

        _bar.RememberQuery();
        SearchQuery query = _bar.Query;
        _lastQuery = query.Text.Length > 0
            ? query
            : _lastQuery with { CaseSensitive = query.CaseSensitive, WholeWord = query.WholeWord, Regex = query.Regex };

        bool hadFocus = _bar.HasFieldFocus;
        _searchOpen = false;
        _pattern = null;
        _currentMatch = -1;
        _bar.SetStatus(string.Empty);
        if (hadFocus)
        {
            _ = _area.SetFocus();
        }

        _bar.Visible = false;
        _area.Height = Dim.Fill(0);
        SetNeedsLayout();
        EnsureCursorVisible();
        _area.SetNeedsDraw();
    }

    // Every change of the bar's text or options: the query is compiled, and the highlights follow at the next draw. Nothing moves.
    private void OnSearchQuery(SearchQuery query)
    {
        _currentMatch = -1;
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        _pattern = Compile(query);
        _area.SetNeedsDraw();
    }

    // Compiles a query for the bar. An invalid pattern is shown in the bar and matches nothing; an empty query compiles to null, without a message.
    private SearchPattern? Compile(SearchQuery query)
    {
        SearchPattern? pattern = SearchPattern.Create(query, out string? error);
        _bar.SetStatus(error is null ? string.Empty : GridSearchController.InvalidPattern);
        return pattern;
    }

    // Moves to the next (or previous) match after (before) the cursor's line. With the bar closed, the last query reopens it and the move happens;
    // with no query, nothing happens. The search wraps and says so; no match and a timed-out pattern are messages.
    private void Find(bool next)
    {
        if (!_searchOpen)
        {
            if (_lastQuery.Text.Length == 0)
            {
                return;
            }

            OpenSearch(focusBar: false);
        }

        if (_pattern is not { } pattern)
        {
            return;
        }

        OutlinePosition from = _outline.PositionOfLine(_cursor, _area.Viewport.Width);
        OutlineTarget? found = _outline.FindTarget(from, next, target => target.Texts.Any(text => pattern.Count(text) > 0), out bool wrapped);
        if (pattern.TimedOut)
        {
            _showMessage(GridSearchController.TimedOut);
            return;
        }

        if (found is null)
        {
            _showMessage(GridSearchController.NoMatches);
            return;
        }

        GoTo(found, pattern);
        if (wrapped)
        {
            _showMessage(GridSearchController.Wrapped);
        }
    }

    // Goes to a target: what hides it is opened, the cursor moves to its line, the line is the current match, and the line is scrolled to its match.
    private void GoTo(OutlineTarget target, SearchPattern pattern)
    {
        int line = _outline.Reveal(target, _area.Viewport.Width);
        _cursor = line;
        _currentMatch = line;
        ScrollToMatch(line, pattern);
        EnsureCursorVisible();
        _area.SetNeedsDraw();
    }

    // Scrolls sideways so that the first match of the line is in view, when the text drawn has one (a match in a cell cut to its width is not).
    private void ScrollToMatch(int line, SearchPattern pattern)
    {
        string text = Lines()[line].Text;
        IReadOnlyList<SearchMatch> matches = pattern.Matches(text);
        if (matches.Count == 0)
        {
            return;
        }

        SearchMatch first = matches[0];
        int start = TextWidth.Columns(text[..first.Start]);
        int end = start + TextWidth.Columns(text[first.Start..first.End]);
        int width = _area.Viewport.Width;
        if (start < _left)
        {
            _left = start;
        }
        else if (end > _left + width)
        {
            _left = Math.Max(0, end - width);
        }
    }
}
