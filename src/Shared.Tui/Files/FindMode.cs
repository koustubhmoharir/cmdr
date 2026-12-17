namespace Shared.Tui.Files;

/// <summary>
/// What a find session searches for: the names of the entries below the folder (<see cref="Name"/>), or the text of the files below it
/// (<see cref="Content"/>). The session's folders, hidden folders and collapsed rows are the same in both.
/// </summary>
public enum FindMode
{
    /// <summary>The names of the entries, matched fuzzily (see <see cref="FileListView.Search"/>).</summary>
    Name,

    /// <summary>The lines of the files, matched with the editors' pattern (see <see cref="FileListView.SearchContent"/>).</summary>
    Content,
}
