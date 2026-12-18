using Shared.Core;
using Shared.Tui;

namespace Mdedit.Tui;

/// <summary>
/// Going to a match of a search from outside the window (the browser's find in files), in both modes. The search bar opens with the query, without the
/// focus, and the match that starts at the place is the active one, with its row in the middle of the text. The text keeps the focus, so the keys act on it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Lines.</b> A place with no match starting there any more (the text changed, or the view does not show that text) goes to the line, with its row in
/// the middle, and no match is selected.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>
    /// Goes to a match of a query at a line and a column, from outside the window (see <see cref="ILineNavigation"/>). The line is clamped to the
    /// document's lines, and the column to the length of its line. Before the view has a width, the place is kept for its first layout.
    /// </summary>
    /// <param name="query">The query of the search that found the match.</param>
    /// <param name="line">The line of the match, counted from 1.</param>
    /// <param name="column">The column of the match, counted from 0 in UTF-16 units.</param>
    public void GoToMatch(SearchQuery query, int line, int column)
    {
        var target = _editor.Buffer.GetLineByNumber(Math.Clamp(line, 1, _editor.Buffer.LineCount));
        int offset = target.Offset + Math.Clamp(column, 0, target.Length);
        ReleaseTypingFor(GoToLineKey);
        if (!_search.GoToMatch(query, offset))
        {
            GoToLineCentred(target.Offset);
        }
    }

    /// <summary>
    /// Goes to the start of a line with its row in the middle of the text. In view mode the view's caret goes there, as it does for an outline heading;
    /// in edit mode the editor's caret goes there, and the editor unfolds the foldings that hide it.
    /// </summary>
    /// <param name="start">The start offset of the line.</param>
    private void GoToLineCentred(int start)
    {
        if (_editing)
        {
            _editor.PlaceCaret(start, null);
            _editor.CenterCaretRow();
        }
        else
        {
            _view.GoToCentred(start);
        }
    }
}
