using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Mdedit.Core.Render;

/// <summary>
/// The length in the source of one cell of a run: the whole reference of an HTML entity when no other cell of the run lies inside it,
/// or of an AsciiDoc attribute reference when no other cell of the run lies inside it, else the grapheme cluster at the cell's offset. The markup around a cell (emphasis delimiters, the backslash of an escape) is not part
/// of the length. A search match's end and the source a deletion removes both use this rule.
/// </summary>
internal static class SourceLength
{
    /// <summary>An HTML entity in the source: a named, decimal or hexadecimal reference, with its semicolon.</summary>
    private static readonly Regex EntityPattern = new(@"\G&(?:#[0-9]+|#[xX][0-9A-Fa-f]+|[A-Za-z][A-Za-z0-9]*);", RegexOptions.CultureInvariant);

    /// <summary>The source length of the cell at <paramref name="index"/> of <paramref name="run"/>, which belongs to <paramref name="block"/>.</summary>
    /// <param name="doc">The document whose source the offsets refer to.</param>
    /// <param name="block">The block that owns the run.</param>
    /// <param name="run">The run.</param>
    /// <param name="index">The index of the cell in the run.</param>
    public static int Of(RenderDocument doc, RenderBlock block, Run run, int index) => Of(doc.Text, block.Start, block.End, run, index);

    /// <summary>
    /// As <see cref="Of(RenderDocument, RenderBlock, Run, int)"/>, for a caller that measures many cells of one run: it passes
    /// the same <paramref name="others"/> each time, so that the run is read once.
    /// </summary>
    public static int Of(RenderDocument doc, RenderBlock block, Run run, int index, MappedOffsets others) =>
        Of(doc.Text, block.Start, block.End, run, index, others);

    /// <summary>
    /// The source length of the cell at <paramref name="index"/> of <paramref name="run"/>, for a block whose source is given by its text and bounds
    /// (the lowering has no document yet).
    /// </summary>
    /// <param name="text">The source text the offsets refer to.</param>
    /// <param name="blockStart">The absolute offset of the block's start.</param>
    /// <param name="blockEnd">The absolute offset of the block's end, exclusive.</param>
    /// <param name="run">The run.</param>
    /// <param name="index">The index of the cell in the run.</param>
    public static int Of(string text, int blockStart, int blockEnd, Run run, int index) =>
        Of(text, blockStart, blockEnd, run, index, new MappedOffsets(run));

    private static int Of(string text, int blockStart, int blockEnd, Run run, int index, MappedOffsets others)
    {
        Cell cell = run.Cells[index];
        int absolute = blockStart + cell.Offset;
        int limit = Math.Min(text.Length, blockEnd);
        if (absolute >= limit)
        {
            return 1;
        }

        if (text[absolute] == '&')
        {
            Match entity = EntityPattern.Match(text, absolute);
            int length = entity.Success ? Math.Min(entity.Length, limit - absolute) : 0;
            if (length > 0 && !others.AnyInside(cell.Offset, length))
            {
                return length;
            }
        }

        // A cell that does not show the brace at its offset stands for a whole {name}.
        if (text[absolute] == '{' && !cell.Text.StartsWith('{'))
        {
            int length = ReferenceLength(text.AsSpan(absolute, limit - absolute));
            if (length > 0 && !others.AnyInside(cell.Offset, length))
            {
                return length;
            }
        }

        return StringInfo.GetNextTextElementLength(text.AsSpan(absolute, limit - absolute));
    }

    /// <summary>
    /// The offset just after the last mapped character of each run, relative to the block at <paramref name="start"/>, or
    /// <see cref="Cell.Synthetic"/> for a run with no mapped character: the <see cref="TableRowModel.ContentEnds"/> of a row.
    /// The last mapped cell's source length is taken from the text, so an entity or an escape ends where it ends in the source.
    /// </summary>
    /// <param name="text">The source text.</param>
    /// <param name="start">The absolute offset of the block.</param>
    /// <param name="end">The absolute offset of the block's end, exclusive.</param>
    /// <param name="runs">One run per column.</param>
    public static ImmutableArray<int> ContentEnds(string text, int start, int end, ImmutableArray<Run> runs)
    {
        var ends = ImmutableArray.CreateBuilder<int>(runs.Length);
        foreach (Run run in runs)
        {
            int last = run.Cells.Length - 1;
            while (last >= 0 && !run.Cells[last].IsMapped)
            {
                last--;
            }

            ends.Add(last < 0 ? Cell.Synthetic : run.Cells[last].Offset + Of(text, start, end, run, last));
        }

        return ends.ToImmutable();
    }

    /// <summary>The length of the <c>{name}</c> at the start of <paramref name="text"/>, or 0.</summary>
    private static int ReferenceLength(ReadOnlySpan<char> text)
    {
        int close = text.IndexOfAny('}', '\r', '\n');
        return close > 1 && text[close] == '}' ? close + 1 : 0;
    }
}
