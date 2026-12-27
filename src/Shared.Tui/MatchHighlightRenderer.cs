using System.Drawing;
using Shared.Core;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Rendering;
using Terminal.Gui.ViewBase;

namespace Shared.Tui;

/// <summary>
/// Paints the matches of a text area: every visible part of a match in <see cref="SearchColors.Match"/>, and the match that is the selection in
/// <see cref="SearchColors.Active"/>. A selection that is not a match keeps its colour, and it wins over the match colour where it covers a match.
/// </summary>
/// <remarks>
/// <para>
/// The renderer runs after the editor applied the selection and before the elements are drawn, and it sets the attribute of each element it
/// covers, as the editor's own search highlight does. The matches come from <see cref="Source"/> at each line, so a line that wraps, or that has
/// tabs or folds, is handled the same way: the elements are checked by their document offsets.
/// </para>
/// <para>
/// The matches are sorted and do not overlap, so the first match that can reach a line is found by a binary search, and the matches are read on
/// while they start before the line's end. A match that starts on an earlier line and runs into this one is found too, since the search looks for
/// the first match that ends after the line's start.
/// </para>
/// </remarks>
internal sealed class MatchHighlightRenderer : IBackgroundRenderer
{
    /// <summary>
    /// The matches to paint, in the text's order. Null paints nothing. The source is read at each line, so it returns a cached list when the
    /// text has not changed.
    /// </summary>
    public Func<IReadOnlyList<SearchMatch>>? Source { get; set; }

    /// <inheritdoc/>
    public void Draw(View host, CellVisualLine line, int row, Rectangle viewport)
    {
        if (Source is null || host is not Editor editor)
        {
            return;
        }

        IReadOnlyList<SearchMatch> matches = Source();
        if (matches.Count == 0)
        {
            return;
        }

        DocumentLine documentLine = line.DocumentLine;
        int lineEnd = documentLine.EndOffset;
        bool hasSelection = editor.HasSelection;
        int selectionStart = editor.SelectionStart;
        int selectionEnd = editor.SelectionEnd;

        for (int i = FirstEndingAfter(matches, documentLine.Offset); i < matches.Count && matches[i].Start < lineEnd; i++)
        {
            SearchMatch match = matches[i];
            bool isSelection = hasSelection && match.Start == selectionStart && match.End == selectionEnd;
            foreach (CellVisualLineElement element in line.Elements)
            {
                if (element.DocumentEndOffset <= match.Start || element.DocumentOffset >= match.End)
                {
                    continue;
                }

                // A selection that is not this match covers the element: its colour stays, as the selection wins over a match.
                bool underSelection = hasSelection && element.DocumentEndOffset > selectionStart && element.DocumentOffset < selectionEnd;
                if (!isSelection && underSelection)
                {
                    continue;
                }

                element.Attribute = isSelection ? SearchColors.Active(element.Attribute) : SearchColors.Match(element.Attribute);
            }
        }
    }

    /// <summary>The index of the first match that ends after the offset, or the count when none does.</summary>
    /// <param name="matches">The matches, sorted and not overlapping.</param>
    /// <param name="offset">The offset, the start of a line.</param>
    private static int FirstEndingAfter(IReadOnlyList<SearchMatch> matches, int offset)
    {
        int low = 0;
        int high = matches.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (matches[middle].End > offset)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low;
    }
}

/// <summary>
/// A visual line transformer that changes nothing. The editor keeps a cache of the lines it draws only when it has no line transformer, and that
/// cache would keep the attributes that <see cref="MatchHighlightRenderer"/> sets on its elements after the matches went away. Installing this
/// transformer while matches are painted keeps the editor from caching those lines, and the lines drawn before stay clean.
/// </summary>
internal sealed class NoChangeTransformer : IVisualLineTransformer
{
    /// <inheritdoc/>
    public void Transform(CellVisualLine line)
    {
    }
}
