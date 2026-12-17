namespace Shared.Tui.Files;

/// <summary>
/// What a find session shows: the names of the entries below the folder (<see cref="Name"/>), the text of the files below it
/// (<see cref="Content"/>), or rows the owner gives (<see cref="Given"/>). The session's folders, hidden folders and collapsed rows are the
/// same in the searches; a given session has none of the searches' folders.
/// </summary>
public enum FindMode
{
    /// <summary>The names of the entries, matched fuzzily (see <see cref="FileListView.Search"/>).</summary>
    Name,

    /// <summary>The lines of the files, matched with the editors' pattern (see <see cref="FileListView.SearchContent"/>).</summary>
    Content,

    /// <summary>
    /// The rows the owner gives, such as the recent files (see <see cref="FileListView.ShowGiven"/>). Nothing is searched: the rows are in the order
    /// given, with the columns and the tree keys of a find session, and the owner refreshes them.
    /// </summary>
    Given,
}
