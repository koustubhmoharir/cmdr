using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>
/// The removal of a block's last character: plain paragraphs leave an empty source line, while other blocks keep their shape in a pending edit.
/// </summary>
public static partial class ViewEdit
{
    /// <summary>
    /// Removes a block whose last text was removed. A non-only plain paragraph retains its surrounding line endings. Other blocks
    /// retain their shape in a pending edit; a document's only block uses an inline pending at the line's start.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="index">The block whose text is gone.</param>
    private static ViewEditResult RemoveBlock(RenderDocument doc, int index)
    {
        RenderBlock block = doc.Blocks[index];
        ImmutableArray<BlockShape> shapes = BlockShape.Of(doc);
        var expected = shapes.ToList();
        expected.RemoveAt(index);
        string text = doc.Text;
        string newline = LineEnding.Of(text);
        bool item = block.Containers.Length > 0 && IsItem(block.Containers[^1]);
        string shape = BlockMarker(block);
        ImmutableArray<Container> chain = item ? block.Containers[..^1] : block.Containers;

        // An item keeps its marker and its task box, where that reads as the empty item.
        if (item && block.Kind == BlockKind.Paragraph && block.IsFirstInItem)
        {
            int line = LineStart(text, block.Start);
            int start = line + ItemPrefix.Match(text[line..]).Length, end = block.End;
            while (end < text.Length && text[end] is not ('\r' or '\n')) end++;
            var emptied = shapes.SetItem(index, shapes[index] with { Text = string.Empty });
            string bare = text.Remove(start, end - start);
            if (CommitText(doc, bare, start, emptied) is ViewEditResult.Replacement kept)
            {
                return kept;
            }

            // Right under a paragraph a bare "-" underlines it as a heading: the blank line a typed item would get goes first.
            if (line > 0 && CommitText(doc, bare.Insert(line, newline), start + newline.Length, emptied) is ViewEditResult.Replacement apart)
            {
                return apart;
            }
        }

        // A plain paragraph can leave its source-backed empty line in place. Keeping both surrounding
        // separators lets the editable layout map the caret there without a temporary pending block.
        if (doc.Blocks.Length > 1 && block.Kind == BlockKind.Paragraph && block.Containers.IsEmpty)
        {
            int start = LineStart(text, block.Start);
            int end = block.End;
            if (end > start && text[end - 1] == '\n')
            {
                end--;
                if (end > start && text[end - 1] == '\r') end--;
            }
            return CommitText(doc, text.Remove(start, end - start), start, expected);
        }

        if (index + 1 < doc.Blocks.Length)
        {
            int from = LineStart(text, block.Start);
            int to = LineStart(text, doc.Blocks[index + 1].Start);
            string separator = EditSource.Separator(newline, chain, tightItems: item && SharesList(doc, shapes, index, index + 1) && block.Tight);
            string tail = separator + EditSite.LinePrefix(text, doc.Blocks[index + 1].Start);
            var pending = new ViewEditResult.Pending(from + doc.Blocks[index + 1].Start - to, shape, PendingPlacement.Above, ShapeDisplay(doc, index), tail);
            return CommitText(doc, text.Remove(from, to - from), pending.Offset, expected, pending);
        }

        if (index == 0 && doc.Blocks.Length == 1)
        {
            // The only block: its source goes, and what is left (blank lines, say) has no block. The pending is inline, at the line's start,
            // with the block's prefix and marker, so that typing writes the block back into the empty document.
            int start = LineStart(text, block.Start);
            ViewEditResult.Pending pending = OnlyBlockPending(doc, index, start);
            return CommitText(doc, text.Remove(start, block.End - start), start, expected, pending);
        }

        if (index > 0)
        {
            int at = LastTextEnd(doc, doc.Blocks[index - 1]);
            string separator = EditSource.Separator(newline, chain, tightItems: item && SharesList(doc, shapes, index - 1, index) && block.Tight);
            string source = separator + EditSite.LinePrefix(text, block.Start) + shape;
            var pending = new ViewEditResult.Pending(at, source, PendingPlacement.Below, ShapeDisplay(doc, index));
            return CommitText(doc, text.Remove(at, block.End - at), at, expected, pending);
        }

        return Refuse(EditMessages.CantEdit);
    }

    // The quote markers, the item marker and a task box before an item's text.
    private static readonly Regex ItemPrefix = new(@"^[ \t>]*(?:[-+*]|\d{1,9}[.)])[ \t]+(?:\[[ xX]\][ \t]+)?", RegexOptions.Compiled);

    /// <summary>
    /// The source a removed block's shape keeps: a heading's marker and a task item's box, which a typed character writes back. The
    /// containers' prefix is not in it, since the pending block is drawn with its own containers.
    /// </summary>
    /// <param name="block">The block whose shape is kept.</param>
    private static string BlockMarker(RenderBlock block) =>
        (block.Kind == BlockKind.Heading ? new string('#', block.HeadingLevel) + " " : string.Empty)
        + (block.Runs.Length > 0 && block.Runs[0].Cells.Any(cell => cell.IsMapped && cell.Style.Role == StyleRole.TaskBox) ? "[ ] " : string.Empty);

    /// <summary>
    /// The inline pending that holds the shape of a document's only block once its text is gone: its line prefix and marker, written at the line's
    /// start, so that typing writes the block back into the empty document.
    /// </summary>
    /// <param name="doc">The document, whose only block is removed.</param>
    /// <param name="index">The index of the block (0).</param>
    /// <param name="start">The offset of the line the block's source started on, where the pending is held.</param>
    private static ViewEditResult.Pending OnlyBlockPending(RenderDocument doc, int index, int start)
    {
        RenderBlock block = doc.Blocks[index];
        string held = EditSite.LinePrefix(doc.Text, block.Start) + BlockMarker(block);
        string display = ShapeDisplay(doc, index) + (block.Kind == BlockKind.Heading ? new string('#', block.HeadingLevel) + " " : string.Empty);
        return new ViewEditResult.Pending(start, held, PendingPlacement.Inline, display);
    }

    /// <summary>Whether two blocks are items of the same list: both are items, in the same containers outside their own items.</summary>
    private static bool SharesList(RenderDocument doc, ImmutableArray<BlockShape> shapes, int first, int second)
    {
        RenderBlock a = doc.Blocks[first];
        RenderBlock b = doc.Blocks[second];
        return a.Containers.Length > 0 && a.Containers.Length == b.Containers.Length
            && IsItem(a.Containers[^1]) && IsItem(b.Containers[^1])
            && SameIdentities(shapes[first].Containers[..^1], shapes[second].Containers[..^1]);
    }

    /// <summary>The text a pending block of a block's shape shows before the caret: the layout's prefix for its containers, with the item's marker.</summary>
    private static string ShapeDisplay(RenderDocument doc, int index)
    {
        RenderBlock block = doc.Blocks[index];
        bool task = block.Runs.Length > 0 && block.Runs[0].Cells.Any(cell => cell.IsMapped && cell.Style.Role == StyleRole.TaskBox);
        if (block.Containers.Length > 0 && IsItem(block.Containers[^1]) && block.IsFirstInItem)
        {
            return EditSource.Display(Unmarked(block.Containers[..^1]).Add(block.Containers[^1] with { IsFirstLeaf = true }), showMarker: true, task);
        }

        return EditSource.Display(Unmarked(block.Containers), showMarker: false, task: false);
    }

    /// <summary>
    /// A typed character that writes a block whose form is not known from the pending's source (a block of the shape of a removed one): the
    /// text is written and parsed, and every other block must be as it was, with the new block showing exactly the typed text.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="written">The text the edit writes at <paramref name="at"/>.</param>
    /// <param name="at">The offset the text is written at.</param>
    /// <param name="insertAt">The index of the new block in the document after the edit.</param>
    /// <param name="typed">The typed character, which the new block must show.</param>
    /// <param name="expected">The blocks before the edit, to which the new block is added.</param>
    /// <param name="caret">The caret's offset after the edit.</param>
    private static ViewEditResult LenientInsert(RenderDocument doc, int at, string written, int insertAt, string typed, List<BlockShape> expected, int caret)
    {
        string after = doc.Text.Insert(at, written);
        ImmutableArray<BlockShape> parsed = BlockShape.Of(RenderDocument.Parse(after));
        if (parsed.Length != expected.Count + 1 || parsed[insertAt].Text != typed)
        {
            return Refuse(EditMessages.CantEdit);
        }

        expected.Insert(insertAt, parsed[insertAt]);
        return CommitText(doc, after, caret, expected);
    }
}
