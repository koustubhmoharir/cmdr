using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>A match in a text or a caption, as offsets of that text, and whether it is the active one.</summary>
/// <param name="Start">The offset of its first character.</param>
/// <param name="End">The offset after its last character.</param>
/// <param name="Active">Whether it is the match the search is on.</param>
internal readonly record struct PadMark(int Start, int End, bool Active);

/// <summary>
/// The matches of the open search, by the text they are in, in the order of each text. A block draws the marks of its texts, so
/// that every match that shows is highlighted, in its formatted or source rows and in its caption.
/// </summary>
internal sealed class PadMarks
{
    private static readonly IReadOnlyList<PadMark> None = [];

    private readonly Dictionary<(int Block, TextPlace Place, bool Caption), List<PadMark>> _marks;

    private PadMarks(Dictionary<(int Block, TextPlace Place, bool Caption), List<PadMark>> marks) => _marks = marks;

    /// <summary>No matches.</summary>
    public static PadMarks Empty { get; } = new([]);

    /// <summary>Collects the marks of a search, in the order of the matches.</summary>
    public static Builder Collect() => new();

    /// <summary>The marks of a text of a block, or of its caption, in order.</summary>
    public IReadOnlyList<PadMark> Of(int block, TextPlace place, bool caption) =>
        _marks.TryGetValue((block, place, caption), out List<PadMark>? marks) ? marks : None;

    /// <summary>The highlight flags of the character at an offset of a text; none when no mark covers it.</summary>
    public static PadCellFlags FlagsAt(IReadOnlyList<PadMark> marks, int offset)
    {
        if (offset < 0 || marks.Count == 0)
        {
            return PadCellFlags.None;
        }

        // The marks are in order and do not overlap, so only the last one that starts at or before the offset can cover it.
        int low = 0;
        int high = marks.Count - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (marks[middle].Start <= offset)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (found < 0 || offset >= marks[found].End)
        {
            return PadCellFlags.None;
        }

        return marks[found].Active ? PadCellFlags.ActiveMatch : PadCellFlags.Match;
    }

    /// <summary>Builds the marks of one search.</summary>
    internal sealed class Builder
    {
        private readonly Dictionary<(int Block, TextPlace Place, bool Caption), List<PadMark>> _marks = [];

        /// <summary>Adds a match of a text, which comes after the matches added before it in the same text.</summary>
        public void Add(int block, TextPlace place, bool caption, PadMark mark)
        {
            if (!_marks.TryGetValue((block, place, caption), out List<PadMark>? list))
            {
                _marks[(block, place, caption)] = list = [];
            }

            list.Add(mark);
        }

        public PadMarks Build() => _marks.Count == 0 ? Empty : new PadMarks(_marks);
    }
}
