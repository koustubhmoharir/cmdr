using System.Collections.Immutable;
using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>What a text is, which decides how AsciiDoc reads it.</summary>
internal enum FormattedKind
{
    Block,
    Item,
    Cell,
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

    public FormattedText(string header, ICodeColorizer? colorizer, IIncludeSource? includes)
    {
        _colorizer = colorizer;
        _includes = includes;
        _prefix = Prefix(header);
    }

    /// <summary>The number of texts parsed so far.</summary>
    public int ParseCount { get; private set; }

    /// <summary>The rows of a text at a width.</summary>
    public TextRows Get(FormattedKind kind, string text, int width)
    {
        Entry entry = Find(kind, text);
        int skipped = kind == FormattedKind.Cell ? 1 : 0;
        TextRows natural = entry.Natural ??= Lay(entry, Unbounded, skipped);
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

            entry.Wrapped[width] = rows = Lay(entry, width, skipped);
        }

        return rows;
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
            entry = new Entry(Parse(kind, text), Offsets(kind, text));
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

    private TextRows Lay(Entry entry, int width, int skipped)
    {
        List<(int Start, int End, string Name)> colors = Colors(entry.Document);
        DocumentLayout layout = DocumentLayout.Build(entry.Document, width + Gutter, new LayoutCache());
        var rows = new TextRow[Math.Max(0, layout.LineCount - skipped)];
        for (int line = 0; line < rows.Length; line++)
        {
            ImmutableArray<Cell> cells = layout.Line(line + skipped).Cells;
            int start = layout.BaseOffset(line + skipped);
            var glyphs = new List<Glyph>(Math.Max(0, cells.Length - Gutter));
            int column = 0;
            bool rule = false;
            for (int index = Gutter; index < cells.Length; index++)
            {
                Cell cell = cells[index];
                int offset = cell.IsMapped ? OffsetOf(entry, start + cell.Offset) : -1;
                string? color = cell.IsMapped && colors.Count > 0 ? ColorAt(colors, start + cell.Offset) : null;
                rule |= cell.Style.Role == StyleRole.ThematicBreak;
                if (cell.Text == "\t")
                {
                    int size = 4 - (column % 4);
                    glyphs.Add(new Glyph(" ", size, cell.Style, offset, color));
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
                    glyphs.Add(new Glyph(shown, size, cell.Style, offset, color));
                    column += size;
                }
            }

            rows[line] = new TextRow([.. glyphs], column, rule);
        }

        return new TextRows(rows);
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

    private sealed class Entry(RenderDocument document, int[]? offsets)
    {
        public RenderDocument Document { get; } = document;

        /// <summary>See <see cref="FormattedText.Offsets"/>.</summary>
        public int[]? Offsets { get; } = offsets;

        public TextRows? Natural { get; set; }

        public Dictionary<int, TextRows> Wrapped { get; } = [];
    }
}
