using Mdedit.Core.Render;
using Shared.Core;

namespace Mdedit.Tui;

/// <summary>
/// The document that a search runs in: the text it matches against, the offset its moves start from, and how its matches are shown. The
/// window's <see cref="ModeSearchTarget"/> gives the rendered view in view mode and the source in edit mode, so that one search serves both.
/// </summary>
internal interface IMatchTarget
{
    /// <summary>The offset the moves start from: the view's cursor in view mode, the editor's caret in edit mode.</summary>
    int CursorOffset { get; }

    /// <summary>Searches the document with a pattern. The matches are source ranges, in document order.</summary>
    /// <param name="pattern">The compiled pattern.</param>
    RenderSearchResult Find(SearchPattern pattern);

    /// <summary>
    /// Shows the matches and the active one (its index, or -1 for none). The view draws every match; the editor draws every match too, and its
    /// selection is the active match. The mode that is not shown is given no matches.
    /// </summary>
    /// <param name="matches">The matches, in document order.</param>
    /// <param name="active">The index of the active match, or -1.</param>
    void ShowMatches(IReadOnlyList<SourceRange> matches, int active);

    /// <summary>Selects a match, with the cursor (the view's cursor or the editor's caret) at its start, and scrolls it into view.</summary>
    /// <param name="range">The match, in absolute source offsets.</param>
    /// <param name="barOpened">
    /// Whether the move opened the search bar. The bar takes a row of the document at the next layout, so a match on the last row would be hidden
    /// by it; such a match is brought to the middle of the rows, as a match that the scroll brought into view is.
    /// </param>
    void Select(SourceRange range, bool barOpened = false);

    /// <summary>Selects a match as <see cref="Select"/> does, and shows its row in the middle of the rows, as far as the document allows.</summary>
    /// <param name="range">The match, in absolute source offsets.</param>
    void SelectCentred(SourceRange range);
}
