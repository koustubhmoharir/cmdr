using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The content mode of the find session of <see cref="FileListView"/>: the text of the files below the folder, searched with the editors' pattern
/// (see <see cref="ContentSearch"/>). The session, its folders and its rows are those of the name search; a file's matching lines are rows below it.
/// </summary>
public sealed partial class FileListView
{
    /// <summary>
    /// Searches the files below the folder, or the scope of the session, for the text of the query, and shows the files with their matching lines.
    /// Within a find session it replaces the search that runs or is shown, in the current scope, and keeps the folders hidden and the rows collapsed
    /// of the session. A blank pattern text ends the search, as a blank <see cref="Search"/> does. An invalid regex shows its error and no rows.
    /// </summary>
    /// <param name="query">The text and its toggles, and the include and exclude globs and the ignored toggle of the find row.</param>
    public void SearchContent(ContentQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_disposed)
        {
            return;
        }

        if (query.Pattern.Text.Length == 0)
        {
            EndSearch();
            return;
        }

        if (Folder.Length == 0)
        {
            return;
        }

        CancelLoad();
        BeginFindSession(given: false);
        IsSearching = true;
        SetSearchMode(FindMode.Content);
        ContentQuery = query;
        ContentStatus = null;
        SearchTerms = query.Pattern.Text;
        IsSearchTruncated = false;
        Error = null;
        _searchKeepsCursor = false;
        ResetNameWidth();
        ClearResults();
        if (_searchDelay == TimeSpan.Zero)
        {
            StartSearchWorker(publishPartial: true);
        }
        else
        {
            ScheduleSearchWorker();
        }

        Notify();
    }

    // The line number of the line row under the cursor, or null when the cursor is on a file or folder row.
    private int? CurrentLine => _cursor >= 0 && _cursor < _shown.Length ? _shown[_cursor].Line?.LineNumber : null;

    // Starts the content search of the query in the folder, as a work for the worker. An error (an invalid pattern) ends the search at once, with no rows.
    private SearchWork? StartContentWork(string folder, IReadOnlyList<string> excluded)
    {
        if (ContentQuery is not { } query)
        {
            return null;
        }

        (ContentSearchRun? run, string? error) = _contentSearchFunction(folder, query, excluded);
        _searchRun = null;
        if (run is null)
        {
            _searchRunning = false;
            Error = error;
            ClearResults();
            Notify();
            return null;
        }

        return new SearchWork(
            cancellation => run.Run(cancellation),
            () =>
            {
                ContentSearchSnapshot snapshot = run.Snapshot();
                return new Found(snapshot.MatchedLines, snapshot.Truncated, () => ShowContent(snapshot));
            });
    }

    // Shows the files of a content search as found so far, on the UI thread, with the cursor kept on its line when the search keeps it.
    private void ShowContent(ContentSearchSnapshot snapshot)
    {
        ContentStatus = snapshot;
        _contentFiles = snapshot.Files;
        ReplaceContent(
            snapshot.Files,
            _searchKeepsCursor ? Current?.FullPath : null,
            _searchKeepsCursor ? CurrentLine : null,
            _searchKeepsCursor ? _cursor : 0);
    }

    // Puts the files of a content search in place: a file in a hidden folder, or one the filter refuses, is not listed, and the matching lines count
    // the lines of the files listed.
    private void ReplaceContent(IReadOnlyList<ContentFileMatch> files, string? keepPath, int? keepLine, int fallbackRow)
    {
        _raw = [.. files.Select(file => file.Entry)];
        Func<FolderEntry, bool>? filter = _filter;
        ContentFileMatch[] kept = files
            .Where(file => !IsHidden(file.Entry.FullPath) && (filter is null || filter(file.Entry)))
            .ToArray();
        MatchCount = kept.Sum(file => file.Lines.Count);
        ContentFileCount = kept.Length;
        PutRows(FindRows.GroupContent(kept), keepPath, fallbackRow, keepLine);
    }

    // The content search of the default seam: the files below the folder, with the excluded folders left out.
    private static (ContentSearchRun? Run, string? Error) StartContentSearch(string folder, ContentQuery query, IReadOnlyList<string> excluded)
    {
        ContentSearchRun? run = ContentSearch.Start(folder, query, new ContentSearchOptions { ExcludedFolders = excluded }, out string? error);
        return (run, error);
    }
}
