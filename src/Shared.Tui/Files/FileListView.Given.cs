using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// The rows a name find takes from its owner (<see cref="GivenSource"/>), such as the recent files. They are listed above the search's results, and the
/// list draws and moves over them as it does the results. The list neither searches nor filters them: the owner gives them again as the find changes.
/// </summary>
public sealed partial class FileListView
{
    /// <summary>
    /// The owner's rows for a name find (see <see cref="GivenRows"/>). They are asked for when the words, the scope, the hidden folders or the filter of
    /// the find change, on <see cref="Refresh"/> and on <see cref="RefreshGiven"/>, but not as results arrive. A find with words lists its header and its
    /// results below them. Null gives no rows and no header, so a name find is a search of the names only.
    /// </summary>
    public Func<GivenRequest, GivenRows>? GivenSource { get; set; }

    /// <summary>
    /// The full paths of the owner's directory rows collapsed in an empty find. It is the owner's set, changed in place as the rows are collapsed and
    /// expanded, so the owner keeps it when the find ends. A find with words keeps its own collapsed rows.
    /// </summary>
    public HashSet<string> GivenCollapsed { get; set; } = new(PathComparison.Comparer);

    /// <summary>
    /// Whether the cursor is on a header, which is never marked, selected or given to a file operation. A header's entry is its folder, so it is a folder
    /// that the cursor is on, as <see cref="Current"/> says.
    /// </summary>
    public bool CurrentIsHeader => _cursor >= 0 && _cursor < _shown.Length && _shown[_cursor].IsHeader;

    /// <summary>The entries of the owner's rows that are shown, in order: the rows the owner gives, and its headers. None outside a name find.</summary>
    public IReadOnlyList<FolderEntry> GivenEntries => [.. _shown.Where(row => row.IsGiven).Select(row => row.Entry).OfType<FolderEntry>()];

    /// <summary>
    /// The entries of the search's results, below the header of a find with words, in order. The header itself is not one of them, and none are listed
    /// while the find has no words, as there is no header then.
    /// </summary>
    public IReadOnlyList<FolderEntry> FoundEntries => [.. _shown
        .SkipWhile(row => !(row.IsHeader && !row.IsGiven))
        .Skip(1)
        .Select(row => row.Entry)
        .OfType<FolderEntry>()];

    /// <summary>
    /// Asks the owner for its rows again and shows them, keeping the cursor on its row. Does nothing outside a name find, which is the only find with
    /// rows of the owner's. The results are not searched again.
    /// </summary>
    public void RefreshGiven()
    {
        if (_disposed || !IsNameFind)
        {
            return;
        }

        AskGiven();
        ReplaceFound(CursorKey, _cursor);
        Notify();
    }

    // Asks the owner for its rows, for the words, the scope and the hidden folders as they are now. Only a name find has rows of the owner's, so the other
    // finds have none, and the rows last given are kept for as long as the name find is shown.
    private void AskGiven() =>
        _given = IsNameFind ? GivenSource?.Invoke(new GivenRequest(SearchTerms, SearchScope, [.. _excluded])) : null;

    // The rows of a name find, in order: the owner's rows, then with words a header and the results one level deeper than it. Without an owner's rows the
    // results are the rows. The results are already filtered and grouped by folder (see FindRows).
    private List<FindRow> NameRows(FolderSearchResult[] kept)
    {
        List<FindRow> results = FindRows.Runs(kept);
        if (_given is not { } given)
        {
            return results;
        }

        var listed = new List<FindRow>(given.Rows.Select(RowOf));
        if (!IsEmptyFind)
        {
            // The header shows also when there are no results, so that the find says where it looked.
            listed.Add(HeaderRow(given));
            listed.AddRange(results.Select(row => row with { Depth = row.Depth + 1 }));
        }

        return listed;
    }

    // The paths of the files the owner gives. A search result of one of them is left out, since the owner's row shows the file, and so it is not counted.
    private HashSet<string> OwnFiles()
    {
        var files = new HashSet<string>(PathComparison.Comparer);
        if (_given is { } given)
        {
            foreach (GivenRow row in given.Rows)
            {
                if (row.Entry is { IsFolder: false } file)
                {
                    files.Add(file.FullPath);
                }
            }
        }

        return files;
    }

    // The header above the results of a find with words: a directory row at depth zero, whose text is the owner's path and label, and whose entry is the folder
    // searched. Enter on it narrows the search to that folder, which does nothing, as the search is in it already.
    private FindRow HeaderRow(GivenRows given)
    {
        string scope = SearchScope;
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(scope));
        return new FindRow(
            new FolderEntry(name, scope, true, false, null, null),
            0,
            true,
            string.Empty,
            given.FoundHeader,
            [],
            IsHeader: true,
            Label: given.FoundLabel);
    }

    // The row shown for a row the owner gives: a find's row, with its pinned flag, its faint flag, its label and its header flag.
    private static FindRow RowOf(GivenRow row) => new(
        row.Entry,
        row.Depth,
        row.IsDirectory,
        row.Directory,
        row.Name,
        row.Matched,
        Pinned: row.Pinned,
        Faint: row.Faint,
        IsGiven: true,
        IsHeader: row.IsHeader,
        Label: row.Label,
        Ordinal: row.Ordinal);
}
