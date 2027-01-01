using Mdedit.Core.Render;
using Mdedit.Tui;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Core;

namespace Scratchpad.Tui;

/// <summary>
/// The document that the search of a scratchpad runs in: the texts of the pad in one address space (see <see cref="PadSearchSpace"/>),
/// so that mdedit's document search, with its bar, messages and moves, serves the pad as it serves a document. Each call reads the
/// pad as it is then, so a move or a highlight always works on the texts that the matches were found in.
/// </summary>
/// <param name="editor">The editor of the pad.</param>
internal sealed class PadSearchTarget(PadEditor editor) : IMatchTarget
{
    // The match that the last move went to, with the pad and the cursor it left. A match in a caption leaves the cursor on the block only,
    // so without this the next move would start from the block again and find the same match.
    private (Pad Pad, PadCursor Cursor, int Offset)? _at;

    /// <inheritdoc/>
    public int CursorOffset => _at is var (pad, cursor, offset) && ReferenceEquals(pad, editor.Pad) && cursor == editor.Cursor
        ? offset
        : editor.SearchCursor(editor.SearchSpace());

    /// <inheritdoc/>
    public RenderSearchResult Find(SearchPattern pattern)
    {
        PadSearchResult found = editor.FindMatches(pattern, editor.SearchSpace());
        return new RenderSearchResult(found.Matches, found.TimedOut);
    }

    /// <inheritdoc/>
    public void ShowMatches(IReadOnlyList<SourceRange> matches, int active) => editor.ShowSearch(editor.SearchSpace(), matches, active);

    /// <inheritdoc/>
    /// <remarks>The view follows the cursor, so the match shows. The bar sits above the view and hides no row of it.</remarks>
    public void Select(SourceRange range, bool barOpened = false)
    {
        // Leaving an empty text can remove its block, which moves the offsets: the next move then starts from the cursor.
        Pad before = editor.Pad;
        editor.SelectMatch(editor.SearchSpace(), range);
        _at = ReferenceEquals(before, editor.Pad) ? (editor.Pad, editor.Cursor, range.Start) : null;
    }

    /// <inheritdoc/>
    /// <remarks>A scratchpad has no centred move of its own: a match is selected as <see cref="Select"/> selects it.</remarks>
    public void SelectCentred(SourceRange range) => Select(range);
}
