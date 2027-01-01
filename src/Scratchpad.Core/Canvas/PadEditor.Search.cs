using System.Collections.Immutable;
using Mdedit.Core.Render;
using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>
/// A text that a search reads: the caption of a block, or one text of a block (its whole text, an item or a cell).
/// </summary>
/// <param name="Block">The block.</param>
/// <param name="Place">Which text of the block. Whole for a caption.</param>
/// <param name="Caption">Whether this is the caption.</param>
/// <param name="Text">The text as the pad keeps it: the source of a text, item or cell, and the plain caption.</param>
/// <param name="Start">Where the text starts in the address space of the search (see <see cref="PadSearchSpace"/>).</param>
public sealed record PadSearchText(int Block, TextPlace Place, bool Caption, string Text, int Start)
{
    /// <summary>The offset just after the text in the address space.</summary>
    public int End => Start + Text.Length;
}

/// <summary>
/// The texts of a scratchpad laid end to end in one address space, in the order of Tab: each block's caption, then its text, its
/// items or its cells row by row, the blocks from top to bottom and then from left to right. Each text is followed by one offset that
/// belongs to no text, so that a match never spans two texts, and the first text starts after offset 0.
/// </summary>
public sealed class PadSearchSpace
{
    internal PadSearchSpace(IReadOnlyList<PadSearchText> texts)
    {
        Texts = texts;
        End = texts.Count == 0 ? 1 : texts[^1].End + 1;
    }

    /// <summary>The texts, in the order of the address space.</summary>
    public IReadOnlyList<PadSearchText> Texts { get; }

    /// <summary>The offset after the last text and its gap: the end of the address space.</summary>
    public int End { get; }

    /// <summary>The text that holds an offset, or null for an offset of a gap.</summary>
    public PadSearchText? TextAt(int offset)
    {
        int low = 0;
        int high = Texts.Count - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (Texts[middle].Start <= offset)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found >= 0 && offset <= Texts[found].End ? Texts[found] : null;
    }

    /// <summary>The text of a block at a place, or null.</summary>
    internal PadSearchText? Of(int block, TextPlace place, bool caption)
    {
        foreach (PadSearchText text in Texts)
        {
            if (text.Block == block && text.Caption == caption && (caption || text.Place == place))
            {
                return text;
            }
        }

        return null;
    }
}

/// <summary>The matches of a search in a scratchpad, as offsets of its <see cref="PadSearchSpace"/>.</summary>
/// <param name="Matches">The matches, in order, each inside one text.</param>
/// <param name="TimedOut">Whether the pattern timed out, in which case there are no matches.</param>
public sealed record PadSearchResult(ImmutableArray<SourceRange> Matches, bool TimedOut);

/// <summary>
/// The search of a pad: its texts in one address space, the matches of a pattern in them, and the moves to and the marks of those
/// matches. A text is searched by its shown text, as mdedit's search does, and a text that did not change is not searched again.
/// </summary>
public sealed partial class PadEditor
{
    private PadMarks _marks = PadMarks.Empty;

    // The results of the last pattern by the text they are of, and the pattern. A text that is not in a new search is dropped.
    private SearchPattern? _searchedWith;
    private Dictionary<(FormattedKind? Kind, string Text), RenderSearchResult> _searched = [];

    /// <summary>The texts of the pad that a search reads, in the order of Tab, laid out in one address space.</summary>
    public PadSearchSpace SearchSpace()
    {
        var texts = new List<PadSearchText>();
        int start = 1;
        void Add(int block, TextPlace place, bool caption, string text)
        {
            texts.Add(new PadSearchText(block, place, caption, text, start));
            start += text.Length + 1;
        }

        foreach (PadBlock block in InOrder())
        {
            if (block.Caption is { Length: > 0 } caption)
            {
                Add(block.Id, TextPlace.Whole, caption: true, caption);
            }

            switch (block)
            {
                case TextBlock text:
                    Add(block.Id, TextPlace.Whole, caption: false, text.Content);
                    break;
                case ListBlock list:
                    for (int item = 0; item < list.Items.Length; item++)
                    {
                        Add(block.Id, TextPlace.Item(item), caption: false, list.Items[item].Text);
                    }

                    break;
                case GridBlock grid:
                    for (int row = 0; row < grid.Rows.Length; row++)
                    {
                        for (int column = 0; column < grid.Rows[row].Length; column++)
                        {
                            Add(block.Id, TextPlace.Cell(row, column), caption: false, grid.Rows[row][column]);
                        }
                    }

                    break;
            }
        }

        return new PadSearchSpace(texts);
    }

    /// <summary>
    /// The matches of a pattern in the texts of a space, in order. A text is searched on its own, and a text that the last search of
    /// the same pattern read is not read again. A pattern that timed out has no matches.
    /// </summary>
    public PadSearchResult FindMatches(SearchPattern pattern, PadSearchSpace space)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(space);

        SyncHeader();
        if (!ReferenceEquals(pattern, _searchedWith))
        {
            _searched = [];
            _searchedWith = pattern;
        }

        var kept = new Dictionary<(FormattedKind? Kind, string Text), RenderSearchResult>();
        var matches = ImmutableArray.CreateBuilder<SourceRange>();
        foreach (PadSearchText text in space.Texts)
        {
            if (text.Text.Length == 0)
            {
                continue;
            }

            FormattedKind? kind = text.Caption ? null : KindOf(text.Place);
            (FormattedKind? Kind, string Text) key = (kind, text.Text);
            if (!kept.TryGetValue(key, out RenderSearchResult? found))
            {
                found = _searched.TryGetValue(key, out RenderSearchResult? earlier)
                    ? earlier
                    : Searched(kind, text.Text, pattern);
                kept[key] = found;
            }

            foreach (SourceRange range in found.Matches)
            {
                matches.Add(new SourceRange(text.Start + range.Start, text.Start + range.End));
            }

            if (pattern.TimedOut)
            {
                break;
            }
        }

        _searched = kept;
        return pattern.TimedOut
            ? new PadSearchResult([], true)
            : new PadSearchResult(matches.ToImmutable(), false);
    }

    // The matches of one text, as offsets of the text: the shown text of a text, item or cell, and the plain caption.
    private RenderSearchResult Searched(FormattedKind? kind, string text, SearchPattern pattern)
    {
        if (kind is { } formatted)
        {
            return _formatted.Matches(formatted, text, pattern);
        }

        var matches = ImmutableArray.CreateBuilder<SourceRange>();
        foreach (SearchMatch match in pattern.Matches(text))
        {
            matches.Add(new SourceRange(match.Start, match.End));
        }

        return new RenderSearchResult(matches.ToImmutable(), pattern.TimedOut);
    }

    /// <summary>
    /// The offset of the cursor in the address space of a search: the caret of a text, the text of an item or a cell, or for the
    /// canvas and an edge the gap before the next block in the order, as Tab goes to it. A block that the cursor is on starts at its
    /// first text.
    /// </summary>
    public int SearchCursor(PadSearchSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);

        switch (Cursor)
        {
            case TextCursor text when space.Of(text.Block, text.Place, caption: false) is { } hit:
                return hit.Start + text.Offset;
            case ItemCursor item when space.Of(item.Block, TextPlace.Item(item.Item), caption: false) is { } hit:
                return hit.Start;
            case GridCursor cell when space.Of(cell.Block, TextPlace.Cell(cell.Row, cell.Column), caption: false) is { } hit:
                return hit.Start;
        }

        List<PadBlock> order = [.. InOrder()];
        int index = Cursor switch
        {
            EdgeCursor edge => order.FindIndex(block => block.Id == edge.Block) + 1,
            BlockBoundCursor bound => order.FindIndex(block => block.Id == bound.Block),
            CanvasCursor canvas => NextInOrder(order, canvas.Cell),
            _ => order.Count,
        };

        // The offset before the first text of the block at or after the index, or the end of the space.
        var orders = new Dictionary<int, int>();
        for (int at = 0; at < order.Count; at++)
        {
            orders[order[at].Id] = at;
        }

        index = Math.Max(0, index);
        PadSearchText? first = space.Texts.FirstOrDefault(text => orders.GetValueOrDefault(text.Block, -1) >= index);
        if (Cursor is EdgeCursor or CanvasCursor)
        {
            return first is null ? space.End : first.Start - 1;
        }

        return first?.Start ?? space.End;
    }

    // The first block in Tab order after a canvas cell, or the number of blocks when none is.
    private static int NextInOrder(List<PadBlock> order, PadPoint cell)
    {
        int next = order.FindIndex(block => block.Y > cell.Y || (block.Y == cell.Y && block.X > cell.X));
        return next < 0 ? order.Count : next;
    }

    /// <summary>
    /// Goes to a match of a search: the cursor goes into its text with the match selected and the caret at its start. A match in a
    /// caption puts the cursor on the block. Nothing is changed in the pad, so there is no undo step.
    /// </summary>
    /// <param name="space">The space the match is in.</param>
    /// <param name="range">The match, as offsets of the space.</param>
    public bool SelectMatch(PadSearchSpace space, SourceRange range)
    {
        ArgumentNullException.ThrowIfNull(space);

        if (space.TextAt(range.Start) is not { } text || Find(text.Block) is not { } block)
        {
            return false;
        }

        return Command(Run.None, () =>
        {
            if (text.Caption)
            {
                PadRect rect = Rect(block);
                return Select(new OnBlockCursor(block.Id, rect.NearestInner(new PadPoint(rect.X + 1, rect.Y + 1))));
            }

            return Select(new TextCursor(text.Block, text.Place, range.Start - text.Start, range.End - text.Start, null));
        });
    }

    /// <summary>
    /// Shows the matches of the open search and the active one (its index, or -1). The drawing shows each of them, and nothing
    /// moves.
    /// </summary>
    /// <param name="space">The space the matches are in.</param>
    /// <param name="matches">The matches, in order.</param>
    /// <param name="active">The index of the active match, or -1.</param>
    public void ShowSearch(PadSearchSpace space, IReadOnlyList<SourceRange> matches, int active)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(matches);

        PadMarks.Builder collect = PadMarks.Collect();
        for (int index = 0; index < matches.Count; index++)
        {
            SourceRange range = matches[index];
            if (space.TextAt(range.Start) is not { } text)
            {
                continue;
            }

            collect.Add(text.Block, text.Place, text.Caption, new PadMark(range.Start - text.Start, range.End - text.Start, index == active));
        }

        _marks = collect.Build();
        Show(padChanged: false);
    }
}
