using Shared.Core;
using Terminal.Gui.Editor.Document;

namespace Shared.Tui;

/// <summary>
/// The search of a text area: the search bar, its query and compiled pattern, the matches of the text, and the moves to them. The text is given
/// by a function, so that one search serves every editor of a window (dbx has one editor per query tab). The window places <see cref="Bar"/> and
/// shows its row through the callback, as it does for the tree's search.
/// </summary>
/// <remarks>
/// <para>
/// <b>Query.</b> Each change of the bar's text or options compiles the pattern and moves to the first match at or after the origin, inclusive.
/// The origin is the caret when the bar opened, or the start of the match that the last explicit move (F3 or Shift+F3) reached. Typing does not
/// move the origin, so typing letter by letter never passes a match that still fits.
/// </para>
/// <para>
/// <b>Moves.</b> <see cref="Find"/> goes to the next match after the selection's end, or the previous one before its start (the caret when
/// nothing is selected), and wraps at either end, which the status says. A match is selected and scrolled into view; one that the scroll had to bring
/// into view, or that a bar opened by the move would hide, is shown in the middle of the rows. Every match is painted while the bar is open, in the
/// searched area only (see <see cref="Sync"/>).
/// </para>
/// <para>
/// <b>Opening.</b> A selection on one line seeds the field with its text; otherwise the field holds the last query. The matches are cached for the
/// pattern and the document's version, so a move does not search the text again. An edit makes them stale, and the next move or the next opening
/// searches again.
/// </para>
/// <para>
/// <b>Closing.</b> Esc in the field clears it, and then closes the bar. <see cref="Close"/> keeps the last non-empty query, and gives the focus back
/// to the text when the field had it. <see cref="HandleEscape"/> closes the bar for Esc in the text.
/// </para>
/// </remarks>
public sealed class TextAreaSearch
{
    /// <summary>The bar's status for a pattern that does not compile.</summary>
    public const string InvalidPattern = "invalid pattern";

    /// <summary>The bar's status for a search with no match in the text.</summary>
    public const string NoMatches = "No matches";

    /// <summary>The bar's status for a pattern that timed out.</summary>
    public const string TimedOut = "Search timed out";

    private const string Wrapped = ", wrapped";

    /// <summary>The highlights of an area that the search does not show: none.</summary>
    private static readonly IReadOnlyList<SearchMatch> NoHighlights = [];

    private readonly Func<TextArea?> _text;
    private readonly Action<bool> _showBar;

    // The text area that the matches are painted in (see Sync), or null.
    private TextArea? _highlighted;
    private SearchQuery _lastQuery = new(string.Empty, false, false, false);
    private SearchPattern? _pattern;
    private string? _error;
    private bool _open;
    private int _origin;

    // The query the pattern was compiled for. The pattern is compiled again only when the bar's query differs from it.
    private SearchQuery? _compiledFor;

    // The matches of the last search, with the text and the pattern and the document's version they were made for.
    private TextArea? _cachedText;
    private TextDocument? _cachedDocument;
    private SearchPattern? _cachedPattern;
    private ITextSourceVersion? _cachedVersion;
    private IReadOnlyList<SearchMatch> _cachedMatches = [];

    /// <summary>Creates the search. The bar is hidden until a search opens.</summary>
    /// <param name="text">Returns the text area that is searched, or null when none is shown.</param>
    /// <param name="showBar">Shows (true) or hides (false) the bar's row. The window also sets <see cref="Bar"/>'s visibility.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public TextAreaSearch(Func<TextArea?> text, Action<bool> showBar)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(showBar);

        _text = text;
        _showBar = showBar;
        Bar = new SearchBar();
        Bar.QueryChanged += OnQueryChanged;
        Bar.FocusPaneRequested += () => _text()?.SetFocus();
        Bar.Closed += Close;
        Bar.FindRequested += backward => Find(next: !backward);
    }

    /// <summary>The search bar. The window places it on the row above the hints or the detail line.</summary>
    public SearchBar Bar { get; }

    /// <summary>Whether the search bar is open. A closed bar has no pattern.</summary>
    public bool IsOpen => _open;

    /// <summary>
    /// The pattern compiled for the bar's query, or null when the query is empty or does not compile (see <see cref="Error"/>). Replace uses it,
    /// so that the query is not compiled twice.
    /// </summary>
    public SearchPattern? Pattern
    {
        get
        {
            EnsureCompiled();
            return _pattern;
        }
    }

    /// <summary>The bar's error for a query that does not compile (<see cref="InvalidPattern"/>), or null.</summary>
    public string? Error
    {
        get
        {
            EnsureCompiled();
            return _error;
        }
    }

    /// <summary>
    /// The matches of the pattern in the text, left to right. They are cached for the pattern and the document's version, so a repeated call
    /// does not search again. Empty when there is no pattern, no text, or the pattern timed out.
    /// </summary>
    public IReadOnlyList<SearchMatch> Matches
    {
        get
        {
            EnsureCompiled();
            TextArea? text = _text();
            if (_pattern is null || text?.Document is not { } document)
            {
                return [];
            }

            ITextSourceVersion? version = document.Version;
            if (ReferenceEquals(_cachedText, text) && ReferenceEquals(_cachedDocument, document) && ReferenceEquals(_cachedPattern, _pattern)
                && version is not null && _cachedVersion is not null && _cachedVersion.CompareAge(version) == 0)
            {
                return _cachedMatches;
            }

            _cachedMatches = _pattern.Matches(text.Text);
            _cachedText = text;
            _cachedDocument = document;
            _cachedPattern = _pattern;
            _cachedVersion = version;
            return _cachedMatches;
        }
    }

    /// <summary>
    /// Opens the bar with a query. A selection on one line seeds the field with its text; otherwise the field holds the last query. The origin
    /// becomes the caret. When the bar is already open, only a seeding selection changes the field, and the field takes the focus when
    /// <paramref name="focusBar"/> is true, with its text selected.
    /// </summary>
    /// <param name="focusBar">True to give the focus to the bar's field.</param>
    public void Open(bool focusBar) => Show(focusBar, seed: true);

    /// <summary>
    /// Opens the bar with the last query, or keeps the field's text when it is open, without a seed from the selection and without the focus. Replace
    /// uses it, so that its query is the one the bar shows.
    /// </summary>
    public void Reveal() => Show(focusBar: false, seed: false);

    /// <summary>
    /// Moves to the next match after the selection's end (or the caret), or to the previous one before the selection's start, and says where it
    /// is. With the bar closed and a last query, the bar reopens with it, without the focus, and the move is made. With no last query and a closed
    /// bar, nothing happens. The match reached becomes the origin of the typing.
    /// </summary>
    /// <param name="next">True for the next match, false for the previous one.</param>
    public void Find(bool next)
    {
        // A move that opens the bar takes a row of the text, which the selection does not know yet (see Select).
        bool opening = !_open;
        if (opening)
        {
            if (_lastQuery.Text.Length == 0)
            {
                return;
            }

            Show(focusBar: false, seed: false);
        }

        EnsureCompiled();
        TextArea? text = _text();
        if (text is null || _pattern is null)
        {
            Sync();
            return;
        }

        IReadOnlyList<SearchMatch> matches = Matches;
        if (matches.Count == 0)
        {
            Bar.SetStatus(_pattern.TimedOut ? TimedOut : NoMatches);
            Sync();
            return;
        }

        int caret = text.HasSelection ? (next ? text.SelectionEnd : text.SelectionStart) : text.CaretOffset;
        int index = next ? IndexOfFirst(matches, match => match.Start >= caret) : IndexOfLast(matches, match => match.Start < caret);
        bool wrapped = index < 0;
        if (wrapped)
        {
            index = next ? 0 : matches.Count - 1;
        }

        _origin = matches[index].Start;
        Select(text, matches, index, wrapped, opening);
    }

    /// <summary>
    /// Opens the bar with a query, without the focus, and selects the first match that starts at or after an offset, with the caret at the
    /// offset before it. The query is the one the bar keeps for the next moves. The search does not wrap: when no match starts at or after the
    /// offset, nothing is selected and false is returned, since the offset is a place the caller chose.
    /// </summary>
    /// <param name="query">The query of the search.</param>
    /// <param name="offset">The offset of the text where the match is looked for.</param>
    /// <returns>True when a match was selected.</returns>
    public bool FindAt(SearchQuery query, int offset)
    {
        TextArea? text = _text();
        if (text is null)
        {
            return false;
        }

        text.ClearSelection();
        text.CaretOffset = offset;
        bool opening = !_open;
        Show(focusBar: false, seed: false);
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        Bar.SetQuery(query);
        EnsureCompiled();
        IReadOnlyList<SearchMatch> matches = Matches;
        int index = IndexOfFirst(matches, match => match.Start >= offset);
        if (index < 0)
        {
            RefreshStatus();
            Sync();
            return false;
        }

        _origin = matches[index].Start;
        Select(text, matches, index, wrapped: false, opening);
        return true;
    }

    /// <summary>
    /// Closes the bar: remembers its text, keeps the last non-empty query, gives the focus back to the text when the field had it, and hides the
    /// bar's row. Does nothing when the bar is closed.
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
        _error = null;
        _compiledFor = null;
        Bar.SetStatus(string.Empty);
        if (hadFocus)
        {
            _text()?.SetFocus();
        }

        _showBar(false);
        Sync();
    }

    /// <summary>
    /// Shows the highlights of the matches in the searched text area while the bar is open, and removes them from the area that is no longer
    /// searched, so that no area keeps a highlight after the search closed or moved to another area. Each area gets the matches only while it is
    /// the one returned by the text function, so an area that stops being searched shows nothing even before this removes its highlights. Call it
    /// when the area that the text function returns may have changed; the searches call it themselves.
    /// </summary>
    public void Sync()
    {
        TextArea? text = _open ? _text() : null;
        if (!ReferenceEquals(text, _highlighted))
        {
            if (_highlighted is { } previous)
            {
                previous.MatchSource = null;
            }

            _highlighted = text;
            if (text is not null)
            {
                text.MatchSource = () => ReferenceEquals(_text(), text) ? Matches : NoHighlights;
            }
        }

        // The matches can change without the caret moving, for example when a query finds nothing, so the area is drawn again.
        _highlighted?.SetNeedsDraw();
    }

    /// <summary>
    /// Esc in the text: closes an open bar and returns true. With the bar closed it does nothing and returns false, so that the window's Esc
    /// is not taken.
    /// </summary>
    /// <returns>True when the bar was open and is now closed.</returns>
    public bool HandleEscape()
    {
        if (!_open)
        {
            return false;
        }

        Close();
        return true;
    }

    /// <summary>
    /// Opens the bar, or changes its seeded query, then compiles the query and reports the status without a move.
    /// </summary>
    /// <param name="focusBar">True to give the focus to the bar's field.</param>
    /// <param name="seed">Whether a selection on one line seeds the field.</param>
    private void Show(bool focusBar, bool seed)
    {
        TextArea? text = _text();
        if (text is null)
        {
            return;
        }

        string? selected = seed ? OneLineSelection(text) : null;
        if (!_open)
        {
            _open = true;
            _origin = text.CaretOffset;
            Bar.SetQuery(selected is null ? _lastQuery : _lastQuery with { Text = selected });
            _showBar(true);
            EnsureCompiled();
            RefreshStatus();
        }
        else if (selected is not null)
        {
            _origin = text.CaretOffset;
            Bar.SetQuery(Bar.Query with { Text = selected });
            EnsureCompiled();
            RefreshStatus();
        }

        Sync();
        if (focusBar)
        {
            Bar.FocusField(selectAll: true);
        }
    }

    /// <summary>Every change of the bar's text or options: compiles the query and moves to the first match at or after the origin.</summary>
    /// <param name="query">The query in the bar.</param>
    private void OnQueryChanged(SearchQuery query)
    {
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        EnsureCompiled();
        TextArea? text = _text();
        if (_pattern is null || text is null)
        {
            Bar.SetStatus(_error ?? string.Empty);
            Sync();
            return;
        }

        IReadOnlyList<SearchMatch> matches = Matches;
        if (matches.Count == 0)
        {
            Bar.SetStatus(_pattern.TimedOut ? TimedOut : NoMatches);
            Sync();
            return;
        }

        int origin = Math.Min(_origin, text.Document?.TextLength ?? 0);
        int index = IndexOfFirst(matches, match => match.Start >= origin);
        bool wrapped = index < 0;
        Select(text, matches, wrapped ? 0 : index, wrapped);
    }

    /// <summary>
    /// Compiles the bar's query into <see cref="Pattern"/> and <see cref="Error"/> when it differs from the query compiled last. Nothing is
    /// compiled while the bar is closed.
    /// </summary>
    private void EnsureCompiled()
    {
        if (!_open)
        {
            return;
        }

        SearchQuery query = Bar.Query;
        if (_compiledFor == query)
        {
            return;
        }

        _compiledFor = query;
        _pattern = SearchPattern.Create(query, out string? error);
        _error = error is null ? null : InvalidPattern;
    }

    /// <summary>Shows the status of the query without a move: the error, no matches, or nothing.</summary>
    private void RefreshStatus()
    {
        if (_pattern is null)
        {
            Bar.SetStatus(_error ?? string.Empty);
            return;
        }

        if (Matches.Count > 0)
        {
            Bar.SetStatus(string.Empty);
            return;
        }

        Bar.SetStatus(_pattern.TimedOut ? TimedOut : NoMatches);
    }

    /// <summary>
    /// Selects a match, scrolls it into view, and shows its place in the matches on the bar. A match that the selection scrolled into view is
    /// brought to the middle of the rows, so that the text around it can be read; a match that was on the screen is not moved.
    /// </summary>
    /// <param name="text">The text area.</param>
    /// <param name="matches">The matches.</param>
    /// <param name="index">The index of the match to select.</param>
    /// <param name="wrapped">Whether the move wrapped past an end of the text.</param>
    /// <param name="barOpened">Whether the move opened the bar. The bar takes a row of the text when it is laid out, after this move, so a match on the
    /// last row of the text would be hidden under it; such a match is brought to the middle, as a match that the scroll brought into view is.</param>
    private void Select(TextArea text, IReadOnlyList<SearchMatch> matches, int index, bool wrapped, bool barOpened = false)
    {
        SearchMatch match = matches[index];
        int top = text.Viewport.Y;
        text.SelectRange(match.Start, match.Length);
        if (text.Viewport.Y != top)
        {
            text.CenterCaretRow();
        }
        else if (barOpened && text.Viewport.Height > 1 && text.CaretVisibleRow - text.Viewport.Y >= text.Viewport.Height - 1)
        {
            text.CenterCaretRow();
        }

        Bar.SetStatus($"{index + 1} of {matches.Count}" + (wrapped ? Wrapped : string.Empty));
        Sync();
    }

    /// <summary>The text of the selection when it is on one line and not empty, else null.</summary>
    /// <param name="text">The text area.</param>
    private static string? OneLineSelection(TextArea text)
    {
        if (!text.HasSelection)
        {
            return null;
        }

        string selected = text.SelectedText;
        return selected.Length > 0 && selected.IndexOfAny(['\r', '\n']) < 0 ? selected : null;
    }

    /// <summary>The index of the first match that satisfies the test, or -1.</summary>
    private static int IndexOfFirst(IReadOnlyList<SearchMatch> matches, Func<SearchMatch, bool> test)
    {
        for (int i = 0; i < matches.Count; i++)
        {
            if (test(matches[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The index of the last match that satisfies the test, or -1.</summary>
    private static int IndexOfLast(IReadOnlyList<SearchMatch> matches, Func<SearchMatch, bool> test)
    {
        for (int i = matches.Count - 1; i >= 0; i--)
        {
            if (test(matches[i]))
            {
                return i;
            }
        }

        return -1;
    }
}
