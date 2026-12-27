using System.Collections.Immutable;
using Mdedit.Core.Render;
using Shared.Core;

namespace Mdedit.Tui;

/// <summary>
/// The search target of the window: the rendered view in view mode, and the source buffer in edit mode, chosen when each call is made, so
/// that a change of mode never leaves the search on the other document.
/// </summary>
/// <remarks>
/// In view mode the matches are those of <see cref="RenderSearch"/> (the rendered text, mapped to source). In edit mode they are the matches
/// of <see cref="SearchPattern.Matches"/> over the buffer's text, so the markup is searched too: <c>**b</c> finds the bold text's start.
/// </remarks>
/// <param name="view">The rendered view.</param>
/// <param name="editor">The source editor.</param>
/// <param name="folds">The editor's folds, which open what hides a match in edit mode.</param>
/// <param name="editing">Whether edit mode is shown.</param>
internal sealed class ModeSearchTarget(RenderedView view, SourceEditor editor, EditorFolds folds, Func<bool> editing) : IMatchTarget
{
    /// <summary>The view's cursor in view mode, the editor's caret in edit mode.</summary>
    public int CursorOffset => editing() ? editor.CaretOffset : view.CursorOffset;

    /// <summary>The matches of the rendered text in view mode, or of the source text in edit mode.</summary>
    /// <inheritdoc/>
    public RenderSearchResult Find(SearchPattern pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        if (!editing())
        {
            return RenderSearch.Find(view.Document, pattern);
        }

        ImmutableArray<SourceRange> matches = pattern.Matches(editor.Buffer.Text)
            .Select(match => new SourceRange(match.Start, match.End))
            .ToImmutableArray();
        return new RenderSearchResult(matches, pattern.TimedOut);
    }

    /// <summary>
    /// Gives the matches to the mode that is shown: the view in view mode, the editor's highlights in edit mode. The mode that is not shown gets
    /// none, whatever the mode was before, so a change of mode never leaves old highlights on the other document: both are set on every call.
    /// </summary>
    /// <inheritdoc/>
    public void ShowMatches(IReadOnlyList<SourceRange> matches, int active)
    {
        if (editing())
        {
            view.SetMatches(new List<SourceRange>(), -1);
            IReadOnlyList<SearchMatch> highlights = matches.Select(range => new SearchMatch(range.Start, range.End - range.Start)).ToList();
            editor.MatchSource = () => highlights;
            return;
        }

        view.SetMatches(matches, active);
        editor.MatchSource = null;
    }

    /// <summary>
    /// Selects the match: the view's cursor goes to its start, and the editor's selection runs from the match to its start, with the caret
    /// there. What hides the match in edit mode is unfolded first, as the view does. The view scrolls by the least amount, and takes the middle of
    /// the rows when the match's line was not on the screen before the move (see <see cref="RenderedView.SelectRangeForSearch"/>). The editor
    /// takes the middle when the move scrolled it, when the unfold moved the lines below the match, or when the search bar that the move opened
    /// would hide the match's row.
    /// </summary>
    /// <inheritdoc/>
    public void Select(SourceRange range, bool barOpened = false)
    {
        if (!editing())
        {
            view.SelectRangeForSearch(range, barOpened);
            return;
        }

        int top = editor.Viewport.Y;
        bool unfolded = folds.UnfoldHiding(range.Start);
        editor.SelectMatch(range.Start, range.End);
        bool hiddenByBar = barOpened && editor.Viewport.Height > 1 && editor.CaretVisibleRow - editor.Viewport.Y >= editor.Viewport.Height - 1;
        if (unfolded || editor.Viewport.Y != top || hiddenByBar)
        {
            editor.CenterCaretRow();
        }
    }

    /// <summary>The view shows the match's row in the middle; the editor's caret row is centred at its next draw.</summary>
    /// <inheritdoc/>
    public void SelectCentred(SourceRange range)
    {
        if (!editing())
        {
            view.SelectRangeCentred(range);
            return;
        }

        Select(range);
        editor.CenterCaretRow();
    }
}
