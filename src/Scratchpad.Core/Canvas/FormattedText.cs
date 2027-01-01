using System.Collections.Immutable;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>What a text is, which decides how AsciiDoc reads it.</summary>
internal enum FormattedKind
{
    Block,
    Item,
    Cell,
}

/// <summary>A link of a text: the characters from <paramref name="Start"/> to <paramref name="End"/> show it, and it goes to <paramref name="Url"/>.</summary>
/// <param name="Start">The offset of its first shown character in the text.</param>
/// <param name="End">The offset after its last shown character.</param>
/// <param name="Url">The destination, as mdedit's parser gives it.</param>
internal readonly record struct TextLink(int Start, int End, string Url);

/// <summary>What a text shows, as <see cref="FormattedText.ShownOf"/> gives it.</summary>
/// <param name="characters">The characters with their offsets in the text, in the order of the offsets.</param>
internal sealed class ShownText((int Offset, string Text)[] characters)
{
    /// <summary>The characters shown from the source range <c>[from, to)</c>.</summary>
    public string Part(int from, int to)
    {
        int low = 0;
        int high = characters.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (characters[middle].Offset < from)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        var part = new System.Text.StringBuilder();
        for (int index = low; index < characters.Length && characters[index].Offset < to; index++)
        {
            part.Append(characters[index].Text);
        }

        return part.ToString();
    }
}

/// <summary>
/// Formatted text from mdedit's AsciiDoc parser. Each text is parsed on its own behind the pad's header, and kept, so that
/// a change parses the changed text only.
/// </summary>
internal sealed class FormattedText
{
    /// <summary>The widest a row can be, which is the widest inside of a block.</summary>
    public const int Unbounded = PadLimits.MaxSize - 2;

    /// <summary>Above this many characters of kept texts, those not used for a while are dropped.</summary>
    private const int Capacity = 4 * PadLimits.MaxBytes;

    /// <summary>The columns of mdedit's fold gutter, which a scratchpad does not have.</summary>
    private const int Gutter = 2;

    // What is parsed in front of an item and of a cell.
    private const string ItemStart = "* ";
    private const string CellStart = "[%hardbreaks]\nx\n";

    private readonly ICodeColorizer? _colorizer;
    private readonly IIncludeSource? _includes;
    private Dictionary<(FormattedKind, string), Entry> _new = [];
    private Dictionary<(FormattedKind, string), Entry> _old = [];
    private int _size;
    private string _prefix;
    private (string Text, RenderDocument Document)? _whole;

    public FormattedText(string header, ICodeColorizer? colorizer, IIncludeSource? includes)
    {
        _colorizer = colorizer;
        _includes = includes;
        _prefix = Prefix(header);
    }

    /// <summary>The number of texts parsed so far.</summary>
    public int ParseCount { get; private set; }

    /// <summary>The rows of a text at a width.</summary>
    public TextRows Get(FormattedKind kind, string text, int width, bool editable = false)
    {
        Entry entry = Find(kind, text);
        if (editable) entry = entry.Editing ??= new Entry(EditableWhitespace.Project(entry.Document), entry.Offsets, entry.SourceLength) { IsEditing = true };
        int skipped = kind == FormattedKind.Cell ? 1 : 0;
        TextRows natural = entry.Natural ??= Lay(entry, text, Unbounded, skipped);
        if (natural.Width <= width)
        {
            return natural;
        }

        if (!entry.Wrapped.TryGetValue(width, out TextRows? rows))
        {
            if (entry.Wrapped.Count >= 4)
            {
                entry.Wrapped.Clear();
            }

            entry.Wrapped[width] = rows = Lay(entry, text, width, skipped);
        }

        return rows;
    }

    /// <summary>What a text block's text is parsed behind.</summary>
    public string Header => _prefix;

    /// <summary>A text block's text behind the header, as the document that the list keys plan on. The last one is kept.</summary>
    public RenderDocument Whole(string text)
    {
        if (_whole is not { } last || last.Text != text)
        {
            _whole = last = (text, AsciidocSyntax.Instance.Parse(_prefix + text));
        }

        return last.Document;
    }

    /// <summary>Source rows with the styles of parsed inline content, keeping the source layout and offsets.</summary>
    public TextRows Source(FormattedKind kind, string text, int width)
    {
        Entry entry = Find(kind, text);
        var spans = new List<(int Start, int End, InlineStyle Style, string? Color)>();
        foreach (RenderBlock block in entry.Document.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans)
            {
                InlineStyle style = span.Kind switch
                {
                    InlineSpanKind.Strong => InlineStyle.Strong,
                    InlineSpanKind.Emphasis => InlineStyle.Emphasis,
                    InlineSpanKind.Code => InlineStyle.Code,
                    _ => InlineStyle.None,
                };
                string? color = span.Opener.StartsWith('[') ? PadTextColors.Format.RoleOf(span.Opener) : null;
                if (style != InlineStyle.None || color is not null)
                {
                    spans.Add((OffsetOf(entry, block.Start + span.InnerStart),
                        OffsetOf(entry, block.Start + span.InnerEnd), style, color));
                }
            }
        }

        TextRows source = TextRows.Source(text, width);
        var rows = new TextRow[source.Count];
        for (int row = 0; row < rows.Length; row++)
        {
            TextRow original = source.Rows[row];
            Glyph[] glyphs = original.Glyphs.Select(glyph =>
            {
                InlineStyle style = InlineStyle.None;
                string? color = null;
                int colorStart = -1;
                if (glyph.Offset < text.Length && text[glyph.Offset] != '\n')
                {
                    foreach ((int start, int end, InlineStyle flags, string? name) in spans)
                    {
                        if (start <= glyph.Offset && glyph.Offset < end)
                        {
                            style |= flags;
                            if (name is not null && start >= colorStart)
                            {
                                color = name;
                                colorStart = start;
                            }
                        }
                    }
                }

                return glyph with { Style = glyph.Style with { Inline = style }, Color = color };
            }).ToArray();
            rows[row] = original with { Glyphs = glyphs };
        }

        return new TextRows(rows);
    }

    /// <summary>A text for the change of its formatting: its offsets, read as it is shown.</summary>
    public FormatSource FormatSource(FormattedKind kind, string text)
    {
        Entry entry = Find(kind, text);
        return new FormatSource(text, entry.Document, changed => FormatSource(kind, changed))
        {
            At = offset => OffsetOf(entry, offset),
            From = _prefix.Length + (kind == FormattedKind.Cell ? CellStart.Length : 0),
        };
    }

    /// <summary>
    /// The plain text of the part <c>[from, to)</c> of a text, as mdedit's <see cref="TextExtraction.PlainText"/> gives it for the
    /// same part of its document: the shown characters, without the markup of the source.
    /// </summary>
    public string Plain(FormattedKind kind, string text, int from, int to)
    {
        Entry entry = Find(kind, text);
        return TextExtraction.PlainText(entry.Document, DocumentOffset(entry, kind, from), DocumentOffset(entry, kind, to));
    }

    // The offset in the parsed document of an offset in the text. An item or a cell is parsed from its encoded source, so the
    // first offset of the source that reads the text from that offset is taken.
    private int DocumentOffset(Entry entry, FormattedKind kind, int offset)
    {
        if (entry.Offsets is not { } offsets)
        {
            return _prefix.Length + offset;
        }

        int index = kind == FormattedKind.Item ? ItemStart.Length : CellStart.Length;
        while (index < offsets.Length - 1 && offsets[index] < offset)
        {
            index++;
        }

        return _prefix.Length + index;
    }

    /// <summary>
    /// The matches of a pattern in the shown text of a text, as offsets of the text. Markup is not searched: a match is in what is
    /// shown, as mdedit's search finds it. A match in the header of the file is left out.
    /// </summary>
    public RenderSearchResult Matches(FormattedKind kind, string text, SearchPattern pattern)
    {
        Entry entry = Find(kind, text);
        RenderSearchResult found = RenderSearch.Find(entry.Document, pattern);
        var matches = ImmutableArray.CreateBuilder<SourceRange>(found.Matches.Length);
        foreach (SourceRange range in found.Matches)
        {
            if (range.Start < _prefix.Length)
            {
                continue;
            }

            int start = OffsetOf(entry, range.Start);
            int end = OffsetOf(entry, range.End);
            if (end > start)
            {
                matches.Add(new SourceRange(start, end));
            }
        }

        return new RenderSearchResult(matches.ToImmutable(), found.TimedOut);
    }

    /// <summary>The characters that a text shows, each with its offset in the text: no markup, and no bullets, which have no source of their own.</summary>
    public ShownText ShownOf(FormattedKind kind, string text)
    {
        Entry entry = Find(kind, text);
        var characters = new List<(int Offset, string Text)>();

        // What is parsed in front of the text is not a part of it.
        int start = _prefix.Length + kind switch { FormattedKind.Item => ItemStart.Length, FormattedKind.Cell => CellStart.Length, _ => 0 };
        foreach (RenderBlock block in entry.Document.Blocks.Where(block => block.End >= start))
        {
            foreach (Cell cell in block.Runs.SelectMany(run => run.Cells))
            {
                if (cell.IsMapped && block.Start + cell.Offset >= start)
                {
                    characters.Add((OffsetOf(entry, block.Start + cell.Offset), cell.Text));
                }
            }
        }

        return new ShownText([.. characters.OrderBy(character => character.Offset)]);
    }

    /// <summary>The links of a text, in the order of the text, as the offsets of the characters they show.</summary>
    public IReadOnlyList<TextLink> Links(FormattedKind kind, string text) => LinksOf(Find(kind, text));

    /// <summary>
    /// The offset in a text of the anchor or heading that a fragment names, or null. The anchors are those of mdedit's parser,
    /// matched as <see cref="HeadingAnchors.Find"/> matches them; an anchor in the header of the file is not one of the text's.
    /// </summary>
    public int? AnchorOffset(FormattedKind kind, string text, string fragment)
    {
        Entry entry = Find(kind, text);
        ImmutableArray<HeadingAnchor> anchors = [.. entry.Document.Anchors.Where(anchor => anchor.Start >= _prefix.Length)];
        return HeadingAnchors.Find(anchors, fragment) is { } start ? OffsetOf(entry, start) : null;
    }

    // The links of a parsed text as the offsets of the characters they show; a link that shows none is left out.
    private List<TextLink> LinksOf(Entry entry) => entry.Links ??= [.. entry.Document.Blocks
        .SelectMany(block => block.Links)
        .Select(link => new TextLink(OffsetOf(entry, link.Start), OffsetOf(entry, link.End), link.Url))
        .Where(link => link.End > link.Start)
        .OrderBy(link => link.Start)];

    // The destination of the link that the character at a text offset is in, or null. The links are sorted and do not overlap, so only
    // the last one that starts at or before the offset can hold it.
    private static string? LinkAt(List<TextLink> links, int offset)
    {
        int low = 0;
        int high = links.Count - 1;
        int found = -1;
        while (offset >= 0 && low <= high)
        {
            int middle = (low + high) / 2;
            if (links[middle].Start <= offset)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found >= 0 && offset < links[found].End ? links[found].Url : null;
    }

    /// <summary>A text as inline code is written into it (see <see cref="CodeText"/>).</summary>
    public CodeText Code(FormattedKind kind, string text) => new(_prefix, kind, text);

    /// <summary>The innermost inline span containing the exact source caret.</summary>
    public (int Start, int End)? ActiveSpan(FormattedKind kind, string text, int caret)
    {
        Entry entry = Find(kind, text);
        (int Start, int End)? found = null;
        foreach (RenderBlock block in entry.Document.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans)
            {
                int start = OffsetOf(entry, block.Start + span.InnerStart);
                int end = OffsetOf(entry, block.Start + span.InnerEnd);
                if (start <= caret && caret <= end && start < end
                    && (found is null || end - start < found.Value.End - found.Value.Start))
                {
                    found = (start, end);
                }
            }
        }

        return found;
    }

    private static string Prefix(string header) =>
        header.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n') + "\n\n";

    private Entry Find(FormattedKind kind, string text)
    {
        (FormattedKind, string) key = (kind, text);
        if (_new.TryGetValue(key, out Entry? entry))
        {
            return entry;
        }

        if (!_old.TryGetValue(key, out entry))
        {
            entry = new Entry(Parse(kind, text), Offsets(kind, text), kind == FormattedKind.Block ? text.Length : Source(kind, text).Length);
        }

        if (_size > Capacity)
        {
            (_old, _new) = (_new, []);
            _size = 0;
        }

        _new[key] = entry;
        _size += text.Length + 16;
        return entry;
    }

    private RenderDocument Parse(FormattedKind kind, string text)
    {
        ParseCount++;
        RenderDocument document = AsciidocSyntax.Instance.Parse(_prefix + Source(kind, text), _colorizer, _includes);
        ImmutableArray<RenderBlock>.Builder blocks = ImmutableArray.CreateBuilder<RenderBlock>();
        foreach (RenderBlock block in document.Blocks)
        {
            // The header's title is not part of the text, and the block draws the marker of an item itself.
            if (block.Start >= _prefix.Length)
            {
                blocks.Add(kind == FormattedKind.Item && block.Containers is [{ Kind: ContainerKind.BulletItem }, ..]
                    ? block with { Containers = block.Containers.RemoveAt(0) }
                    : block);
            }
        }

        return document with { Blocks = blocks.ToImmutable() };
    }

    /// <summary>A text as AsciiDoc that reads it as the file's item or cell would.</summary>
    private static string Source(FormattedKind kind, string text)
    {
        if (kind == FormattedKind.Block)
        {
            return text;
        }

        string[] lines = text.Split('\n');
        IEnumerable<string> rest = lines.Skip(1).Select(line => LineText.Encode(line, LinePlace.Continuation));
        if (kind == FormattedKind.Item)
        {
            return string.Join('\n', rest.Prepend(ItemStart + LineText.Encode(lines[0], LinePlace.ItemStart, outermost: true)));
        }

        // A cell is a paragraph that keeps its line breaks. A line in front of the text keeps its first line from being read
        // as anything that only a first line can be; its row is left out again.
        return CellStart + string.Join('\n', lines.Select(line => LineText.Encode(line, LinePlace.Continuation)));
    }

    /// <summary>
    /// The offset in an item or cell for each offset of <see cref="Source"/>, which adds to it; null for a block, whose text is
    /// parsed as it is.
    /// </summary>
    private static int[]? Offsets(FormattedKind kind, string text)
    {
        if (kind == FormattedKind.Block)
        {
            return null;
        }

        string source = Source(kind, text);
        var offsets = new int[source.Length + 1];
        int offset = 0;
        for (int index = kind == FormattedKind.Item ? ItemStart.Length : CellStart.Length; index < source.Length; index++)
        {
            offsets[index] = offset;
            offset += offset < text.Length && source[index] == text[offset] ? 1 : 0;
        }

        offsets[^1] = text.Length;
        return offsets;
    }

    private TextRows Lay(Entry entry, string text, int width, int skipped)
    {
        List<(int Start, int End, string Name)> colors = Colors(entry.Document);
        List<TextLink> links = LinksOf(entry);
        DocumentLayout layout = DocumentLayout.Build(entry.Document, width + Gutter, new LayoutCache(),
            editable: entry.IsEditing, asciidoc: entry.IsEditing);
        var rows = new TextRow[Math.Max(1, layout.LineCount - skipped)];
        for (int line = 0; line < rows.Length; line++)
        {
            if (line + skipped >= layout.LineCount)
            {
                rows[line] = TextRow.Empty;
                continue;
            }

            ImmutableArray<Cell> cells = layout.Line(line + skipped).Cells;
            int start = layout.BaseOffset(line + skipped);
            var glyphs = new List<Glyph>(Math.Max(0, cells.Length - Gutter));
            int column = 0;
            bool rule = false;
            int? stop = layout.BlankOffset(line + skipped);

            for (int index = Gutter; index < cells.Length; index++)
            {
                Cell cell = cells[index];
                int documentOffset = start + cell.Offset;
                int localOffset = documentOffset - _prefix.Length;
                int offset = cell.IsMapped && localOffset >= 0 && localOffset < entry.SourceLength ? OffsetOf(entry, documentOffset) : -1;
                // The layout's stops on a blank row are blanks that the text does not have: they take no column here.
                if (stop is not null && cell.IsMapped && cell.Text == " " && (offset < 0 || offset >= text.Length || text[offset] != ' '))
                {
                    continue;
                }

                // A task box is a part of the item's marker: no caret stops in it, and it is not text.
                if (cell.Style.Role == StyleRole.TaskBox) offset = -1;
                int sourceEnd = offset >= 0 && entry.Document.ExpansionEnds.TryGetValue(documentOffset, out int expansionEnd)
                    ? OffsetOf(entry, expansionEnd) : -1;
                string? color = cell.IsMapped && colors.Count > 0 ? ColorAt(colors, start + cell.Offset) : null;
                rule |= cell.Style.Role == StyleRole.ThematicBreak;
                if (cell.Text == "\t")
                {
                    int size = 4 - (column % 4);
                    glyphs.Add(new Glyph(" ", size, cell.Style, offset, color, sourceEnd, LinkAt(links, offset)));
                    column += size;
                }
                else if (cell.Width == 0 && cell.Text.Length > 0 && !char.IsControl(cell.Text[0]))
                {
                    if (glyphs.Count > 0)
                    {
                        glyphs[^1] = glyphs[^1] with { Text = glyphs[^1].Text + cell.Text };
                    }
                }
                else if (cell.Text.Length > 0)
                {
                    (string shown, int size) = TextRows.Shown(cell.Text);
                    glyphs.Add(new Glyph(shown, size, cell.Style, offset, color, sourceEnd, LinkAt(links, offset)));
                    column += size;
                }
            }

            rows[line] = new TextRow([.. glyphs], column, rule) { Blank = stop is { } at ? (OffsetOf(entry, at), column) : null };
        }

        int length = OffsetOf(entry, _prefix.Length + entry.SourceLength);
        int[] boundaries = [.. entry.Document.Blocks.SelectMany(block => block.InlineSpans.SelectMany(span =>
            new[] { span.OuterStart, span.InnerStart, span.InnerEnd, span.OuterEnd }
                .Select(offset => OffsetOf(entry, block.Start + offset))))
            .Where(offset => offset >= 0 && offset <= length).Distinct()];
        return new TextRows(entry.IsEditing ? ShowAll(rows, text, width) : rows, boundaries, text);
    }

    /// <summary>
    /// The rows of the text being edited with what a formatted layout can leave out: a row for every blank line, and the
    /// blanks at the end of a line.
    /// </summary>
    private static TextRow[] ShowAll(TextRow[] rows, string text, int width)
    {
        List<int> starts = TextRows.LineStarts(text);
        var lastRows = new int[starts.Count];
        Array.Fill(lastRows, -1);
        for (int row = 0; row < rows.Length; row++)
        {
            foreach (Glyph glyph in rows[row].Glyphs.Where(glyph => glyph.Offset >= 0 && glyph.Offset <= text.Length))
            {
                lastRows[TextRows.LineAt(starts, glyph.Offset)] = row;
            }

            if (rows[row].Blank is var (at, _)) lastRows[TextRows.LineAt(starts, at)] = row;
        }

        var shown = new List<TextRow>(rows.Length);
        int copied = 0;
        int previous = -1;
        void Copy(int to)
        {
            while (copied < to) shown.Add(rows[copied++]);
        }

        for (int line = 0; line < starts.Count; line++)
        {
            int start = starts[line];
            int end = line + 1 < starts.Count ? starts[line + 1] - 1 : text.Length;
            if (lastRows[line] >= 0)
            {
                // A row that holds several lines, as one of a table, is there already.
                if (lastRows[line] < copied) continue;
                Copy(lastRows[line] + 1);
                previous = AddBlanks(shown, shown.Count - 1, start, end, text, width);
                continue;
            }

            if (!text.AsSpan(start, end - start).IsWhiteSpace()) continue;

            // A line right after a list item goes on with it: the caret is where its next letter is shown.
            int column = previous < 0 || line == 0 || string.IsNullOrWhiteSpace(text[starts[line - 1]..(start - 1)])
                ? 0 : shown[previous].Glyphs.TakeWhile(glyph => glyph.Offset < 0).Sum(glyph => glyph.Width);

            // A row that the layout left empty for it, else a new one.
            int free = copied;
            while (free < rows.Length && rows[free].IsRule && !HasText(rows[free])) free++;
            if (free < rows.Length && !HasText(rows[free]))
            {
                Copy(free + 1);
                shown[^1] = shown[^1] with { Blank = (end, column) };
            }
            else
            {
                shown.Add(TextRow.Empty with { Blank = (end, column) });
            }

            previous = AddBlanks(shown, shown.Count - 1, start, end, text, width);
        }

        Copy(rows.Length);
        return [.. shown];

        static bool HasText(TextRow row) => row.Blank is not null || row.Glyphs.Any(glyph => glyph.Offset >= 0);
    }

    // Returns the last row of the line, which can be a new one.
    private static int AddBlanks(List<TextRow> rows, int row, int start, int end, string text, int width)
    {
        int from = end;
        while (from > start && text[from - 1] is ' ' or '\t') from--;
        int shown = rows[row].Glyphs.Where(glyph => glyph.Offset >= start && glyph.Offset <= end).Select(glyph => glyph.Offset + 1)
            .DefaultIfEmpty(from).Max();
        for (int offset = Math.Max(from, shown); offset < end; offset++)
        {
            var space = new Glyph(" ", 1, new CellStyle(StyleRole.Body), offset);
            if (rows[row].Width >= width) rows.Insert(++row, new TextRow([space], 1));
            else rows[row] = rows[row] with { Glyphs = [.. rows[row].Glyphs, space], Width = rows[row].Width + 1 };

            // On a row that was blank for the line, the line now ends after its blanks.
            if (rows[row].Blank is var (at, _)) rows[row] = rows[row] with { Blank = (at, rows[row].Width) };
        }

        return row;
    }

    // Text that an include brought has no place in the source: the nearest one is taken.
    private int OffsetOf(Entry entry, int offset) => entry.Offsets is { } offsets
        ? offsets[Math.Clamp(offset - _prefix.Length, 0, offsets.Length - 1)]
        : Math.Max(0, offset - _prefix.Length);

    /// <summary>The coloured parts of a text, an inner one after the one around it.</summary>
    private static List<(int Start, int End, string Name)> Colors(RenderDocument document)
    {
        var colors = new List<(int, int, string)>();
        foreach (RenderBlock block in document.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans)
            {
                if (span.Opener.StartsWith('[') && PadTextColors.Format.RoleOf(span.Opener) is { } name)
                {
                    colors.Add((block.Start + span.InnerStart, block.Start + span.InnerEnd, name));
                }
            }
        }

        return colors;
    }

    private static string? ColorAt(List<(int Start, int End, string Name)> colors, int offset)
    {
        string? name = null;
        int start = -1;
        foreach ((int from, int to, string color) in colors)
        {
            if (from <= offset && offset < to && from >= start)
            {
                (name, start) = (color, from);
            }
        }

        return name;
    }

    /// <summary>
    /// A text as inline code is written into it: its document, parsed from its source behind the header without included files, and the
    /// offsets between the text and that document. Inline code is one line, so each offset maps exactly. A change is read back: it is refused
    /// when the new text would not read as the edited source, apart from the <c>{empty}</c> that a text's line gets at its end.
    /// </summary>
    public sealed class CodeText
    {
        private const string Empty = "{empty}";

        private readonly string _header;
        private readonly FormattedKind _kind;
        private readonly string _text;
        private readonly string _source;
        private readonly int _head;
        private readonly int[]? _offsets;
        private readonly int[] _index;

        internal CodeText(string header, FormattedKind kind, string text)
        {
            _header = header;
            _kind = kind;
            _text = text;
            _source = Source(kind, text);
            _head = kind switch
            {
                FormattedKind.Item => ItemStart.Length,
                FormattedKind.Cell => CellStart.Length,
                _ => 0,
            };
            _offsets = Offsets(kind, text);
            _index = IndexesOf(text, _source, _head, _offsets);
            Document = AsciidocSyntax.Instance.Parse(header + _source);
        }

        /// <summary>The document, as the source of the text is read.</summary>
        public RenderDocument Document { get; }

        /// <summary>The document's offset of an offset of the text, where the character at it is, or the end of the text.</summary>
        public int Offset(int textOffset) => _header.Length + _index[Math.Clamp(textOffset, 0, _text.Length)];

        /// <summary>
        /// Writes what <paramref name="write"/> writes into the document, as a change of the text. A refusal is given as it is.
        /// </summary>
        /// <param name="write">Writes the code into the document, with the offsets of <see cref="Offset"/>.</param>
        /// <returns>A replacement of the text, with the caret where the edit leaves it, after the code; or a refusal.</returns>
        public ViewEditResult Write(Func<RenderDocument, ViewEditResult> write)
        {
            ViewEditResult result = write(Document);
            if (result is not ViewEditResult.Replacement edit)
            {
                return result;
            }

            int start = edit.Start - _header.Length;
            int end = start + edit.Length;
            if (start < _head || end < start || end > _source.Length)
            {
                return new ViewEditResult.Refusal(InlineCode.CantWrite);
            }

            string source = _source[..start] + edit.Text + _source[end..];
            int from = TextAt(_offsets, _head, start, _text.Length);
            int to = TextAt(_offsets, _head, end, _text.Length);
            string text = _text[..from] + edit.Text + _text[to..];
            if (Plain(Source(_kind, text)) != Plain(source))
            {
                return new ViewEditResult.Refusal(InlineCode.CantWrite);
            }

            // The caret is where the edit leaves it, which a minimal edit does not show as the end of its own text.
            int caret = TextAt(_kind == FormattedKind.Block ? null : Offsets(_kind, text), _head, edit.Caret - _header.Length, text.Length);
            return new ViewEditResult.Replacement(from, to - from, edit.Text, caret);
        }

        /// <summary>The text offset of a source index, where the source has a line's <c>{empty}</c> the text does not.</summary>
        private static int TextAt(int[]? offsets, int head, int index, int length) =>
            offsets is null ? Math.Clamp(index, 0, length) : offsets[Math.Clamp(index, head, offsets.Length - 1)];

        /// <summary>The source index of each text offset: where its character is, and after the last one for the end.</summary>
        private static int[] IndexesOf(string text, string source, int head, int[]? offsets)
        {
            var index = new int[text.Length + 1];
            if (offsets is null)
            {
                for (int offset = 0; offset <= text.Length; offset++)
                {
                    index[offset] = offset;
                }

                return index;
            }

            int last = head;
            for (int at = head; at < source.Length; at++)
            {
                // A character is taken from the text where the offset moves past it.
                if (offsets[at + 1] == offsets[at] + 1)
                {
                    index[offsets[at]] = at;
                    last = at + 1;
                }
            }

            index[text.Length] = last;
            return index;
        }

        private static string Plain(string source) => source.Replace(Empty, string.Empty, StringComparison.Ordinal);
    }

    private sealed class Entry(RenderDocument document, int[]? offsets, int sourceLength)
    {
        public RenderDocument Document { get; } = document;

        public int SourceLength { get; } = sourceLength;

        /// <summary>Whether this is the reading of a text that the cursor is in.</summary>
        public bool IsEditing { get; init; }

        public Entry? Editing { get; set; }

        /// <summary>See <see cref="FormattedText.Offsets"/>.</summary>
        public int[]? Offsets { get; } = offsets;

        public TextRows? Natural { get; set; }

        /// <summary>See <see cref="FormattedText.LinksOf"/>.</summary>
        public List<TextLink>? Links { get; set; }

        public Dictionary<int, TextRows> Wrapped { get; } = [];
    }
}
