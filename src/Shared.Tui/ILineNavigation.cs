using Shared.Core;

namespace Shared.Tui;

/// <summary>
/// An editor that can go to a line and a column. The browser's content find opens a file at the line that matched through it, and an editor that is
/// not one is opened as the browser opens a file.
/// </summary>
public interface ILineNavigation
{
    /// <summary>
    /// Goes to a line and a column of the text, and shows the caret there. A line is clamped to the lines of the text, and a column to the length
    /// of its line. Raised on the UI thread.
    /// </summary>
    /// <param name="line">The line, counted from 1.</param>
    /// <param name="column">The column, counted from 0 in UTF-16 units.</param>
    void GoToLine(int line, int column);

    /// <summary>
    /// Goes to a match of a query at a line and a column: the editor's find is opened with the query, without the focus, and the first match that
    /// starts at or after the place is selected, with its row in the middle of the text. A line is clamped to the lines of the text, and a column to
    /// the length of its line. When no match starts there any more (the text changed), the editor goes to the line, with its row in the middle.
    /// Raised on the UI thread.
    /// </summary>
    /// <param name="query">The query of the search that found the match.</param>
    /// <param name="line">The line of the match, counted from 1.</param>
    /// <param name="column">The column of the match, counted from 0 in UTF-16 units.</param>
    void GoToMatch(SearchQuery query, int line, int column);
}
