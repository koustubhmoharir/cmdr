using System.Collections.Immutable;

namespace Mdedit.Core.Render;

/// <summary>
/// The display lines of a whole document at a width, with the source map that joins them to the source. Lines are the
/// blocks' lines in order, with one blank separator line between consecutive blocks (none between two tight blocks). A
/// separator belongs to the block before it. Editable layouts also map empty rows in source gaps to caret positions.
/// </summary>
/// <remarks>
/// Columns are screen columns: a cell occupies its width from where it starts, and a zero-width cell has the column of the
/// cell before it. Offsets are absolute in the document. Each block's layout carries its columns and its index of mapped
/// cells, so a lookup by offset is a binary search per block. Immutable.
/// </remarks>
public sealed class DocumentLayout
{
    private readonly ImmutableArray<DisplayLine> _lines;
    private readonly ImmutableDictionary<int, (int Line, int Column)> _editableStops;
    private readonly ImmutableArray<ImmutableArray<int>> _columns;
    private readonly ImmutableArray<int> _blockStarts;
    private readonly ImmutableArray<int> _blockEnds;
    private readonly ImmutableArray<int> _searchStarts;
    private readonly ImmutableArray<int> _firstLines;
    private readonly ImmutableArray<int> _maxEnds;
    private readonly ImmutableArray<BlockLayout> _blocks;
    private readonly ImmutableArray<FoldUnit> _units;
    private readonly ImmutableArray<int> _unitOfBlock;
    private readonly ImmutableArray<int> _redirect;

    private DocumentLayout(
        int width,
        ImmutableArray<DisplayLine> lines,
        ImmutableArray<ImmutableArray<int>> columns,
        FoldLayout folds,
        ImmutableArray<int> blockStarts,
        ImmutableArray<int> blockEnds,
        ImmutableArray<int> searchStarts,
        ImmutableArray<int> firstLines,
        ImmutableArray<int> maxEnds,
        ImmutableArray<BlockLayout> blocks,
        ImmutableDictionary<int, (int Line, int Column)> editableStops)
    {
        Width = width;
        _lines = lines;
        _editableStops = editableStops;
        _columns = columns;
        _units = folds.Units;
        _unitOfBlock = folds.UnitOfBlock;
        _redirect = folds.Redirect;
        _blockStarts = blockStarts;
        _blockEnds = blockEnds;
        _searchStarts = searchStarts;
        _firstLines = firstLines;
        _maxEnds = maxEnds;
        _blocks = blocks;
    }

    /// <summary>The screen width the layout was built for.</summary>
    public int Width { get; }

    /// <summary>The number of display lines, separators included.</summary>
    public int LineCount => _lines.Length;

    /// <summary>The layouts of the blocks, in order, as the cache returned them. Not counting the separators; a hidden block has an empty layout.</summary>
    internal ImmutableArray<BlockLayout> Blocks => _blocks;

    /// <summary>
    /// Lays out a document at a width. Each block's layout comes from <paramref name="cache"/>, so that unchanged blocks are not
    /// laid out again.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="width">The full screen width in columns, at least 1.</param>
    /// <param name="cache">The cache of block layouts; the same cache can serve every build.</param>
    /// <param name="folded">
    /// The keys (absolute start offsets) of the folded fold units. A folded unit hides the blocks after its head, and for a code
    /// unit its code lines; a key that is not the start of a unit is ignored. Null means nothing is folded.
    /// </param>
    public static DocumentLayout Build(RenderDocument doc, int width, LayoutCache cache, IReadOnlySet<int>? folded = null,
        int? readingWidth = null, bool wrapCode = true, bool editable = false, bool asciidoc = false)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);

        ImmutableArray<FoldUnit> units = doc.FoldUnits;
        FoldLayout folds = FoldLayout.Of(doc.Blocks.Length, units, folded);

        var lines = ImmutableArray.CreateBuilder<DisplayLine>();
        var columns = ImmutableArray.CreateBuilder<ImmutableArray<int>>();
        var starts = ImmutableArray.CreateBuilder<int>(doc.Blocks.Length);
        var ends = ImmutableArray.CreateBuilder<int>(doc.Blocks.Length);
        var searchStarts = ImmutableArray.CreateBuilder<int>(doc.Blocks.Length);
        var firstLines = ImmutableArray.CreateBuilder<int>(doc.Blocks.Length);
        var maxEnds = ImmutableArray.CreateBuilder<int>(doc.Blocks.Length);
        var blocks = ImmutableArray.CreateBuilder<BlockLayout>(doc.Blocks.Length);
        int maxEnd = int.MinValue;
        var editableStops = ImmutableDictionary.CreateBuilder<int, (int Line, int Column)>();

        // The stops of a row that has no text: at each space the source line holds from an offset, and after the last one.
        // An AsciiDoc item that {empty} holds open has that before them: both sides of it are the first stop.
        DisplayLine Stops(ImmutableArray<Cell>.Builder cells, int from, int ownerStart, int line, int protection = 0)
        {
            int prefix = cells.Count;
            int end = from;
            while (end < doc.Text.Length && doc.Text[end] == ' ') end++;
            for (int at = from; at <= end; at++)
            {
                int offset = at == from ? from - protection : at;
                editableStops[offset] = editableStops[at] = (line, cells.Count);
                cells.Add(new Cell(" ", 1, new CellStyle(StyleRole.Body), offset - ownerStart, -1));
            }
            return new DisplayLine(cells.ToImmutable(), (end == from ? from - protection : end) - ownerStart, false, prefix)
            {
                EditableBlank = true,
            };
        }

        // A blank source line. Its quote markers are drawn as bars; the new line of a hard break is indented as its block is.
        void AddBlank(int offset, int ownerStart, RenderBlock? broken = null)
        {
            var cells = LinePrefix.Gutter().ToBuilder();
            int content = offset;
            if (broken != null)
            {
                var containers = LinePrefix.Containers(broken, showMarker: false);
                cells.AddRange(containers);
                int limit = Math.Min(doc.Text.Length, offset + LinePrefix.Width(containers));
                while (content < limit && doc.Text[content] is ' ' or '\t' or '>') content++;
            }
            else
            {
                while (QuoteMarkerEnd(doc.Text, content) is int after)
                {
                    cells.AddRange(SyntheticCell.Text("│ ", StyleRole.QuoteBar));
                    content = after;
                }
            }
            var row = Stops(cells, content, ownerStart, lines.Count);
            lines.Add(row);
            columns.Add(BlockLayout.ColumnsOf(row.Cells));
        }

        // A list item with no text yet: its row has the stop where the text would be written.
        void AddEmptyStop(RenderBlock block)
        {
            // A task box or a marker is not text, and neither is the space the editing projection shows after it.
            static bool Text(Cell c) => c.IsMapped && c.Style.Role is not (StyleRole.TaskBox or StyleRole.ListMarker) && c.Text != " ";
            if (block.Kind != BlockKind.Paragraph && !(asciidoc && block.Kind == BlockKind.Heading) || block.Runs.Any(run => run.Cells.Any(Text))) return;
            int at = block.End, protection = 0;
            if (asciidoc)
            {
                if (!doc.Text.AsSpan(0, at).EndsWith("{empty}")) return;
                protection = "{empty}".Length;
            }
            else
            {
                if (block.Containers is not [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]) return;
                if (at > 0 && at < doc.Text.Length && doc.Text[at] == ' ' && doc.Text[at - 1] != ' ') at++;
                // A marker with no space after it has no place for text yet.
                if (at == 0 || doc.Text[at - 1] is not (' ' or '\t')) return;
            }
            DisplayLine drawn = lines[^1];
            var cells = drawn.Cells.IsEmpty ? LinePrefix.Gutter().ToBuilder()
                : drawn.Cells.Where(c => !(c.IsMapped && c.Text == " " && block.Start + c.Offset >= at - 1)).ToImmutableArray().ToBuilder();
            lines[^1] = Stops(cells, at, block.Start, lines.Count - 1, protection);
            // The space after a task box is drawn but stands for no cell: before it the caret is where the text goes too.
            int space = at - protection - 1;
            if (space > 0 && doc.Text[space] == ' ' && doc.Text[space - 1] == ']') editableStops[space] = editableStops[at];
            columns[^1] = BlockLayout.ColumnsOf(lines[^1].Cells);
        }

        void AddSeparator(RenderBlock owner, RenderBlock next)
        {
            ImmutableArray<Cell> separator = LinePrefix.Separator(owner, next);
            lines.Add(new DisplayLine(separator, owner.End - owner.Start, false, separator.Length));
            columns.Add(BlockLayout.ColumnsOf(separator));
        }

        // The rows between a block and the next one. Items of a tight list have no separator, only the new line of a hard break,
        // unless there are blank lines enough for an empty paragraph between them.
        void AddGap(RenderBlock owner, RenderBlock? next, bool showBlanks, bool separate = true)
        {
            int start = GapStart(doc.Text, owner.End);
            int end = next == null ? doc.Text.Length : PhysicalLineStart(doc.Text, next.Start);
            var breaks = showBlanks ? Breaks(doc.Text, start, end) : null;
            int first = 0;
            // The new line of a hard break belongs to the paragraph, also where markup follows it, such as a closing
            // delimiter. Lay out the remaining gap exactly as it will appear once this line contains text.
            if (showBlanks && IsHardBreak(doc.Text, start, owner, asciidoc) &&
                BlankLineAfter(doc.Text, start) is int broken && (next == null || broken < end))
            {
                AddBlank(broken, owner.Start, owner);
                first = 1;
            }
            int count = (breaks?.Count ?? first) - first;

            if (!separate && count < 4) return;
            if (next != null || count >= 2)
                AddSeparator(owner, count > 0 && QuoteMarkerEnd(doc.Text, breaks![first]) != null ? owner : next ?? owner);
            if (breaks == null) return;

            // A paragraph starts after two line endings. Reserve the separator
            // before the next block too, unless there is just one extra blank.
            int limit = next == null ? breaks.Count : breaks.Count - (count == 3 ? 1 : 2);
            for (int i = first + 1; i < limit; i++) AddBlank(breaks[i], owner.Start);
            if (next != null && count >= 4) AddSeparator(owner, next);
        }

        if (editable && doc.Blocks.IsEmpty && doc.Text.Length > 0 &&
            doc.Text.All(ch => ch is ' ' or '>' or '\r' or '\n'))
        {
            var breaks = Breaks(doc.Text, 0, doc.Text.Length);
            if (breaks != null)
            {
                AddBlank(0, 0);
                foreach (int offset in breaks) AddBlank(offset, 0);
            }
        }

        if (editable && doc.Blocks.Length > 0 && !folds.Hidden[0])
        {
            var leading = Breaks(doc.Text, 0, PhysicalLineStart(doc.Text, doc.Blocks[0].Start));
            if (leading != null && leading.Count >= 1)
            {
                AddBlank(0, doc.Blocks[0].Start);
                for (int i = 0; i < leading.Count - 2; i++) AddBlank(leading[i], doc.Blocks[0].Start);
                if (leading.Count >= 2) AddSeparator(doc.Blocks[0], doc.Blocks[0]);
            }
        }

        // The empty new line of a hard break reads as a blank line, which makes a Markdown list loose until text is
        // typed there. A list with no other blank line keeps its items together.
        bool InItem(int index) => doc.Blocks[index].Containers.Any(c => c.Kind is ContainerKind.BulletItem or ContainerKind.OrderedItem);
        bool OnlyBreaksLoosen(int low, int high)
        {
            bool broken = false;
            for (int i = low; i < high; i++)
            {
                RenderBlock owner = doc.Blocks[i];
                int start = GapStart(doc.Text, owner.End);
                int count = Breaks(doc.Text, start, PhysicalLineStart(doc.Text, doc.Blocks[i + 1].Start))?.Count ?? 0;
                bool breaks = count == 2 && IsHardBreak(doc.Text, start, owner, asciidoc);
                if (count > 1 && !breaks) return false;
                broken |= breaks;
            }
            return broken;
        }
        // A run of item blocks is looked at once: up to where it has been, and up to where it stays together.
        int checkedThrough = -1, joinedThrough = -1;

        for (int index = 0; index < doc.Blocks.Length; index++)
        {
            RenderBlock block = doc.Blocks[index];
            firstLines.Add(lines.Count);
            starts.Add(block.Start);
            ends.Add(block.End);

            if (folds.Hidden[index])
            {
                searchStarts.Add(block.Start);
                blocks.Add(BlockLayout.Hidden);
            }
            else
            {
                int blockWidth = block.Kind == BlockKind.Table ? width : Math.Min(width, readingWidth ?? width);
                BlockLayout layout = cache.Get(doc, block, blockWidth, folds.FoldedLines[index], block.Kind == BlockKind.Code && !wrapCode ? width : null);
                searchStarts.Add(block.Start + Math.Min(0, layout.MinOffset));
                blocks.Add(layout);
                lines.AddRange(layout.Lines);
                columns.AddRange(layout.Columns);
                if (editable && folds.FoldedLines[index] == null) AddEmptyStop(block);
                // The insertion stop after the final grapheme has no cell of its own.
                // Index it alongside blank rows so a gap of any size cannot redirect
                // the caret to the first mapped character of the following block.
                if (editable && folds.FoldedLines[index] == null &&
                    block.Kind is BlockKind.Paragraph or BlockKind.Heading)
                {
                    for (int row = layout.Lines.Length - 1; row >= 0; row--)
                    {
                        var cells = layout.Lines[row].Cells;
                        int last = cells.Length - 1;
                        while (last >= 0 && !cells[last].IsMapped) last--;
                        if (last < 0) continue;
                        int at = block.Start + cells[last].Offset;
                        int end = at + SourceCells.Length(doc, at);
                        if (end > at && EndsLine(doc.Text, end, asciidoc))
                        {
                            editableStops[end] = (firstLines[index] + row, layout.Columns[row][^1] + cells[^1].Width);
                            // A click past the text stays before a hard break's marker.
                            lines[firstLines[index] + row] = lines[firstLines[index] + row] with { Anchor = end - block.Start };
                        }
                        // What is left of the source line is markup, such as a closing mark: its offsets are at the end too.
                        for (int hidden = end + 1; end > at && hidden <= block.End && doc.Text[hidden - 1] is not ('\r' or '\n'); hidden++)
                        {
                            editableStops.TryAdd(hidden, (firstLines[index] + row, layout.Columns[row][^1] + cells[^1].Width));
                        }
                        break;
                    }
                }

                // The separator belongs to this block and is drawn before the next block that is not hidden, so a folded head is
                // followed by a blank line, and the hidden blocks leave none.
                int next = NextVisible(folds.Hidden, index + 1);
                bool showBlanks = editable && next == index + 1 && folds.FoldedLines[index] == null;
                if (next == doc.Blocks.Length)
                {
                    if (showBlanks) AddGap(block, null, true);
                }
                else
                {
                    bool together = block.Tight && doc.Blocks[next].Tight || index < joinedThrough;
                    if (!together && editable && index > checkedThrough && InItem(index) && InItem(next))
                    {
                        int low = index;
                        while (low > 0 && InItem(low - 1)) low--;
                        for (checkedThrough = next; checkedThrough + 1 < doc.Blocks.Length && InItem(checkedThrough + 1);) checkedThrough++;
                        if (OnlyBreaksLoosen(low, checkedThrough))
                        {
                            together = true;
                            joinedThrough = checkedThrough;
                        }
                    }
                    AddGap(block, doc.Blocks[next], showBlanks, separate: !together);
                }
            }

            maxEnd = Math.Max(maxEnd, block.End);
            maxEnds.Add(maxEnd);
        }

        return new DocumentLayout(
            width,
            lines.ToImmutable(),
            columns.ToImmutable(),
            folds,
            starts.ToImmutable(),
            ends.ToImmutable(),
            searchStarts.ToImmutable(),
            firstLines.ToImmutable(),
            maxEnds.ToImmutable(),
            blocks.ToImmutable(),
            editableStops.ToImmutable());
    }

    // Where the next line starts, when it holds no text.
    private static int? BlankLineAfter(string text, int at)
    {
        int line = text.IndexOf('\n', at) + 1;
        if (line == 0) return null;
        int end = text.AsSpan(line).IndexOfAny('\r', '\n');
        var rest = end < 0 ? text.AsSpan(line) : text.AsSpan(line, end);
        return rest.IndexOfAnyExcept(' ', '\t', '>') < 0 ? line : null;
    }

    // Whether nothing but a hard break's marker is between an offset and the end of its line.
    private static bool EndsLine(string text, int at, bool asciidoc)
    {
        int end = text.AsSpan(at).IndexOfAny('\r', '\n');
        var rest = end < 0 ? text.AsSpan(at) : text.AsSpan(at, end);
        return rest.IsEmpty || rest.SequenceEqual(asciidoc ? " +" : "\\");
    }

    // Where a quote marker and its space end, when one comes next on the line.
    private static int? QuoteMarkerEnd(string text, int at)
    {
        while (at < text.Length && text[at] is ' ' or '\t') at++;
        if (at >= text.Length || text[at] != '>') return null;
        return at + 1 < text.Length && text[at + 1] == ' ' ? at + 2 : at + 1;
    }

    // Gap offsets are physical line starts, including CRLF as one break. Anything but blanks and quote markers is hidden markup.
    private static List<int>? Breaks(string text, int start, int end)
    {
        if (start < 0 || end < start || end > text.Length) return null;
        var result = new List<int>();
        for (int i = start; i < end; i++)
        {
            if (text[i] == '\r' && i + 1 < end && text[i + 1] == '\n') { result.Add(i + 2); i++; }
            else if (text[i] == '\n') result.Add(i + 1);
            else if (text[i] is not (' ' or '\t' or '>')) return null;
        }
        return result;
    }

    private static int PhysicalLineStart(string text, int offset)
    {
        int line = Math.Clamp(offset, 0, text.Length);
        while (line > 0 && text[line - 1] != '\n') line--;
        return line;
    }

    private static int GapStart(string text, int end)
    {
        if (end > 0 && end <= text.Length && text[end - 1] == '\n')
            return end > 1 && text[end - 2] == '\r' ? end - 2 : end - 1;
        return end;
    }

    private static bool IsHardBreak(string text, int start, RenderBlock block, bool asciidoc)
    {
        if (block.Kind != BlockKind.Paragraph) return false;
        if (asciidoc) return start >= 2 && text.AsSpan(start - 2, 2).SequenceEqual(" +");
        int slash = start;
        while (slash > 0 && text[slash - 1] == '\\') slash--;
        return (start - slash) % 2 == 1;
    }

    /// <summary>The source caret offset of an editable blank row, or null on other rows.</summary>
    public int? BlankOffset(int line)
    {
        CheckLine(line);
        return _lines[line].EditableBlank ? BaseOffset(line) + _lines[line].Anchor : null;
    }

    /// <summary>The index of the first block at or after <paramref name="index"/> that is not hidden, or the block count when none is.</summary>
    private static int NextVisible(ImmutableArray<bool> hidden, int index)
    {
        while (index < hidden.Length && hidden[index])
        {
            index++;
        }

        return index;
    }

    /// <summary>The display line at an index.</summary>
    /// <param name="index">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    public DisplayLine Line(int index)
    {
        CheckLine(index);
        return _lines[index];
    }

    /// <summary>
    /// The absolute offset that the relative offsets of a line add to: the start of the block the line belongs to. A separator
    /// belongs to the block before it.
    /// </summary>
    /// <param name="index">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    public int BaseOffset(int index)
    {
        CheckLine(index);
        return _blockStarts.IsEmpty ? 0 : _blockStarts[BlockOf(index)];
    }

    /// <summary>
    /// The <see cref="BlockLayout.ScrollWidth"/> of a line's block: the width of the block's content when it is a table wider than
    /// the screen, else 0. A separator line belongs to no block's content and gives 0.
    /// </summary>
    /// <param name="index">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    public int ScrollWidthOf(int index)
    {
        CheckLine(index);
        if (_blockStarts.IsEmpty) return 0;
        int block = BlockOf(index);
        bool separator = index < _firstLines[block] || index - _firstLines[block] >= _blocks[block].Lines.Length;
        return separator ? 0 : _blocks[block].ScrollWidth;
    }

    /// <summary>The text of a line: its cell texts joined.</summary>
    /// <param name="line">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    public string TextOf(int line)
    {
        CheckLine(line);
        return string.Concat(_lines[line].Cells.Select(cell => cell.Text));
    }

    /// <summary>
    /// The absolute source offset of the cell at a column of a line. On a synthetic cell, or past the last cell, it is the next
    /// mapped cell to the right on the line; when there is none, the line's anchor. A column inside a wide cell gives that cell.
    /// </summary>
    /// <param name="line">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    /// <param name="column">The screen column; negative columns count as 0.</param>
    public int OffsetAt(int line, int column)
    {
        DisplayLine row = Line(line);
        int baseOffset = BaseOffset(line);
        ImmutableArray<Cell> cells = row.Cells;
        ImmutableArray<int> columns = _columns[line];
        int target = Math.Max(0, column);

        int index = CellCovering(cells, columns, target);

        if (index >= 0)
        {
            for (int cell = index; cell < cells.Length; cell++)
            {
                if (cells[cell].IsMapped)
                {
                    return baseOffset + cells[cell].Offset;
                }
            }
        }

        return baseOffset + row.Anchor;
    }

    /// <summary>
    /// Editable layouts resolve insertion stops on blank rows and at the ends of prose blocks, hidden markup included, first.
    /// Otherwise use the first cell with exactly that source offset, then the
    /// first mapped cell with a greater offset, so that a caret on markup lands on the text after it; otherwise the end of the
    /// last line. An empty document is (0, 0).
    /// </summary>
    /// <param name="offset">The absolute source offset.</param>
    public (int Line, int Column) PositionOf(int offset)
    {
        if (_lines.IsEmpty)
        {
            return (0, 0);
        }

        if (_editableStops.TryGetValue(offset, out var stop)) return stop;

        // Inside a hidden block, or a folded code block (whose code lines are hidden), the position is the folded head's.
        int owner = LastBlockStartingAt(offset);
        if (owner >= 0 && _redirect[owner] >= 0 && offset < _blockEnds[owner])
        {
            return HeadPosition(_redirect[owner]);
        }

        // Only the blocks from the first one that ends after the offset to the last one that starts at or before it can hold the
        // exact cell. The greater cell is the first in document order from the first block on.
        int last = LastBlockStartingAtOrBefore(offset);
        int first = FirstBlockEndingAfter(offset);
        for (int block = first; block <= last; block++)
        {
            if (_blocks[block].TryExact(offset - _blockStarts[block], out (int Line, int Column) exact))
            {
                return (_firstLines[block] + exact.Line, exact.Column);
            }
        }

        for (int block = first; block < _blocks.Length; block++)
        {
            if (_blocks[block].TryGreater(offset - _blockStarts[block], out (int Line, int Column) next))
            {
                return (_firstLines[block] + next.Line, next.Column);
            }
        }

        int lastLine = _lines.Length - 1;
        return (lastLine, _lines[lastLine].Cells.Sum(cell => cell.Width));
    }

    /// <summary>
    /// The position of a folded head: its first line, and the column of its first mapped cell (column 0 when it has none). A folded
    /// code block's first mapped cell is its header label.
    /// </summary>
    /// <param name="head">The index of the head block.</param>
    private (int Line, int Column) HeadPosition(int head) =>
        _blocks[head].TryFirstMapped(out (int Line, int Column) first)
            ? (_firstLines[head] + first.Line, first.Column)
            : (_firstLines[head], 0);

    /// <summary>
    /// The index of the last block that starts at or before an offset, or -1 when none does. The starts are in document order.
    /// </summary>
    /// <param name="offset">The absolute source offset.</param>
    private int LastBlockStartingAt(int offset)
    {
        int low = 0;
        int high = _blockStarts.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_blockStarts[middle] <= offset)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>
    /// The index of the cell that covers a screen column, or -1 when none does. The columns never decrease along a line, so a
    /// binary search finds the last cell that starts at or before the column; the cells with no width that share its column
    /// are skipped to reach the cell that has one.
    /// </summary>
    /// <param name="cells">The cells of the line.</param>
    /// <param name="columns">The screen column of each cell (see <see cref="BlockLayout.ColumnsOf"/>).</param>
    /// <param name="target">The screen column, at least 0.</param>
    private static int CellCovering(ImmutableArray<Cell> cells, ImmutableArray<int> columns, int target)
    {
        int low = 0;
        int high = columns.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (columns[middle] <= target)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (int cell = low - 1; cell >= 0; cell--)
        {
            if (cells[cell].Width > 0)
            {
                return target < columns[cell] + cells[cell].Width ? cell : -1;
            }
        }

        return -1;
    }

    /// <summary>
    /// The fold unit whose head is on a line: a section's heading lines, or a code unit's header line (not its code lines). Null
    /// when the line is not part of a head, including the separator after one.
    /// </summary>
    /// <param name="line">The line, from 0 to <see cref="LineCount"/> minus 1.</param>
    public FoldUnit? FoldUnitAt(int line)
    {
        CheckLine(line);
        if (_blockStarts.IsEmpty) return null;
        int block = BlockOf(line);
        int unit = _unitOfBlock[block];
        if (unit < 0)
        {
            return null;
        }

        FoldUnit found = _units[unit];
        int headLines = found.Kind == FoldUnitKind.Code ? 1 : _blocks[block].Lines.Length;
        return line >= _firstLines[block] && line < _firstLines[block] + headLines ? found : null;
    }

    /// <summary>The block that owns a line: the last block whose first line is at or before it.</summary>
    private int BlockOf(int line)
    {
        int low = 0;
        int high = _firstLines.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_firstLines[middle] <= line)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The last block whose cells can start at or before an offset, or -1 when none does.</summary>
    private int LastBlockStartingAtOrBefore(int offset)
    {
        int low = 0;
        int high = _searchStarts.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_searchStarts[middle] <= offset)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>The first block whose end is after an offset, or the block count when none is. The running maximum of the ends makes this a search.</summary>
    private int FirstBlockEndingAfter(int offset)
    {
        int low = 0;
        int high = _maxEnds.Length - 1;
        int found = _maxEnds.Length;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_maxEnds[middle] > offset)
            {
                found = middle;
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }

        return found;
    }

    private void CheckLine(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _lines.Length);
    }
}
