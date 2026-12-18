namespace Shared.Tui.Files;

/// <summary>
/// What a find session shows: the names of the entries below the folder, with the rows its owner gives (<see cref="Name"/>), or the text of the files
/// below the folder (<see cref="Content"/>). The session's folders, hidden folders and collapsed rows are the same in both.
/// </summary>
public enum FindMode
{
    /// <summary>
    /// The names of the entries, matched fuzzily (see <see cref="FileListView.Search"/>), below the rows the owner gives (see
    /// <see cref="FileListView.GivenSource"/>).
    /// </summary>
    Name,

    /// <summary>The lines of the files, matched with the editors' pattern (see <see cref="FileListView.SearchContent"/>).</summary>
    Content,
}
