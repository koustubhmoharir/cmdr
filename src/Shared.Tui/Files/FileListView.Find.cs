using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The find session of <see cref="FileListView"/>: the search's folders, the directory rows that are collapsed and the folders left out of it. A
/// session starts with <see cref="Search"/> and ends with an empty search, a cancel or a load. Within it the tree keys (Left and Right) and the
/// scope keys (Alt+Left and Alt+Right) never change the folder shown.
/// </summary>
public sealed partial class FileListView
{
    /// <summary>
    /// Narrows the search to a folder of the results, such as a directory row's: the same words are searched in it, and the folder is the one
    /// <see cref="ScopeBack"/> goes back to. A search that is not running does nothing.
    /// </summary>
    /// <param name="folder">The full path of the folder, which is a folder of the results.</param>
    public void Narrow(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (_disposed || !IsSearching || IsGiven)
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
    /// Leaves a folder out of the rest of this find session: the folder and what is below it are not listed, and the search runs again without
    /// them. The cursor goes to the row after the folder's rows, or else to the row before. Does nothing unless the cursor is on a folder of the results.
    /// </summary>
    public void HideCurrent()
    {
        if (_disposed || !IsSearching || IsGiven || IsLoading || Current is not { } entry || !entry.IsFolder)
        {
            return;
        }

        int index = _cursor;
        int after = index + 1;
        while (after < _shown.Length && FindRows.IsUnder(_shown[after].Entry.FullPath, entry.FullPath))
        {
            after++;
        }

        FindRow? target = after < _shown.Length ? _shown[after] : index > 0 ? _shown[index - 1] : null;
        _excluded.Add(entry.FullPath);
        ReplaceFound(target?.Entry.FullPath, target?.Line?.LineNumber, index);
        RepeatSearch();
        Notify();
    }

    // Begins a find session of the kind given (a Given session when given), unless one of that kind runs: a name or content search continues the
    // session it is in, while a Given session is one of its own. So a find that replaces a Given session, or a Given session that replaces a find,
    // starts with no folder hidden, no directory row collapsed and no folder searched but the one shown. The folder shown is remembered when a
    // session starts from the listing; one that replaces another keeps the memo that other one took.
    private void BeginFindSession(bool given)
    {
        if (IsSearching && IsGiven == given)
        {
            return;
        }

        if (!IsSearching)
        {
            _memos[Folder] = CaptureMemo();
        }

        _collapsed.Clear();
        _excluded.Clear();
        _scopes.Clear();
        _scopes.Add(Folder);
        _scopeIndex = 0;
        _expandAll = false;
    }

    // Whether the find session shows the rows the owner gives (see ShowGiven).
    private bool IsGiven => SearchMode == FindMode.Given;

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

    // Left in a find session: a row that can be collapsed (a directory row, or a file row of a content search) collapses when it is expanded; any
    // other row goes to the row that holds it, one level up. A row at the top has none, and nothing happens. In a Given session that shows every
    // row expanded, a directory row does not collapse, and Left goes to the row that holds it.
    private void LeftInFind()
    {
        if (IsLoading || Current is not { } entry)
        {
            return;
        }

        FindRow row = _shown[_cursor];
        if (!_expandAll && FindRows.CanCollapse(row) && _collapsed.Add(entry.FullPath))
        {
            ShowRowsKeeping(entry.FullPath);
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
        if (IsLoading || Current is not { } entry)
        {
            return;
        }

        FindRow row = _shown[_cursor];
        if (row.Line is { } line)
        {
            LinePreviewRequested?.Invoke(entry, line);
            return;
        }

        if (FindRows.CanCollapse(row))
        {
            // A Given session that shows every row expanded does not expand a row either: the row is expanded, and Right goes to its first row.
            if (!_expandAll && _collapsed.Remove(entry.FullPath))
            {
                ShowRowsKeeping(entry.FullPath);
            }
            else if (_cursor + 1 < _shown.Length && _shown[_cursor + 1].Depth > row.Depth)
            {
                MoveCursorTo(_cursor + 1);
            }

            return;
        }

        if (!entry.IsFolder)
        {
            PreviewRequested?.Invoke(entry);
        }
    }

    // Searches the folder now in the scope, with the same words, in place of the results. It is a new search of the words in that folder, so the
    // results are cleared as a new search clears them.
    private void RunScope()
    {
        CancelLoad();
        _searchKeepsCursor = false;
        ResetNameWidth();
        ClearResults();
        StartSearchWorker(publishPartial: true);
        Notify();
    }

    // Derives the rows shown again after a directory row was collapsed or expanded, keeping the cursor on the row with the path when it is still shown.
    private void ShowRowsKeeping(string path)
    {
        ShowRows();
        int index = IndexOfPath(path);
        _cursor = index >= 0 ? index : Math.Clamp(_cursor, 0, Math.Max(0, _entries.Length - 1));
        Measure();
        _rows.SetContentHeight(_entries.Length);
        EnsureCursorVisible();
        FitName();
        Notify();
    }
}
