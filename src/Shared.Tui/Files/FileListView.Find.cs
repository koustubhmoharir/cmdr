using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The find session of <see cref="FileListView"/>: the search's folders, the directory rows that are collapsed and the folders left out of it. A
/// session starts with a search from a listing and ends with <see cref="EndFind"/>, a cancel or a load. Within it the tree keys (Left and Right) and
/// the scope keys (Alt+Left and Alt+Right) never change the folder shown.
/// </summary>
public sealed partial class FileListView
{
    /// <summary>
    /// Narrows the search to a folder of the results, such as a directory row's or the header's: the same words are searched in it, and the folder is the
    /// one <see cref="ScopeBack"/> goes back to. The folder need not be below <see cref="Folder"/>. Does nothing outside a find session, in an empty find
    /// (which runs no search), and when the search is in that folder already.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    public void Narrow(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (_disposed || !IsSearching || IsEmptyFind || SameFolder(folder, SearchScope))
        {
            return;
        }

        _scopes.RemoveRange(_scopeIndex + 1, _scopes.Count - _scopeIndex - 1);
        _scopes.Add(folder);
        _scopeIndex = _scopes.Count - 1;
        RunScope();
    }

    /// <summary>Searches the folder that this find session searched before the one now, with the same words. Does nothing when there is none.</summary>
    public void ScopeBack()
    {
        if (_disposed || !CanScopeBack)
        {
            return;
        }

        _scopeIndex--;
        RunScope();
    }

    /// <summary>Searches the folder that this find session went back from, again. Does nothing when there is none.</summary>
    public void ScopeForward()
    {
        if (_disposed || !CanScopeForward)
        {
            return;
        }

        _scopeIndex++;
        RunScope();
    }

    /// <summary>
    /// Leaves a folder out of the rest of this find session: the folder and what is below it are not listed, and the search and the owner's rows run
    /// again without them. The cursor goes to the row after the folder's rows, or else to the row before. Does nothing unless the cursor is on a folder
    /// of the rows, and not on a header.
    /// </summary>
    public void HideCurrent()
    {
        if (_disposed || !IsSearching || IsLoading || Current is not { } entry || !entry.IsFolder || _shown[_cursor].IsHeader)
        {
            return;
        }

        int index = _cursor;
        int after = index + 1;
        while (after < _shown.Length && IsUnderFolder(_shown[after], entry.FullPath))
        {
            after++;
        }

        FindRow? target = after < _shown.Length ? _shown[after] : index > 0 ? _shown[index - 1] : null;
        _excluded.Add(entry.FullPath);
        RepeatSearch(target is null ? null : KeyOf(target), index);
        Notify();
    }

    // Begins a find session from a listing: the folder shown is remembered, and the marks are cleared, as a find starts with none. A find that is on already
    // continues, with its folders, hidden folders and collapsed rows.
    private void BeginFindSession()
    {
        if (IsSearching)
        {
            return;
        }

        _memos[Folder] = CaptureMemo();
        _marks.Clear();
        ResetSession();
    }

    // Starts the folders, the hidden folders and the collapsed rows of a find with words afresh: the folder shown is the only one searched.
    private void ResetSession()
    {
        _collapsed.Clear();
        _givenCollapsed.Clear();
        _excluded.Clear();
        _scopes.Clear();
        _scopes.Add(Folder);
        _scopeIndex = 0;
    }

    // Whether the find session is a name find, which lists the names with the owner's rows, with or without words.
    private bool IsNameFind => IsSearching && SearchMode == FindMode.Name;

    // Whether the find session is an empty name find: no words, so it lists the owner's rows only and runs no search.
    private bool IsEmptyFind => IsNameFind && SearchTerms.Length == 0;

    // The row the rows view starts on: the header's row is the first one, except in a content search, whose lines and files are not in columns, so
    // its rows take that row too.
    private int RowsTop => SearchMode == FindMode.Content ? 0 : 1;

    // Changes the mode of the find session, and with it the place of the rows. It is the one place that sets the mode of a session, so that the
    // rows are placed as the mode asks whenever the mode changes.
    private void SetSearchMode(FindMode mode)
    {
        SearchMode = mode;
        _rows.Y = RowsTop;
    }

    // Whether a row is at or below a folder. A header with no folder is below none.
    private static bool IsUnderFolder(FindRow row, string folder) => row.Entry is { } entry && FindRows.IsUnder(entry.FullPath, folder);

    // The group a row is, for its key: the ordinal of a directory row that is not a header, and -1 for every other row (see RowKey).
    private static int GroupOf(FindRow row) => row.IsDirectory && !row.IsHeader ? Math.Max(0, row.Ordinal) : -1;

    // Left in a find session: a row that can be collapsed (a directory row, or a file row of a content search) collapses when it is expanded; any
    // other row goes to the row that holds it, one level up. A row at the top has none, and nothing happens. A header with no folder is a directory row,
    // so it collapses too.
    private void LeftInFind()
    {
        if (IsLoading || _cursor < 0 || _cursor >= _shown.Length)
        {
            return;
        }

        FindRow row = _shown[_cursor];
        if (FindRows.CanCollapse(row) && CollapsedSetOf(row.IsGiven).Add(FindRows.CollapseKey(row)))
        {
            ShowRowsKeeping(KeyOf(row));
            return;
        }

        for (int i = _cursor - 1; i >= 0; i--)
        {
            if (_shown[i].Depth < row.Depth)
            {
                MoveCursorTo(i);
                return;
            }
        }
    }

    // Right in a find session: a row that can be collapsed expands when it is collapsed, and moves to its first row below when it is expanded. On a
    // line row the preview of its file is asked for at the line. A file's preview is asked for, as in a listing; a folder that matched has no rows
    // below it, so Right does nothing there.
    private void RightInFind()
    {
        if (IsLoading || _cursor < 0 || _cursor >= _shown.Length)
        {
            return;
        }

        FindRow row = _shown[_cursor];
        if (row.Entry is { } entry && row.Line is { } line)
        {
            EndTypeAhead();
            LinePreviewRequested?.Invoke(entry, line);
            return;
        }

        if (FindRows.CanCollapse(row))
        {
            if (CollapsedSetOf(row.IsGiven).Remove(FindRows.CollapseKey(row)))
            {
                ShowRowsKeeping(KeyOf(row));
            }
            else if (_cursor + 1 < _shown.Length && _shown[_cursor + 1].Depth > row.Depth)
            {
                MoveCursorTo(_cursor + 1);
            }

            return;
        }

        if (row.Entry is { IsFolder: false } file)
        {
            EndTypeAhead();
            PreviewRequested?.Invoke(file);
        }
    }

    /// <summary>
    /// Whether Right would ask for a preview of the cursor's row now: a file in a listing, and in a find a line row, or a file row that has no rows
    /// to expand. False on a header, on a folder, and while the list loads.
    /// </summary>
    public bool CanPreviewCurrent
    {
        get
        {
            if (IsLoading || _cursor < 0 || _cursor >= _shown.Length || Current is not { } entry || _shown[_cursor].IsHeader) return false;
            if (!IsSearching) return !entry.IsFolder;
            FindRow row = _shown[_cursor];
            return row.Line is not null || (!FindRows.CanCollapse(row) && !entry.IsFolder);
        }
    }

    /// <summary>Asks for the preview of the cursor's row, as Right does. Nothing happens when <see cref="CanPreviewCurrent"/> is false.</summary>
    public void PreviewCurrent()
    {
        if (!CanPreviewCurrent) return;
        if (IsSearching)
        {
            RightInFind();
        }
        else
        {
            EndTypeAhead();
            PreviewRequested?.Invoke(Current!);
        }
    }

    // Whether the collapse and expand all may act: a find session that is not loading, and a list not disposed.
    private bool CanRunCollapseAll => !_disposed && IsSearching && !IsLoading;

    /// <summary>
    /// Whether a row of the find can be collapsed: a directory row, a header with a folder included, or a file row of a content search with lines. False
    /// outside a find session, while loading, and after dispose.
    /// </summary>
    public bool CanCollapseAll => CanRunCollapseAll && _listed.Any(FindRows.CanCollapse);

    /// <summary>
    /// Whether a row of the find is collapsed, in either part of the rows. The rows that are not listed are not counted. False outside a find session,
    /// while loading, and after dispose.
    /// </summary>
    public bool IsAnyCollapsed => CanRunCollapseAll
        && _listed.Any(row => FindRows.CanCollapse(row) && CollapsedSetOf(row.IsGiven).Contains(FindRows.CollapseKey(row)));

    /// <summary>
    /// Collapses every row of the find that can be collapsed (see <see cref="CanCollapseAll"/>). The cursor goes to the depth-zero row that holds its
    /// row, since the rows below a collapsed row are hidden. Does nothing when no row can be collapsed.
    /// </summary>
    public void CollapseAll()
    {
        if (!CanCollapseAll)
        {
            return;
        }

        // The cursor's row may be below a folder that is collapsed now, so it goes to the depth-zero row above it, which always stays shown.
        int index = Math.Clamp(_cursor, 0, _shown.Length - 1);
        while (index > 0 && _shown[index].Depth > 0)
        {
            index--;
        }

        RowKey holder = KeyOf(_shown[index]);
        foreach (FindRow row in _listed.Where(FindRows.CanCollapse))
        {
            CollapsedSetOf(row.IsGiven).Add(FindRows.CollapseKey(row));
        }

        ShowRowsKeeping(holder);
    }

    /// <summary>
    /// Expands every row of the find that can be collapsed, and so the rows below them come back. The cursor keeps its row. Only the keys of the rows
    /// listed are removed from the sets, so a folder that is not listed keeps its collapsed state. Does nothing outside a find session.
    /// </summary>
    public void ExpandAll()
    {
        if (!CanRunCollapseAll || CursorKey is not { } cursor)
        {
            return;
        }

        foreach (FindRow row in _listed.Where(FindRows.CanCollapse))
        {
            CollapsedSetOf(row.IsGiven).Remove(FindRows.CollapseKey(row));
        }

        ShowRowsKeeping(cursor);
    }

    /// <summary>
    /// Expands all the rows when any of them is collapsed (see <see cref="IsAnyCollapsed"/>), and collapses all of them otherwise. This is what Alt+0 does.
    /// </summary>
    public void ToggleCollapseAll()
    {
        if (IsAnyCollapsed)
        {
            ExpandAll();
        }
        else
        {
            CollapseAll();
        }
    }

    // Searches the folder now in the scope, with the same words, in place of the results. It is a new search of the words in that folder, so the results
    // are cleared as a new search clears them, and the owner gives its rows for the folder.
    private void RunScope()
    {
        CancelLoad();
        EndTypeAhead();
        _searchKeepsCursor = false;
        ResetNameWidth();
        AskGiven();
        ClearResults();
        StartSearchWorker(publishPartial: true);
        Notify();
    }

    // Derives the rows shown again after a directory row was collapsed or expanded, keeping the cursor on the row it was on when it is still shown.
    // The user acted on the row, so the cursor stays on it as results arrive, as it does after a move.
    private void ShowRowsKeeping(RowKey key)
    {
        _searchKeepsCursor = true;
        ShowRows();
        int index = IndexOfRow(key);
        _cursor = index >= 0 ? index : Math.Clamp(_cursor, 0, Math.Max(0, _entries.Length - 1));
        _typeAhead.Anchor = _cursor;
        Measure();
        _rows.SetContentHeight(_entries.Length);
        EnsureCursorVisible();
        FitName();
        Notify();
    }

    // The identity of a row shown, which the cursor is kept by: its part (the owner's rows, or the results with the header), its path, for a line row its
    // line, and for a group its ordinal among the groups of its folder, so that two groups of one folder are two rows, and a group is not an item of its
    // folder. The same folder can be a row in both parts, so the path alone does not say which row it is. A header with no folder has no path.
    private sealed record RowKey(bool IsGiven, string? Path, int? Line, int Group);

    private static RowKey KeyOf(FindRow row) => new(row.IsGiven, row.Entry?.FullPath, row.Line?.LineNumber, GroupOf(row));

    // The key of the cursor's row, or null when no row is shown.
    private RowKey? CursorKey => _cursor >= 0 && _cursor < _shown.Length ? KeyOf(_shown[_cursor]) : null;

    // Whether a row is the folder of a path, where a row with no folder is the one with no path.
    private static bool IsFolderRow(FindRow row, string? path) =>
        row.Entry is { } entry ? path is not null && PathComparison.Comparer.Equals(entry.FullPath, path) : path is null;

    // The index among the rows shown of the row a key stands for: the row of its part with its path, line and group; for a group that is gone, the first
    // item shown under its folder in its part; else the row of its part with its path; else the row with its path in the other part, which is where a row
    // goes when it leaves its part. -1 when none is shown.
    private int IndexOfRow(RowKey key)
    {
        int index = Array.FindIndex(_shown, row => row.IsGiven == key.IsGiven && IsFolderRow(row, key.Path) && row.Line?.LineNumber == key.Line && GroupOf(row) == key.Group);
        if (index < 0 && key.Group >= 0 && key.Path is { } folder)
        {
            index = Array.FindIndex(_shown, row => row.IsGiven == key.IsGiven && !row.IsDirectory && IsUnderFolder(row, folder));
        }

        if (index < 0)
        {
            index = Array.FindIndex(_shown, row => row.IsGiven == key.IsGiven && IsFolderRow(row, key.Path));
        }

        if (index < 0)
        {
            index = Array.FindIndex(_shown, row => IsFolderRow(row, key.Path));
        }

        return index;
    }

    // The directory rows collapsed in one part of the rows. An empty find's owner's rows keep the owner's set, and a find with words keeps its own sets, so
    // a folder that is in both parts collapses in each of them on its own.
    private HashSet<string> CollapsedSetOf(bool given) => given ? (IsEmptyFind ? GivenCollapsed : _givenCollapsed) : _collapsed;

    // The rows shown of a list of rows: those not below a collapsed row. The owner's rows come first in a list, so each part is one run of rows, which is
    // shown with the collapsed rows of its own part.
    private List<FindRow> VisibleOf(IReadOnlyList<FindRow> listed) =>
    [
        .. FindRows.Visible(listed.Where(row => row.IsGiven).ToList(), CollapsedSetOf(given: true)),
        .. FindRows.Visible(listed.Where(row => !row.IsGiven).ToList(), CollapsedSetOf(given: false)),
    ];

    // The index of the first row shown that is a match: a file, or a directory row with matched characters. A row that is not one, such as a header, is
    // passed over, and with no match the cursor goes to the first row.
    private int FirstMatchOf(IReadOnlyList<FindRow> listed) =>
        Math.Max(0, VisibleOf(listed).FindIndex(row => !row.IsDirectory || row.Matched.Count > 0));
}
