using System.Text.RegularExpressions;
using Mdedit.Core.Render;

namespace Mdedit.Core.Editing;

/// <summary>Plans structural edits to AsciiDoc source at rendered caret positions.</summary>
public static class AsciidocStructure
{
    /// <summary>The markers of AsciiDoc's bulleted and numbered items: a number, a letter or a roman numeral counts as one.</summary>
    internal const string ItemMarker = @"(?:\*+|\.+|-|[0-9]+\.|[A-Za-z]\.|[IVXivx]+\))";

    private static readonly Regex Item = new(@"^(?<indent>[ \t]*)(?<marker>" + ItemMarker + @"|[^\r\n:]+::)(?<space>[ \t]+)(?<task>\[[ xX*]\][ \t]+)?", RegexOptions.Compiled);

    private static readonly Regex QuoteMarker = new(@"^(?:>[ \t]*)+", RegexOptions.Compiled);

    private static (int Start, int End) Line(string text, int at)
    {
        int start = at, end = at;
        while (start > 0 && text[start - 1] is not ('\r' or '\n')) start--;
        while (end < text.Length && text[end] is not ('\r' or '\n')) end++;
        return (start, end);
    }

    private static readonly Regex HeadingMarker = new(@"^(?:=+|#+)[ \t]+", RegexOptions.Compiled);

    private static RenderBlock? Block(RenderDocument doc, int at) =>
        doc.Blocks.FirstOrDefault(b => b.Start <= at && at <= b.End && b.Kind is BlockKind.Paragraph or BlockKind.Code);

    private static int IndexOf(RenderDocument doc, RenderBlock block) => doc.Blocks.IndexOf(block);

    private static RenderDocument Parse(string text) => AsciidocSyntax.Instance.Parse(text);

    private static AsciidocPlan? Verified(IEnumerable<BlockShape> expected, string text, int caret) =>
        BlockSplit.Reads(expected, Parse(text)) ? new(text, caret) : null;

    // Join and Indent return null where they do not apply, so a result that does not read is a refusal, which opens the source.
    private static AsciidocPlan Checked(RenderDocument doc, int at, IEnumerable<BlockShape> expected, string text, int caret) =>
        Verified(expected, text, caret) ?? new(doc.Text, at, Refusal: EditMessages.CantEdit);

    private static AsciidocPlan? Break(RenderDocument doc, int index, string before, string after, string text, int caret) =>
        BlockSplit.ReadsAsBreak(doc, index, before, after, text, caret, Parse) ? new(text, caret) : null;

    // What marks an item in Markdown, and in AsciiDoc, which has more.
    private const string MarkdownMarker = @"[-+]|\*+|\.+|\d{1,9}[.)]";
    private const string AsciidocMarker = MarkdownMarker + "|" + ItemMarker;

    // The quote markers and the item marker on a line that holds nothing else.
    private static Regex EmptyLineOf(string marker) => new(@"^(?<quote>(?:[ \t]*>)*)(?<indent>[ \t]*)(?:(?<marker>" + marker +
        @")[ \t]+(?:\[[ xX*]\][ \t]+)?(?:\{empty\})?)?$", RegexOptions.Compiled);

    private static Regex NextPrefixOf(string marker) => new(@"^(?:[ \t]*>[ \t]?)*(?:[ \t]*(?:" + marker +
        @")[ \t]+(?:\[[ xX*]\][ \t]+)?)?", RegexOptions.Compiled);

    private static readonly Regex MarkdownEmptyLine = EmptyLineOf(MarkdownMarker), AsciidocEmptyLine = EmptyLineOf(AsciidocMarker);
    private static readonly Regex MarkdownNextPrefix = NextPrefixOf(MarkdownMarker), AsciidocNextPrefix = NextPrefixOf(AsciidocMarker);

    /// <summary>The quote markers at the start of a line that holds nothing but them and an item's marker, else nothing.</summary>
    public static string QuoteOf(string line, bool asciidoc) => (asciidoc ? AsciidocEmptyLine : MarkdownEmptyLine).Match(line).Groups["quote"].Value;

    /// <summary>
    /// The quote markers and the item marker before an offset, on a line that holds nothing else, in Markdown or AsciiDoc. It is
    /// null on a blank paragraph, and where the user typed spaces after the marker.
    /// </summary>
    public static Match? EmptyPrefix(string text, int at, bool asciidoc)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (HardBreakBefore(text, at, asciidoc) is not null) return null;
        int line = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        int end = text.IndexOfAny(['\r', '\n'], at);
        if (text[at..(end < 0 ? text.Length : end)] is not ("" or "{empty}")) return null;
        var match = (asciidoc ? AsciidocEmptyLine : MarkdownEmptyLine).Match(text[line..at]);
        return match.Success && match.Length > 0 && !match.Value.EndsWith("  ", StringComparison.Ordinal) &&
            (match.Groups["quote"].Length > 0 || match.Groups["marker"].Success) ? match : null;
    }

    /// <summary>
    /// What Backspace removes of an <see cref="EmptyPrefix"/>: the empty item or quote line with the break before it, and the
    /// blank line that Enter wrote there. Delete joins what follows; null when nothing does.
    /// </summary>
    public static (int Start, int End)? EmptyRemoval(string text, int at, Match prefix, bool backward, bool asciidoc = true)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(prefix);
        int start, end;
        if (backward)
        {
            start = at - prefix.Length;
            end = text.AsSpan(at).StartsWith("{empty}") ? at + "{empty}".Length : at;
            if (start > 0)
            {
                start = BeforeBreak(text, start);
                int above = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
                if (above > 0 && text.AsSpan(above, start - above).IndexOfAnyExcept(' ', '>') < 0) start = BeforeBreak(text, above);
            }
        }
        else
        {
            start = text.AsSpan(0, at).EndsWith("{empty}") ? at - "{empty}".Length : at;
            end = text.AsSpan(start).StartsWith("{empty}") ? start + "{empty}".Length : start;
            int next = AfterBreak(text, end);
            if (next == end) return null;
            // With nothing to pull up, only the break goes, and the item keeps the {empty} that holds it.
            if (next == text.Length || AfterBreak(text, next) != next) start = end;
            end = next + (asciidoc ? AsciidocNextPrefix : MarkdownNextPrefix).Match(text[next..]).Length;
        }
        return (start, end);
    }

    /// <summary>Where the line break that ends at an offset starts, or the offset where none does.</summary>
    public static int BeforeBreak(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        return offset == 0 || text[offset - 1] != '\n' ? offset :
            offset >= 2 && text[offset - 2] == '\r' ? offset - 2 : offset - 1;
    }

    /// <summary>Where the line break that starts at an offset ends, or the offset where none does.</summary>
    public static int AfterBreak(string text, int offset)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.AsSpan(offset).StartsWith("\r\n") ? offset + 2 :
            offset < text.Length && text[offset] == '\n' ? offset + 1 : offset;
    }

    /// <summary>Where the marker of the hard break that starts the line at an offset is, past the line's container prefix.</summary>
    public static int? HardBreakBefore(string text, int offset, bool asciidoc)
    {
        ArgumentNullException.ThrowIfNull(text);
        while (offset > 0 && text[offset - 1] is ' ' or '>') offset--;
        int before = BeforeBreak(text, offset);
        if (before == offset) return null;
        if (asciidoc) return before >= 2 && text.AsSpan(before - 2, 2).SequenceEqual(" +") ? before - 2 : null;
        int slash = before;
        while (slash > 0 && text[slash - 1] == '\\') slash--;
        return (before - slash) % 2 == 1 ? before - 1 : null;
    }

    /// <summary>
    /// The list item whose text is on the line at an offset: where its marker's line starts, and where its text starts there.
    /// </summary>
    public static (int Line, int Content)? ItemAt(RenderDocument doc, int at)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string text = doc.Text;
        foreach (var block in doc.Blocks)
        {
            if (!block.IsFirstInItem || block.Kind != BlockKind.Paragraph ||
                block.Containers is not [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]) continue;
            var (start, end) = Line(text, block.Start);
            if (at < start || at > Line(text, block.End).End) continue;
            var item = Item.Match(text[start..end]);
            return item.Success ? (start, start + item.Length) : null;
        }
        return null;
    }

    // The heading whose line an offset is on: where the line starts and where the heading's text starts there.
    private static (RenderBlock Block, int Line, int Content)? HeadingAt(RenderDocument doc, int at)
    {
        var heading = doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Heading && b.Start <= at && at <= b.End && b.Containers.Length == 0);
        if (heading is null) return null;
        var (start, end) = Line(doc.Text, at);
        var marker = HeadingMarker.Match(doc.Text[start..end]);
        return marker.Success ? (heading, start, start + marker.Length) : null;
    }

    /// <summary>The list item or heading whose marker is on the line at an offset: where the line and the text after the marker start.</summary>
    public static (int Line, int Content)? MarkedAt(RenderDocument doc, int at)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (ItemAt(doc, at) is { } item) return item;
        return HeadingAt(doc, at) is { } heading ? (heading.Line, heading.Content) : null;
    }

    /// <summary>
    /// Where the text of the list item or heading at an offset starts, when the caret is at that start: nothing is shown
    /// between the two, though the marks that open a format can be there.
    /// </summary>
    public static int? StartOfMarkedText(RenderDocument doc, int at)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (MarkedAt(doc, at)?.Content is not int content || at < content || doc.Text.AsSpan(content, at - content).Contains('\n'))
            return null;
        bool shown = doc.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.Runs.SelectMany(run => run.Cells)
            .Select(cell => (cell, Offset: b.Start + cell.Offset))).Any(c => c.cell.IsMapped && c.Offset >= content && c.Offset < at);
        return shown ? null : content;
    }

    /// <summary>
    /// Enter where a selection may just have been removed. As in Markdown, a selection that was all of its block leaves the
    /// empty line or item: the removal is then the plan.
    /// </summary>
    /// <param name="original">The document before the removal.</param>
    /// <param name="edited">The document after it, or <paramref name="original"/>.</param>
    /// <param name="at">The caret in <paramref name="edited"/>.</param>
    /// <param name="hard">Whether this is Shift+Enter.</param>
    /// <param name="removed">The plan of the removal, or null.</param>
    public static AsciidocPlan? Enter(RenderDocument original, RenderDocument edited, int at, bool hard, AsciidocPlan? removed)
    {
        ArgumentNullException.ThrowIfNull(original);
        var plan = Enter(edited, at, hard);
        return removed != null && (edited.Text.AsSpan(0, at).EndsWith("{empty}") ||
            plan == null && edited.Blocks.Length < original.Blocks.Length) ? removed : plan;
    }

    /// <summary>
    /// Changes the level of the items on the lines from one offset to another, and of what they hold. The first of them moves
    /// in only where <see cref="Indent"/> would move it.
    /// </summary>
    /// <returns>
    /// Null when a line there is not an item's. Else the text, and the offsets before which a marker character was added or
    /// taken away: none where no item can move.
    /// </returns>
    public static (string Text, int[] Markers)? IndentItems(RenderDocument doc, int from, int to, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string text = doc.Text;
        // A selection that ends at the start of a line does not take that line.
        int last = to > from && text[to - 1] == '\n' ? to - 1 : to;
        var items = new List<(int Line, int Content)>();
        for (int at = Line(text, from).Start; at <= last; at = AfterBreak(text, Line(text, at).End))
        {
            var (start, end) = Line(text, at);
            if (!text.AsSpan(start, end - start).IsWhiteSpace())
            {
                if (ItemAt(doc, start) is not { } item) return null;
                items.Add(item);
            }
            if (end == text.Length) break;
        }
        if (items.Count == 0) return null;

        var markers = new SortedSet<int>();
        var moved = new HashSet<int>();
        foreach (var (line, content) in items.Distinct())
        {
            var item = Item.Match(text[line..content]);
            string marker = item.Groups["marker"].Value;
            int position = line + item.Groups["marker"].Index;
            if (markers.Contains(position) || marker.Any(c => c != marker[0]) || marker[0] is not ('*' or '.') ||
                backwards && marker.Length == 1) continue;
            // The first item to move in needs one before it to move under.
            if (!backwards && markers.Count == 0 && Indent(doc, content, false) is not { Refusal: null }) break;
            markers.UnionWith([position, .. Descendants(text, Line(text, line).End, marker)]);
        }

        string changed = markers.Reverse().Aggregate(text, (result, position) =>
            backwards ? result.Remove(position, 1) : result.Insert(position, result[position..(position + 1)]));
        foreach (int position in markers) moved.Add(Line(text, position).Start);
        var expected = BlockShape.Of(doc);
        var read = BlockShape.Of(Parse(changed));
        int step = backwards ? -1 : 1;
        bool reads = read.Length == expected.Length && doc.Blocks.Select((block, i) => read[i].Text == expected[i].Text &&
            read[i].Containers.Length == expected[i].Containers.Length + (moved.Contains(Line(text, block.Start).Start) ? step : 0))
            .All(same => same);
        return reads ? (changed, [.. markers]) : (text, []);
    }

    /// <summary>
    /// A line break that does not split its block, at an offset in or beside a format: the marks are not read across a line, so
    /// the break goes outside those the offset is at the edge of, and closes and reopens those around it. Null where a plain
    /// break at the offset does the same.
    /// </summary>
    public static (string Text, int Caret)? BreakFormats(RenderDocument doc, int at, string separator)
    {
        if (Formats(doc, at, separator) is not var (text, caret)) return null;
        var plan = KeepLines(doc, new(text, caret));
        return (plan!.Text, plan.Caret);
    }

    /// <summary>Removes a range of lines' source, and keeps what the lines that are left are.</summary>
    public static AsciidocPlan Remove(RenderDocument doc, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return KeepLines(doc, new(doc.Text.Remove(start, end - start), start))!;
    }

    private static AsciidocPlan? KeepLines(RenderDocument doc, AsciidocPlan? plan) => plan is null ? null :
        AsciidocEditing.KeepLines(new(doc.Text, doc, changed => FormatSource.Of(AsciidocSyntax.Instance, changed)), plan, broke: true);

    private static (string Text, int Caret)? Formats(RenderDocument doc, int at, string separator)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(separator);
        var block = doc.Blocks.FirstOrDefault(b => b.Kind is BlockKind.Paragraph or BlockKind.Heading && b.Start <= at && at <= b.End);
        if (block is null || BlockSplit.At(doc, block, at, markdown: false) is not { } cut) return null;
        if (BlockSplit.LineBreakAt(doc, block, at, markdown: false) is not null)
        {
            // A break that is already there stays behind the new one.
            if (cut.Before.Length + cut.After.Length > 0)
            {
                string line = doc.Text[..cut.From] + cut.Before + separator;
                return (line + doc.Text[cut.From..cut.To] + cut.After + doc.Text[cut.To..], line.Length);
            }
            return BlockSplit.Point(doc.Text, block, at, markdown: false) is int point && point != at
                ? (doc.Text.Insert(point, separator), Math.Max(point, at) + separator.Length) : null;
        }
        string head = doc.Text[..cut.From] + cut.Before + separator;
        // Nothing to close or open again, and no other place for it.
        if (cut.From + cut.Before.Length == at && cut.Before == doc.Text[cut.From..at] && cut.After == doc.Text[at..cut.To]) return null;
        string split = head + cut.After + doc.Text[cut.To..];
        // Literal marks before the break can make something else of the closing marks: the plain break escapes them.
        var (row, _) = Line(doc.Text, at);
        if (doc.Text.AsSpan(row, at - row).IndexOfAny("*_`#") >= 0 && Shown(Parse(split)) != Shown(doc)) return null;
        return (split, head.Length + cut.Caret(at));
    }

    private static string Shown(RenderDocument doc) => string.Concat(doc.Blocks.SelectMany(b => b.Runs).SelectMany(run => run.Cells)
        .Where(cell => cell.IsMapped && !string.IsNullOrWhiteSpace(cell.Text)).Select(cell => cell.Text));

    private static readonly Regex Delimiter = new(@"^(?:" + AsciidocEditing.BlockDelimiters + @")[ \t]*$", RegexOptions.Compiled);

    /// <summary>
    /// Whether an offset is where the structure of a delimited block or table is written, which is no place for the caret: on a
    /// delimiter line, or in a table outside its cells.
    /// </summary>
    public static bool OnDelimiter(RenderDocument doc, int at)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string text = doc.Text;
        if (doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Table && b.Start <= at && at <= b.End) is { Table: { } table } block &&
            !table.SourceCells.IsDefaultOrEmpty && AsciidocTables.IsClosed(text, block))
        {
            // A cell goes on over the blanks after it.
            return !table.SourceCells.SelectMany(row => row).Any(cell => cell is not null && cell.Start <= at &&
                (at <= cell.End || text.AsSpan(cell.End, at - cell.End).IndexOfAnyExcept(' ', '\t') < 0));
        }
        var (start, end) = Line(text, at);
        return Delimiter.IsMatch(text[start..end]) &&
            !AsciidocEditing.EndsOpenDelimiter(new(text, doc, changed => FormatSource.Of(AsciidocSyntax.Instance, changed)), at) &&
            !doc.Blocks.Any(b => b.Start < end && b.End > start &&
            b.Runs.SelectMany(run => run.Cells).Any(cell => cell.IsMapped && b.Start + cell.Offset >= start && b.Start + cell.Offset < end));
    }

    /// <summary>
    /// The place nearest to an offset that is not a delimited block's structure, rather after it than before; the offset
    /// itself where there is none in the range.
    /// </summary>
    public static int OffDelimiter(RenderDocument doc, int at, int low, int high)
    {
        if (!OnDelimiter(doc, at)) return at;
        for (int away = 1; away <= high - low; away++)
        {
            if (at + away <= high && !OnDelimiter(doc, at + away)) return at + away;
            if (at - away >= low && !OnDelimiter(doc, at - away)) return at - away;
        }
        return at;
    }

    /// <summary>Splits prose, a heading or a list item, or inserts a line break in prose or a listing.</summary>
    public static AsciidocPlan? Enter(RenderDocument doc, int at, bool hard)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var plan = KeepLines(doc, Broken(doc, at, hard, out bool escaped));
        return escaped && plan is { Refusal: null } && plan.Caret < plan.Text.Length && plan.Text[plan.Caret] == '\\'
            ? plan with { Caret = plan.Caret + 1 } : plan;
    }

    private static AsciidocPlan? Broken(RenderDocument doc, int at, bool hard, out bool escaped)
    {
        escaped = false;
        if (at < 0 || at > doc.Text.Length) return null;
        string text = doc.Text, nl = LineEnding.Of(text);
        // An escape that is not shown stays with the character it keeps literal, and the caret stays after it.
        if (at > 0 && at < text.Length && text[at - 1] == '\\' && !doc.Blocks.Any(b =>
                b.Runs.SelectMany(run => run.Cells).Any(cell => cell.IsMapped && b.Start + cell.Offset == at - 1)))
        {
            escaped = true;
            at--;
        }
        var block = Block(doc, at);
        var (start, end) = Line(text, at);
        var heading = doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Heading && b.Start <= at && at <= b.End && b.Containers.Length == 0);
        if (heading is not null)
        {
            // A heading has no line breaks: Shift+Enter is Enter there.
            if (at == heading.End) return new(text.Insert(at, nl + nl), at + nl.Length * 2);
            if (HeadingAt(doc, at) is not { } title || at <= title.Content) return null;
            return Split(doc, heading, at, nl + nl + text[start..title.Content], item: false);
        }
        // The parser can end a paragraph before its editable trailing spaces.
        block ??= doc.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Paragraph && b.Start >= start &&
            b.End <= at && text.AsSpan(b.End, at - b.End).IndexOfAnyExcept(' ') < 0);
        if (block is null)
        {
            // Enter on an empty line of a quote ends the quote, leaving the blank line that sets what follows apart.
            string marks = QuoteMarker.Match(text[start..end]).Value;
            if (!hard && at == end && marks.Length > 0 && marks.Length == end - start)
            {
                string outer = marks.TrimEnd()[..^1], above = outer.TrimEnd() + nl;
                int from = start > 0 && Line(text, BeforeBreak(text, start)) is var (s, e) && text.AsSpan(s, e - s).TrimEnd().SequenceEqual(marks.TrimEnd())
                    ? s : start;
                return Replace(text, from, end - from, above + outer, from + above.Length + outer.Length);
            }
            var empty = Item.Match(text[start..end]);
            return !hard && empty.Success && at == end && string.IsNullOrWhiteSpace(text[(start + empty.Length)..end])
                ? Replace(text, start, end - start, "", start)
                : null;
        }
        if (block.Kind == BlockKind.Code)
        {
            if (at < block.Start || at > block.End || text[start..end].Trim() is "----" or "....") return null;
            var (above, below) = BlockText.Split(block, at);
            return Break(doc, IndexOf(doc, block), above, below, text.Insert(at, nl), at + nl.Length);
        }
        var term = Item.Match(text[start..end]);
        if (term.Success && term.Groups["marker"].Value.EndsWith("::", StringComparison.Ordinal))
        {
            if (at <= start + term.Groups["marker"].Index) return null;
            // Inside its text a description goes on in a further paragraph of the same entry, after an empty one at its
            // start. After its end comes a paragraph that a blank line keeps apart from the entry.
            // At the start of the text there is nothing for a hard break to end.
            if (at == start + term.Length)
            {
                string empty = "{empty}" + nl + "+" + nl;
                return new(text.Insert(at, empty), at + empty.Length);
            }
            if (!hard)
            {
                if (at == end && at >= block.End) return new(text.Insert(at, nl + nl), at + nl.Length * 2);
                return at < start + term.Length || at >= block.End ? null : Split(doc, block, at, nl + "+" + nl, item: false);
            }
        }
        // An item's marker is on its first line; its text can go on to further lines.
        var (first, firstEnd) = Line(text, block.Start);
        string quote = QuoteMarker.Match(text[first..firstEnd]).Value;
        var match = Item.Match(text[(first + quote.Length)..firstEnd]);
        bool item = match.Success && block.Containers.Any(c => c.Kind is ContainerKind.BulletItem or ContainerKind.OrderedItem);
        if (hard) return HardBreak(doc, block, at);
        // A new paragraph or item in a quote has the quote's markers, and so has the blank line before a paragraph.
        if (!item)
        {
            if (block.Containers.Length == 0) return Split(doc, block, at, nl + nl, item: false);
            return quote.Length == 0 || block.Containers.Any(c => c.Kind != ContainerKind.Quote) || at < first + quote.Length
                ? null : Split(doc, block, at, nl + quote.TrimEnd() + nl + quote, item: false);
        }
        int content = first + quote.Length + match.Length;
        if (at < content) return null;
        // An item is empty only if no line goes on with it.
        if (text[content..firstEnd].Trim() is "" or "{empty}" && first == start && block.End <= firstEnd)
        {
            // The list ends at a blank line, so that what is typed next does not go on with the item before.
            var (above, below) = Apart(text, start, end);
            if (quote.Length > 0) (above, below) = (quote.TrimEnd() + nl + quote, "");
            return Replace(text, start, end - start, above + below, start + above.Length);
        }
        string marker = match.Groups["marker"].Value;
        if (marker.Length > 1 && char.IsDigit(marker[0]) && int.TryParse(marker[..^1], out int n) && n < int.MaxValue)
            marker = (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
        else if (marker is [var letter and not ('z' or 'Z'), '.'] && char.IsAsciiLetter(letter))
            marker = (char)(letter + 1) + ".";
        string prefix = quote + match.Groups["indent"].Value + marker + match.Groups["space"].Value +
            (match.Groups["task"].Success ? "[ ] " : "");
        // Before an item's empty first line, with text on the next, an empty item goes above: the split could not tell the
        // two lines apart where breaks are hard.
        if (at == content && text[content..firstEnd] is "{empty}" && block.End > firstEnd)
        {
            int number = first + quote.Length + match.Groups["marker"].Index;
            string below = text[..number] + marker + text[(number + match.Groups["marker"].Length)..];
            string above = text[first..content] + "{empty}" + nl;
            return new(below.Insert(first, above), content + above.Length + marker.Length - match.Groups["marker"].Length);
        }
        return Split(doc, block, at, nl + prefix, item: true);
    }

    // The new block's text is protected from being read as something else only where the reading shows that it would be.
    private static AsciidocPlan? Split(RenderDocument doc, RenderBlock block, int at, string separator, bool item)
    {
        if (BlockSplit.At(doc, block, at, markdown: false) is not { } cut) return null;
        string tail = cut.After + doc.Text[cut.To..];
        // A heading shows no leading blanks, even after {empty}: those that would start the new one stay with the old.
        int blanks = block.Kind == BlockKind.Heading ? tail.Length - tail.TrimStart(' ').Length : 0;
        string head = doc.Text[..cut.From] + cut.Before + tail[..blanks] + separator;
        tail = tail[blanks..];
        int caret = head.Length + Math.Max(0, cut.Caret(at) - blanks);
        string before = BlockText.Split(block, cut.From).Before.TrimEnd(' ', '\n');
        string after = BlockText.Split(block, cut.To).After.TrimStart(' ', '\n');
        int index = IndexOf(doc, block);
        var shapes = BlockShape.Of(doc).ToList();
        BlockShape second = shapes[index] with { Text = after };
        if (item)
        {
            int depth = second.Containers.Length - 1;
            ShapeContainer old = second.Containers[depth], added = old with { Identity = int.MinValue };
            second = second with { Containers = second.Containers.SetItem(depth, added) };
            // What followed in the old item, such as its nested list, now follows in the new one.
            for (int i = index + 1; i < shapes.Count; i++)
                if (shapes[i].Containers.Length > depth && shapes[i].Containers[depth].Identity == old.Identity)
                    shapes[i] = shapes[i] with { Containers = shapes[i].Containers.SetItem(depth, added) };
        }
        shapes[index] = shapes[index] with { Text = before };
        shapes.Insert(index + 1, second);
        // AsciiDoc does not read a marker with no text as an item: {empty} holds the item open.
        if (item && (before.Length == 0 || after.Length == 0))
        {
            int empty = before.Length == 0 ? cut.From : head.Length;
            string held = (head + tail).Insert(empty, "{empty}");
            return Verified(shapes, held, before.Length == 0 ? caret + "{empty}".Length : caret) is { } plan
                ? plan with { Insertions = [(empty, "{empty}", SourceOrigin.Generated)] }
                : null;
        }
        if (after.Length == 0) shapes.RemoveAt(index + 1);
        if (before.Length == 0) shapes.RemoveAt(index);
        var verified = Verified(shapes, head + tail, caret) ?? Verified(shapes, head + "{empty}" + tail, caret + "{empty}".Length);
        if (verified is not null || block.Kind != BlockKind.Heading) return verified;
        // A literal mark before the split can pair with one that the split puts at the end of the heading: it is escaped.
        for (int mark = cut.From - 1, tried = 0; mark >= block.Start && tried < 3; mark--)
        {
            if (head[mark] is not ('*' or '_' or '`' or '#')) continue;
            tried++;
            if (Verified(shapes, head.Insert(mark, "\\") + tail, caret + 1) is { } escaped) return escaped;
        }
        return null;
    }

    private static AsciidocPlan? HardBreak(RenderDocument doc, RenderBlock block, int at)
    {
        string text = doc.Text, nl = LineEnding.Of(text);
        if (BlockSplit.Point(text, block, at, markdown: false) is not { } point) return null;
        int index = IndexOf(doc, block);
        if (BlockSplit.LineBreakAt(doc, block, point, markdown: false) is { Hard: false } soft)
            // The break that is here becomes hard.
            return Break(doc, index, BlockText.Split(block, soft.From).Before, BlockText.Split(block, soft.To).After,
                text.Insert(soft.From, " +"), soft.To + 2);
        var (before, after) = BlockText.Split(block, point);
        var (start, _) = Line(text, point);
        string quote = QuoteMarker.Match(text[start..point]).Value;
        foreach (string prefix in quote.Length == 0 ? new[] { "" } : ["", quote])
        foreach (string protection in new[] { "", "{empty}" })
        {
            string insertion = " +" + nl + prefix + protection;
            if (Break(doc, index, before, after.TrimStart(' '), text.Insert(point, insertion), point + insertion.Length) is { } plan)
                return plan;
        }
        return null;
    }

    // The line breaks that set the line from start to end apart from the lines around it.
    private static (string Above, string Below) Apart(string text, int start, int end)
    {
        string nl = LineEnding.Of(text);
        return (start > 0 && text[..start].TrimEnd('\r', '\n').Length > start - nl.Length * 2 ? nl : "",
            end + nl.Length < text.Length && text[end + nl.Length] is not ('\r' or '\n') ? nl : "");
    }

    // The item's text becomes a paragraph of its own, and what the item holds stays behind it. Nested markers move up a level
    // where they would otherwise take in the items that follow.
    private static AsciidocPlan Unwrap(RenderDocument doc, RenderBlock block, int start, Match item)
    {
        string text = doc.Text;
        int identity = BlockShape.Of(doc)[IndexOf(doc, block)].Containers[0].Identity;
        var shapes = BlockShape.Of(doc).Select(s => s.Containers.Length > 0 && s.Containers[0].Identity == identity
            ? s with { Containers = s.Containers.RemoveAt(0) } : s).ToArray();
        int end = Line(text, block.End).End;
        var apart = Apart(text, start, end);
        var nested = Descendants(text, Line(text, start).End, item.Groups["marker"].Value);
        string outdented = nested.AsEnumerable().Reverse().Aggregate(text, (changed, position) => changed.Remove(position, 1));
        return Unmarked(shapes, text, start, start + item.Length, end, apart)
            ?? Unmarked(shapes, outdented, start, start + item.Length, end, apart)
            ?? new(text, start + item.Length, Refusal: EditMessages.CantEdit);
    }

    // A heading's text becomes a paragraph, set apart only where it would otherwise join what is around it. A title is kept
    // where what follows it in the header would become text.
    private static AsciidocPlan Unheading(RenderDocument doc, RenderBlock heading, int start, int content)
    {
        var shapes = BlockShape.Of(doc).ToArray();
        int index = IndexOf(doc, heading);
        shapes[index] = shapes[index] with { Kind = BlockKind.Paragraph, HeadingLevel = 0 };
        int end = Line(doc.Text, content).End;
        // An empty heading leaves an empty line.
        if (doc.Text.AsSpan(content, end - content) is "{empty}") return new(doc.Text.Remove(start, end - start), start);
        return Unmarked(shapes, doc.Text, start, content, end, ("", ""))
            ?? Unmarked(shapes, doc.Text, start, content, end, Apart(doc.Text, start, end))
            ?? new(doc.Text, content, Refusal: EditMessages.CantEdit);
    }

    // Takes the marker in [start, content) from the line that ends at end, with {empty} before the text where the text alone
    // would read as something else. Null where the result does not read as expected.
    private static AsciidocPlan? Unmarked(IEnumerable<BlockShape> expected, string text, int start, int content, int end,
        (string Above, string Below) apart)
    {
        foreach (string protection in new[] { "", "{empty}" })
        {
            string changed = text[..start] + apart.Above + protection + text[content..end] + apart.Below + text[end..];
            int at = start + apart.Above.Length;
            if (Verified(expected, changed, at + protection.Length) is { } plan)
                return protection.Length == 0 ? plan : plan with { Insertions = [(at, protection, SourceOrigin.Generated)] };
        }
        return null;
    }

    // Where the markers of the items nested in an item start: the lines after its first one, deeper in the same list character.
    private static List<int> Descendants(string text, int next, string marker)
    {
        var positions = new List<int>();
        while (next < text.Length)
        {
            if (text[next] == '\r') next++;
            if (next < text.Length && text[next] == '\n') next++;
            var (start, end) = Line(text, next);
            if (start != next || end == start) break;
            var child = Item.Match(text[start..end]);
            if (!child.Success) break;
            string nested = child.Groups["marker"].Value;
            if (nested.Any(c => c != marker[0]) || nested.Length <= marker.Length) break;
            positions.Add(start + child.Groups["marker"].Index);
            next = end;
        }
        return positions;
    }

    private static bool Safe(RenderBlock block, int at) => !block.InlineSpans.Any(s =>
        block.Start + s.OuterStart < at && at < block.Start + s.OuterEnd);

    private static AsciidocPlan Replace(string text, int start, int length, string value, int caret) =>
        new(text.Remove(start, length).Insert(start, value), caret);

    /// <summary>Indents or outdents a list marker or listing line.</summary>
    public static AsciidocPlan? Indent(RenderDocument doc, int at, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (at < 0 || at > doc.Text.Length) return null;
        var block = Block(doc, at);
        if (block is null) return null;
        string text = doc.Text;
        var (start, end) = Line(text, at);
        if (block.Kind == BlockKind.Code)
        {
            if (text[start..end].Trim() is "----" or "....") return null;
            if (!backwards) return Checked(doc, at, BlockShape.Of(doc), text.Insert(start, "    "), at + 4);
            int count = 0;
            if (start < end && text[start] == '\t') count = 1;
            else while (count < 4 && start + count < end && text[start + count] == ' ') count++;
            return count == 0 ? null : Checked(doc, at, BlockShape.Of(doc), text.Remove(start, count), Math.Max(start, at - count));
        }
        var m = Item.Match(text[start..end]);
        if (!m.Success || block.Containers.Length == 0 || at < start + m.Length) return null;
        string marker = m.Groups["marker"].Value;
        if (marker.Any(c => c != marker[0]) || marker[0] is not ('*' or '.')) return null;
        int pos = start + m.Groups["marker"].Index;
        if (backwards && marker.Length <= 1) return null;
        if (!backwards)
        {
            if (start == 0) return null;
            int previousEnd = start;
            while (previousEnd > 0 && text[previousEnd - 1] is '\r' or '\n') previousEnd--;
            var (previousStart, _) = Line(text, previousEnd);
            var previous = Item.Match(text[previousStart..previousEnd]);
            if (!previous.Success || previous.Groups["marker"].Value != marker) return null;
        }
        // Keep descendant markers at the same relative depth.
        List<int> positions = [pos, .. Descendants(text, end, marker)];
        string changed = text;
        foreach (int position in positions.AsEnumerable().Reverse())
            changed = backwards ? changed.Remove(position, 1) : changed.Insert(position, marker[..1]);
        return Checked(doc, at, Indented(doc, IndexOf(doc, block), backwards), changed, at + (backwards ? -1 : 1));
    }

    // The item and what it holds move one level. Outdenting, the items that followed it at its old level become its own.
    private static IEnumerable<BlockShape> Indented(RenderDocument doc, int index, bool backwards)
    {
        var shapes = BlockShape.Of(doc).ToArray();
        int depth = shapes[index].Containers.Length - 1;
        ShapeContainer item = shapes[index].Containers[depth];
        int first = Array.FindIndex(shapes, s => s.Containers.Length > depth && s.Containers[depth].Identity == item.Identity);
        if (first < 0 || (backwards ? depth == 0 : first == 0 || shapes[first - 1].Containers.Length <= depth)) return shapes;
        ShapeContainer other = backwards ? shapes[index].Containers[depth - 1] : shapes[first - 1].Containers[depth];
        for (int i = first; i < shapes.Length; i++)
        {
            var chain = shapes[i].Containers;
            bool own = chain.Length > depth && chain[depth].Identity == item.Identity;
            if (own)
                chain = backwards ? chain.RemoveAt(depth - 1) : chain.Insert(depth, other);
            else if (backwards && chain.Length > depth && chain[depth - 1].Identity == other.Identity)
                chain = chain.SetItem(depth - 1, item);
            else
                break;
            shapes[i] = shapes[i] with { Containers = chain };
        }
        return shapes;
    }

    /// <summary>Joins adjacent prose at its boundary, or unwraps a list item or heading at its start.</summary>
    public static AsciidocPlan? Join(RenderDocument doc, int at, bool backwards)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (at < 0 || at > doc.Text.Length) return null;
        string text = doc.Text;
        // At the start of an item's or heading's text, the caret is at the start whichever side of its opening marks it is on.
        if (backwards && StartOfMarkedText(doc, at) is int marked)
        {
            at = marked;
            if (HeadingAt(doc, at) is { } heading) return Unheading(doc, heading.Block, heading.Line, heading.Content);
        }
        var block = Block(doc, at);
        if (block is null || block.Kind != BlockKind.Paragraph) return null;
        var shapes = BlockShape.Of(doc).ToList();
        // The line break in an item or quote goes, also inside a format.
        if (backwards && block.Containers.Length != 0 &&
            BlockSplit.LineBreakAt(doc, block, at, markdown: false) is { Hard: true } broken && at >= broken.To)
        {
            var removed = AsciidocEditing.Join(FormatSource.Of(AsciidocSyntax.Instance, text), broken.From, broken.To);
            shapes[IndexOf(doc, block)] = shapes[IndexOf(doc, block)] with
            {
                Text = BlockText.Split(block, broken.From).Before + BlockText.Split(block, broken.To).After,
            };
            return Verified(shapes, removed.Text, removed.Caret) is null
                ? new(text, at, Refusal: EditMessages.CantEdit) : removed;
        }
        if (!Safe(block, at)) return null;
        var (start, end) = Line(text, at);
        var item = Item.Match(text[start..end]);
        if (backwards && item.Success && block.Containers.Length > 0 && at == start + item.Length)
        {
            var outdent = Indent(doc, at, true);
            if (outdent is not null) return outdent;
            if (block.Containers.Length == 1) return Unwrap(doc, block, start, item);
            int depth = block.Containers.Length - 1;
            int identity = shapes[IndexOf(doc, block)].Containers[depth].Identity;
            var unwrapped = shapes.Select(s => s.Containers.Length > depth && s.Containers[depth].Identity == identity
                ? s with { Containers = s.Containers.RemoveAt(depth) } : s);
            return Checked(doc, at, unwrapped, text.Remove(start, item.Length), start);
        }
        if (block.Containers.Length != 0) return null;
        int a, b;
        if (backwards)
        {
            if (at != start || start == 0) return null;
            b = start; a = start;
            while (a > 0 && char.IsWhiteSpace(text[a - 1])) a--;
        }
        else
        {
            if (at != end || end == text.Length) return null;
            a = end; b = end;
            while (b < text.Length && char.IsWhiteSpace(text[b])) b++;
        }
        bool hardBreak = a > 1 && text[a - 1] == '+' && text[a - 2] == ' ';
        int lineBreaks = text[a..b].Count(c => c == '\n') +
            text[a..b].Count(c => c == '\r') - text[a..b].Split("\r\n").Length + 1;
        if (!hardBreak && lineBreaks < 2) return null;
        if (hardBreak) a -= 2;
        var left = doc.Blocks.FirstOrDefault(x => x.Kind == BlockKind.Paragraph && x.Containers.Length == 0 && x.Start <= a && a <= x.End);
        var right = doc.Blocks.FirstOrDefault(x => x.Kind == BlockKind.Paragraph && x.Containers.Length == 0 && x.Start <= b && b <= x.End);
        if (left is null || right is null || !Safe(left, a) || !Safe(right, b)) return null;
        int first = IndexOf(doc, left), second = IndexOf(doc, right);
        string joined = first == second
            ? BlockText.Split(left, a).Before.TrimEnd(' ', '\n') + " " + BlockText.Split(left, b).After.TrimStart(' ', '\n')
            : shapes[first].Text + " " + shapes[second].Text;
        shapes[first] = shapes[first] with { Text = joined };
        if (first != second) shapes.RemoveAt(second);
        return Checked(doc, at, shapes, text.Remove(a, b - a).Insert(a, " "), a + 1);
    }
}
