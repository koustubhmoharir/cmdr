using System.Collections.Immutable;
using System.Text;
using Mdedit.Core.Render;
using Mdedit.Core.Tables;

namespace Mdedit.Core.Editing;

/// <summary>An inline code of a document.</summary>
/// <param name="Start">The offset of its opening mark. An attribute list before an AsciiDoc code is not part of it.</param>
/// <param name="End">The offset after its closing mark.</param>
/// <param name="Text">The text it shows.</param>
public sealed record InlineCodeSpan(int Start, int End, string Text);

/// <summary>
/// The range of source that inline code is written over, with the text to write; or why it cannot be written.
/// </summary>
/// <param name="Start">The offset of the range.</param>
/// <param name="End">The offset after the range; <paramref name="Start"/> for an insertion.</param>
/// <param name="Text">The text the code would show.</param>
/// <param name="Refusal">The message when the code cannot be written, else null.</param>
public sealed record InlineCodeTarget(int Start, int End, string Text, string? Refusal = null);

/// <summary>
/// Writes inline code into a source text, for any <see cref="IDocumentSyntax"/>. The forms of the syntax are tried from the lightest; the
/// first one that is verified is written. A form is verified by parsing the new text: there must be exactly one code span at the place,
/// showing exactly the wanted text, and every other shown character must keep its source place, style and block.
/// </summary>
/// <remarks>
/// The documents given here must be parsed from their text by the syntax that is passed, without included files, since the edited text is
/// parsed that way.
/// </remarks>
public static class InlineCode
{
    /// <summary>The message of a text with a line break.</summary>
    public const string OneLine = "Inline code is one line";

    /// <summary>The message of a place in a code, HTML or raw block.</summary>
    public const string InBlock = "Inline code can't go in a code block or raw text";

    /// <summary>The message of a place in the address of a link or an image.</summary>
    public const string InAddress = "Inline code can't go in a link's address";

    /// <summary>The message of a selection inside inline code.</summary>
    public const string AlreadyCode = "This is already inline code";

    /// <summary>The message of a range that holds a part of an inline code.</summary>
    public const string CutsCode = "This cuts through other inline code";

    /// <summary>The message of a selection that holds a part of other markup.</summary>
    public const string CutsMarkup = "This cuts through other formatting";

    /// <summary>The message of a selection that covers a whole link or image together with its address.</summary>
    public const string DropsLink = "Inline code would drop a link";

    /// <summary>The message of a selection in more than one table cell.</summary>
    public const string OneCell = "Inline code is in one table cell";

    /// <summary>The message when no form reads back as the text without changing anything else.</summary>
    public const string CantWrite = "Can't write this as inline code here";

    /// <summary>
    /// The inline code that a caret is in, or null. In the source, the caret is between characters and is in a code when it is after its
    /// opening mark and before its end: in an attribute list before the mark, or directly before the mark, it is not. In the rendered view the caret is on a shown character, and is in a code when that character is one of it.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="offset">The caret's source offset.</param>
    /// <param name="inView">Whether the offset is a caret of the rendered view.</param>
    public static InlineCodeSpan? At(RenderDocument doc, int offset, bool inView)
    {
        ArgumentNullException.ThrowIfNull(doc);
        foreach (RenderBlock block in doc.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans.Where(span => span.Kind == InlineSpanKind.Code))
            {
                bool inside = inView
                    ? CodeCells(block, span).Any(cell => block.Start + cell.Offset == offset)
                    : block.Start + MarkStart(span) < offset && offset < block.Start + span.OuterEnd;
                if (inside)
                {
                    return new InlineCodeSpan(
                        block.Start + MarkStart(span),
                        block.Start + span.OuterEnd,
                        ShownText(doc, block, CodeCells(block, span)));
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Types text with a backtick at a caret inside inline code, where it is a character of the code: the code is written again with
    /// the marks that its new content needs, and the caret goes after the typed text. Null when the caret is not in code.
    /// </summary>
    /// <param name="syntax">The syntax of the document.</param>
    /// <param name="doc">The document.</param>
    /// <param name="caret">The caret's source offset.</param>
    /// <param name="typed">The typed text.</param>
    public static ViewEditResult.Replacement? TypeInside(IDocumentSyntax syntax, RenderDocument doc, int caret, string typed)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(typed);
        foreach (RenderBlock block in doc.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans.Where(span => span.Kind == InlineSpanKind.Code
                && block.Start + span.InnerStart <= caret && caret <= block.Start + span.InnerEnd))
            {
                Cell[] cells = CodeCells(block, span).ToArray();
                int at = ShownText(doc, block, cells.Where(cell => block.Start + cell.Offset < caret)).Length;
                string code = ShownText(doc, block, cells).Insert(at, typed);
                int start = block.Start + MarkStart(span);
                if (Replace(syntax, doc, start, block.Start + span.OuterEnd, code, alignTables: true) is not ViewEditResult.Replacement edit)
                {
                    return null;
                }

                RenderDocument after = syntax.Parse(string.Concat(doc.Text.AsSpan(0, edit.Start), edit.Text, doc.Text.AsSpan(edit.Start + edit.Length)));

                // Found by its end, which the edit tells: an aligned table column moves its start with the padding.
                var (changed, found) = after.Blocks
                    .SelectMany(b => b.InlineSpans.Where(s => s.Kind == InlineSpanKind.Code && b.Start + s.OuterEnd == edit.Caret).Select(s => (b, s)))
                    .FirstOrDefault();
                if (found is null)
                {
                    return null;
                }

                Cell[] written = CodeCells(changed, found).ToArray();
                int before = at + typed.Length, index = 0;
                for (; index < written.Length && before > 0; index++)
                {
                    before -= written[index].Text.Length;
                }

                // At the end, the caret goes to the end of the span, which the rendered view has a stop for.
                return edit with { Caret = changed.Start + (index < written.Length ? written[index].Offset : found.InnerEnd) };
            }
        }

        return null;
    }

    /// <summary>
    /// Inserts code at a caret of the rendered view: where typed text goes, but after a code that typed text would join. A pending
    /// insertion is written with it: a held space in front of the code, and a new block around it.
    /// </summary>
    /// <param name="syntax">The syntax of the document.</param>
    /// <param name="doc">The document.</param>
    /// <param name="caret">The caret's source offset.</param>
    /// <param name="code">The text the code is to show.</param>
    /// <param name="pending">The pending insertion the view holds, or null.</param>
    /// <returns>As <see cref="Replace"/> does.</returns>
    public static ViewEditResult ViewInsert(
        IDocumentSyntax syntax,
        RenderDocument doc,
        int caret,
        string code,
        ViewEditResult.Pending? pending = null)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length == 0 || code.Contains('\n') || code.Contains('\r'))
        {
            return Replace(syntax, doc, 0, 0, code);
        }

        pending = pending?.Offset == caret ? pending : null;
        if (doc.Blocks.Length > 0 && pending is null or { Placement: PendingPlacement.Inline })
        {
            InlineCodeTarget target = ViewInsertion(doc, caret);
            return target.Refusal is { } message
                ? new ViewEditResult.Refusal(message)
                : Replace(syntax, doc, target.Start, target.End, code, alignTables: true, pending?.SourceText ?? string.Empty);
        }

        // A new block, or the first one of an empty document, is made as typing makes it, with a letter that the code then replaces.
        ViewEditResult typed = ViewEdit.Insert(doc, caret, "x", pending ?? new ViewEditResult.Pending(caret, string.Empty));
        if (typed is not ViewEditResult.Replacement letter)
        {
            return typed is ViewEditResult.Refusal ? typed : new ViewEditResult.Refusal(CantWrite);
        }

        string text = string.Concat(doc.Text.AsSpan(0, letter.Start), letter.Text, doc.Text.AsSpan(letter.Start + letter.Length));
        ViewEditResult result = Replace(syntax, syntax.Parse(text), letter.Caret - 1, letter.Caret, code, alignTables: true);
        if (result is not ViewEditResult.Replacement replacement)
        {
            return result;
        }

        string final = string.Concat(text.AsSpan(0, replacement.Start), replacement.Text, text.AsSpan(replacement.Start + replacement.Length));
        (int at, int length, string changed) = TextChange.Of(doc.Text, final);
        return new ViewEditResult.Replacement(at, length, changed, replacement.Caret);
    }

    /// <summary>The place typed text goes to at a caret, moved past a code that it would join.</summary>
    private static InlineCodeTarget ViewInsertion(RenderDocument doc, int caret)
    {
        if (EditSite.Find(doc, caret) is not { } site)
        {
            return Refused(EditMessages.NoPlace);
        }

        RenderBlock block = doc.Blocks[site.BlockIndex];
        Run run = block.Runs[site.Run];
        if (site.Cell < run.Cells.Length && run.Cells[site.Cell].Style.Role == StyleRole.TaskBox)
        {
            return Refused(CantWrite);
        }

        int at = ViewEdit.InsertionAt(doc, site);
        foreach (InlineSpan span in block.InlineSpans.Where(span => span.Kind == InlineSpanKind.Code))
        {
            if (block.Start + span.InnerStart < at && at < block.Start + span.OuterEnd
                && CodeCells(block, span).All(cell => block.Start + cell.Offset < at))
            {
                at = block.Start + span.OuterEnd;
            }
        }

        return new InlineCodeTarget(at, at, string.Empty);
    }

    /// <summary>
    /// The range and the text of a selection of the rendered view: the shown characters, and the source they cover, widened to the whole of
    /// any markup that the selection covers all the text of.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="start">The selection's start.</param>
    /// <param name="end">The selection's end (exclusive).</param>
    public static InlineCodeTarget ViewSelection(RenderDocument doc, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var selected = new List<(RenderBlock Block, int Run, int Index)>();
        foreach (RenderBlock block in doc.Blocks)
        {
            for (int run = 0; run < block.Runs.Length; run++)
            {
                for (int index = 0; index < block.Runs[run].Cells.Length; index++)
                {
                    Cell cell = block.Runs[run].Cells[index];
                    if (cell.IsMapped && cell.Style.Role != StyleRole.TaskBox && block.Start + cell.Offset >= start && block.Start + cell.Offset < end)
                    {
                        selected.Add((block, run, index));
                    }
                }
            }
        }

        if (selected.Count == 0)
        {
            return Refused(EditMessages.NothingSelected);
        }

        RenderBlock first = selected[0].Block;
        if (selected.Any(cell => !ReferenceEquals(cell.Block, first)))
        {
            return Refused(OneLine);
        }

        if (first.Kind is BlockKind.Code or BlockKind.Html or BlockKind.Raw)
        {
            return Refused(InBlock);
        }

        if (selected.Any(cell => cell.Run != selected[0].Run))
        {
            return Refused(first.Kind == BlockKind.Table ? OneCell : OneLine);
        }

        Run line = first.Runs[selected[0].Run];
        Cell[] cells = selected.Select(cell => line.Cells[cell.Index]).ToArray();
        string text = ShownText(doc, first, cells);
        int low = EditSite.EscapeStart(doc, first, first.Start + cells[0].Offset);
        int high = first.Start + cells[^1].Offset + SourceLength.Of(doc, first, line, selected[^1].Index);
        var offsets = cells.Select(cell => first.Start + cell.Offset).ToHashSet();

        // Each widening can cut another span, so the spans are looked at again until none widens the range.
        for (bool widened = true; widened;)
        {
            widened = false;
            foreach (InlineSpan span in first.InlineSpans)
            {
                int outerStart = first.Start + span.OuterStart;
                int outerEnd = first.Start + span.OuterEnd;
                int innerStart = first.Start + span.InnerStart;
                int innerEnd = first.Start + span.InnerEnd;
                if (high <= outerStart || low >= outerEnd)
                {
                    continue;
                }

                bool within = low >= innerStart && high <= innerEnd;
                if (span.Kind == InlineSpanKind.Code && within)
                {
                    return Refused(AlreadyCode);
                }

                if (within)
                {
                    continue;
                }

                bool covered = low <= outerStart && high >= outerEnd;
                bool allSelected = Cells(first)
                    .Where(cell => cell.IsMapped && first.Start + cell.Offset >= innerStart && first.Start + cell.Offset < innerEnd)
                    .All(cell => offsets.Contains(first.Start + cell.Offset));
                if (!covered && !allSelected)
                {
                    return Refused(span.Kind == InlineSpanKind.Code ? CutsCode : CutsMarkup);
                }

                if (span.Kind is InlineSpanKind.Link or InlineSpanKind.Image)
                {
                    return Refused(DropsLink);
                }

                if (!covered)
                {
                    low = Math.Min(low, outerStart);
                    high = Math.Max(high, outerEnd);
                    widened = true;
                }
            }

            // A bare or angle-bracket address that is selected whole goes with its brackets.
            foreach (LinkInfo link in first.Links.Where(link => link.IsAutolink && low < link.End && high > link.Start))
            {
                bool allSelected = Cells(first).Where(cell => cell.IsMapped && cell.LinkId == link.Id)
                    .All(cell => offsets.Contains(first.Start + cell.Offset));
                if (allSelected && (low > link.Start || high < link.End))
                {
                    low = Math.Min(low, link.Start);
                    high = Math.Max(high, link.End);
                    widened = true;
                }
            }
        }

        return new InlineCodeTarget(low, high, text);
    }

    /// <summary>
    /// Writes a text as inline code over a range of the source.
    /// </summary>
    /// <param name="syntax">The syntax of the document.</param>
    /// <param name="doc">The document.</param>
    /// <param name="start">The offset of the replaced range.</param>
    /// <param name="end">The offset after it; <paramref name="start"/> to insert.</param>
    /// <param name="code">The text the code is to show.</param>
    /// <param name="alignTables">Whether a Markdown table stays aligned, as the rendered view's edits keep it.</param>
    /// <param name="held">Blanks written in front of the code: the view's held space.</param>
    /// <returns>
    /// A replacement with the caret after the code, or a refusal. An empty text is refused with an empty message: there is nothing to do.
    /// </returns>
    public static ViewEditResult Replace(
        IDocumentSyntax syntax,
        RenderDocument doc,
        int start,
        int end,
        string code,
        bool alignTables = false,
        string held = "")
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(held);
        if (code.Contains('\n') || code.Contains('\r'))
        {
            return new ViewEditResult.Refusal(OneLine);
        }

        if (code.Length == 0)
        {
            return new ViewEditResult.Refusal(string.Empty);
        }

        if (Obstacle(doc, start, end) is { } message)
        {
            return new ViewEditResult.Refusal(message);
        }

        bool inTable = doc.Blocks.Any(block => block.Kind == BlockKind.Table && block.Start <= start && end <= block.End);
        var places = new Dictionary<(string Open, string Close), bool>();
        bool first = true;
        foreach (InlineCodeForm form in syntax.InlineCodeForms(code, inTable, Paragraph(doc.Text, start, end)))
        {
            // The first form is the usual one and is tried at once. Each later one is parsed with the whole document only when it reads
            // as the text by itself and its marks can stand at the place.
            if (!first && !(Reads(syntax, form, code, inTable) && Stands(syntax, doc, start, end, held, form, places)))
            {
                continue;
            }

            first = false;
            if (Verified(syntax, doc, start, end, held, form.Text, code) is not var (text, after, edit))
            {
                continue;
            }

            int caret = start + edit.Length;
            if (alignTables && inTable)
            {
                if (Align(syntax, doc, after, edit) is not { } aligned)
                {
                    continue;
                }

                (text, caret) = aligned;
            }

            (int at, int length, string replacement) = TextChange.Of(doc.Text, text);
            return new ViewEditResult.Replacement(at, length, replacement, caret);
        }

        return new ViewEditResult.Refusal(CantWrite);
    }

    /// <summary>The new source with a form written over the range, when it shows the text as one code and everything else as before.</summary>
    private static (string Text, RenderDocument After, Edit Edit)? Verified(
        IDocumentSyntax syntax,
        RenderDocument doc,
        int start,
        int end,
        string held,
        string form,
        string code)
    {
        string written = held + form;
        string text = string.Concat(doc.Text.AsSpan(0, start), written, doc.Text.AsSpan(end));
        RenderDocument after = syntax.Parse(text);
        var edit = new Edit(start, end, written.Length, held.Length);
        return ShowsCode(after, edit, code) && KeepsTheRest(doc, after, edit) ? (text, after, edit) : null;
    }

    /// <summary>
    /// Whether the marks of a form can stand at the place: the form with a plain word as its content is verified. The marks join what
    /// is beside them or not whatever is between them, and a plain word joins nothing, so marks that fail with it fail with every
    /// content. One parse of the document answers for all forms with the same marks.
    /// </summary>
    private static bool Stands(
        IDocumentSyntax syntax,
        RenderDocument doc,
        int start,
        int end,
        string held,
        InlineCodeForm form,
        Dictionary<(string Open, string Close), bool> places)
    {
        const string word = "x";
        if (!places.TryGetValue((form.Open, form.Close), out bool stands))
        {
            stands = Verified(syntax, doc, start, end, held, form.Open + word + form.Close, word) is not null;
            places.Add((form.Open, form.Close), stands);
        }

        return stands;
    }

    /// <summary>
    /// Whether a form reads as the text in a line of its own. Such a line is parsed at once; a form that does not read there does not
    /// read in the document.
    /// </summary>
    private static bool Reads(IDocumentSyntax syntax, InlineCodeForm form, string code, bool inTable)
    {
        // A table reads "\|" as a pipe before anything else reads the cell.
        string alone = inTable ? form.Text.Replace(@"\|", "|", StringComparison.Ordinal) : form.Text;
        RenderDocument line = syntax.Parse($"x {alone} y");
        return line.Blocks is [var block] && block.InlineSpans.Where(span => span.Kind == InlineSpanKind.Code).ToList() is [var found]
            && ShownText(line, block, CodeCells(block, found)) == code;
    }

    /// <summary>The lines around a range up to the blank lines before and after it.</summary>
    private static string Paragraph(string text, int start, int end)
    {
        static bool Blank(string value, int from, int to) => value.AsSpan(from, to - from).IsWhiteSpace();

        int low = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        while (low > 0)
        {
            int previous = low == 1 ? 0 : text.LastIndexOf('\n', low - 2) + 1;
            if (Blank(text, previous, low))
            {
                break;
            }

            low = previous;
        }

        int newline = text.IndexOf('\n', end);
        int high = newline < 0 ? text.Length : newline;
        while (high < text.Length)
        {
            int next = text.IndexOf('\n', high + 1);
            int stop = next < 0 ? text.Length : next;
            if (Blank(text, high, stop))
            {
                break;
            }

            high = stop;
        }

        return text[low..high];
    }

    /// <summary>
    /// The caret stop of the rendered view just after a written code: the offset itself when a shown character is there, else the next shown
    /// character of the line, else the line's end.
    /// </summary>
    /// <param name="doc">The document after the edit.</param>
    /// <param name="after">The offset after the code.</param>
    public static int ViewStop(RenderDocument doc, int after)
    {
        ArgumentNullException.ThrowIfNull(doc);
        foreach (RenderBlock block in doc.Blocks.Where(block => block.Start <= after && after <= block.End))
        {
            foreach (Run run in block.Runs)
            {
                int last = -1;
                for (int index = 0; index < run.Cells.Length; index++)
                {
                    if (run.Cells[index].IsMapped && block.Start + run.Cells[index].Offset < after)
                    {
                        last = index;
                    }
                }

                // The run of the code is the one with a code cell just before the offset.
                if (last < 0 || !block.InlineSpans.Any(span => span.Kind == InlineSpanKind.Code && block.Start + span.OuterEnd == after
                    && block.Start + run.Cells[last].Offset >= block.Start + span.InnerStart))
                {
                    continue;
                }

                foreach (Cell cell in run.Cells)
                {
                    if (cell.IsMapped && block.Start + cell.Offset >= after)
                    {
                        return block.Start + cell.Offset;
                    }
                }

                return block.Start + run.Cells[last].Offset + SourceLength.Of(doc, block, run, last);
            }
        }

        return after;
    }

    // ----- Places -----

    private static InlineCodeTarget Refused(string message) => new(0, 0, string.Empty, message);

    private static IEnumerable<Cell> Cells(RenderBlock block) => block.Runs.SelectMany(run => run.Cells);

    /// <summary>The shown characters of a code span: a passthrough inside it hides its marks, so only its text is here.</summary>
    private static IEnumerable<Cell> CodeCells(RenderBlock block, InlineSpan span) =>
        Cells(block).Where(cell => cell.IsMapped && (cell.Style.Inline & InlineStyle.Code) != 0
            && cell.Offset >= span.InnerStart && cell.Offset < span.InnerEnd);

    /// <summary>
    /// The text that shown characters of the source stand for. A tab is shown as a blank: the text holds the tab where the source has
    /// one there, or a reference to it (<c>&amp;#09;</c>, with two digits, as Asciidoctor reads none with one).
    /// </summary>
    private static string ShownText(RenderDocument doc, RenderBlock block, IEnumerable<Cell> cells)
    {
        var text = new StringBuilder();
        foreach (Cell cell in cells)
        {
            bool tab = cell.Text == " " && cell.IsMapped && doc.Text.AsSpan(block.Start + cell.Offset) is ['\t', ..]
                or ['&', '#', '0', '9', ';', ..];
            text.Append(tab ? "\t" : cell.Text);
        }

        return text.ToString();
    }

    /// <summary>The offset of a code's opening mark, after its attribute list.</summary>
    private static int MarkStart(InlineSpan span) =>
        span.Opener.StartsWith('[') ? span.OuterStart + span.Opener.LastIndexOf(']') + 1 : span.OuterStart;

    /// <summary>Why code cannot be written over a range, or null. What these rules let through is judged by the verification.</summary>
    private static string? Obstacle(RenderDocument doc, int start, int end)
    {
        foreach (RenderBlock block in doc.Blocks.Where(block => block.Start <= end && start <= block.End))
        {
            if (block.Kind is BlockKind.Code or BlockKind.Html or BlockKind.Raw && block.Start <= start && end <= block.End)
            {
                return InBlock;
            }

            foreach (InlineSpan span in block.InlineSpans)
            {
                int outerStart = block.Start + span.OuterStart;
                int outerEnd = block.Start + span.OuterEnd;
                if (span.Kind is InlineSpanKind.Link or InlineSpanKind.Image)
                {
                    bool InMarkup(int at) => (outerStart < at && at < block.Start + span.InnerStart)
                        || (block.Start + span.InnerEnd < at && at < outerEnd);
                    bool whole = start <= outerStart && end >= outerEnd;
                    if (!whole && (InMarkup(start) || InMarkup(end)))
                    {
                        return InAddress;
                    }
                }
                else if (span.Kind == InlineSpanKind.Code)
                {
                    // An insertion in the attribute list before the mark is left to the verification.
                    bool apart = end <= outerStart || start >= outerEnd || (start == end && start <= block.Start + MarkStart(span));
                    bool covered = (start <= outerStart || start == block.Start + MarkStart(span)) && end >= outerEnd;
                    if (!apart && !covered)
                    {
                        return start >= block.Start + span.InnerStart && end <= block.Start + span.InnerEnd ? AlreadyCode : CutsCode;
                    }
                }
            }

            foreach (LinkInfo link in block.Links.Where(link => link.IsAutolink))
            {
                bool whole = start <= link.Start && end >= link.End;
                if (!whole && ((link.Start < start && start < link.End) || (link.Start < end && end < link.End)))
                {
                    return InAddress;
                }
            }
        }

        return null;
    }

    // ----- Verification -----

    /// <summary>The range <c>[Start, End)</c> replaced by <c>Length</c> characters, the first <c>Held</c> of which are blanks.</summary>
    private readonly record struct Edit(int Start, int End, int Length, int Held)
    {
        /// <summary>Whether a source offset of the text after the edit is in the written part.</summary>
        public bool Writes(int offset) => offset >= Start && offset < Start + Length;
    }

    /// <summary>Whether the written part is exactly one code span that shows the wanted text.</summary>
    private static bool ShowsCode(RenderDocument after, Edit edit, string code)
    {
        int from = edit.Start + edit.Held;
        int to = edit.Start + edit.Length;
        var spans = new List<(RenderBlock Block, InlineSpan Span)>();
        foreach (RenderBlock block in after.Blocks)
        {
            foreach (InlineSpan span in block.InlineSpans)
            {
                // An attribute list before the mark stays where it was, in front of the written part.
                int outerStart = block.Start + (span.Kind == InlineSpanKind.Code ? MarkStart(span) : span.OuterStart);
                int outerEnd = block.Start + span.OuterEnd;
                bool apart = outerEnd <= from || outerStart >= to;
                bool around = block.Start + span.InnerStart <= edit.Start && block.Start + span.InnerEnd >= to;
                if (apart || around)
                {
                    continue;
                }

                if (outerStart < from || outerEnd > to || span.Kind is not (InlineSpanKind.Code or InlineSpanKind.Other))
                {
                    return false;
                }

                if (span.Kind == InlineSpanKind.Code)
                {
                    spans.Add((block, span));
                }
            }
        }

        if (spans.Count != 1)
        {
            return false;
        }

        (RenderBlock owner, InlineSpan found) = spans[0];
        var shown = after.Blocks
            .SelectMany(block => Cells(block).Where(cell => cell.IsMapped && edit.Writes(block.Start + cell.Offset)).Select(cell => (Block: block, Cell: cell)))
            .ToList();
        var held = shown.Where(entry => entry.Block.Start + entry.Cell.Offset < from).ToList();
        var written = shown.Where(entry => entry.Block.Start + entry.Cell.Offset >= from).ToList();

        // A link that begins in the written part is one that the code's text made.
        return held.All(entry => string.IsNullOrWhiteSpace(entry.Cell.Text) && (entry.Cell.Style.Inline & InlineStyle.Code) == 0)
            && written.All(entry => ReferenceEquals(entry.Block, owner)
                && (entry.Cell.Style.Inline & InlineStyle.Code) != 0
                && entry.Cell.Style == written[0].Cell.Style
                && (entry.Cell.LinkId < 0 || owner.Links[entry.Cell.LinkId].Start < edit.Start))
            && string.Concat(written.Select(entry => ShownText(after, entry.Block, [entry.Cell]))) == code
            && ShownText(after, owner, CodeCells(owner, found)) == code;
    }

    /// <summary>One block as the verification compares it.</summary>
    private sealed record Shown(string Block, ImmutableArray<string> Cells);

    /// <summary>
    /// The blocks of a document as they are compared: what each is, and its shown characters with their styles, links and source offsets.
    /// </summary>
    /// <param name="doc">The document.</param>
    /// <param name="hole">Whether a source offset is in the replaced or written part, whose characters are left out.</param>
    /// <param name="offset">The offset that a source offset is compared as.</param>
    private static List<Shown> Show(RenderDocument doc, Func<int, bool> hole, Func<int, int> offset)
    {
        var shown = new List<Shown>(doc.Blocks.Length);
        foreach (RenderBlock block in doc.Blocks)
        {
            string containers = string.Join(';', block.Containers.Select(c => $"{c.Kind},{c.Alert},{c.BulletDepth},{c.Marker},{c.IsFirstLeaf}"));
            string table = block.Table is { } model ? $"{string.Join(',', model.Alignments)}/{model.Rows.Length}" : string.Empty;
            var cells = ImmutableArray.CreateBuilder<string>();
            foreach (Run run in block.Runs)
            {
                cells.Add("\n");
                foreach (Cell cell in run.Cells)
                {
                    int at = cell.IsMapped ? block.Start + cell.Offset : -1;
                    if (cell.IsMapped && hole(at))
                    {
                        continue;
                    }

                    string url = cell.LinkId >= 0 ? block.Links[cell.LinkId].Url : string.Empty;
                    cells.Add($"{cell.Text}\0{cell.Style.Role}\0{cell.Style.Inline}\0{url}\0{(at < 0 ? -1 : offset(at))}");
                }
            }

            shown.Add(new Shown($"{block.Kind},{block.HeadingLevel},{block.Language},{table},{containers}", cells.ToImmutable()));
        }

        return shown;
    }

    private static bool Same(IReadOnlyList<Shown> first, IReadOnlyList<Shown> second) =>
        first.Count == second.Count
        && first.Zip(second).All(pair => pair.First.Block == pair.Second.Block && pair.First.Cells.SequenceEqual(pair.Second.Cells));

    /// <summary>
    /// Whether everything outside the written part shows as before. Two things are tolerated. An insertion in no block, on a blank line,
    /// may make a paragraph of its own. And an insertion on an empty line may continue the block above: every block keeps its kind,
    /// containers and characters, and the only difference is that the line break before the insertion now shows in the block of the
    /// code, as one blank at its offset or as the start of one more line. An empty line is one with nothing but blanks and <c>&gt;</c>
    /// before the insertion and nothing but blanks after it. The break after the line is not tolerated, so the block below is never
    /// joined.
    /// </summary>
    private static bool KeepsTheRest(RenderDocument before, RenderDocument after, Edit edit)
    {
        int shift = edit.Length - (edit.End - edit.Start);

        // Blanks that touch the replaced part are not compared: a blank at the end of a line shows once something is written after it.
        int low = edit.Start;
        while (low > 0 && before.Text[low - 1] is ' ' or '\t')
        {
            low--;
        }

        int high = edit.End;
        while (high < before.Text.Length && before.Text[high] is ' ' or '\t')
        {
            high++;
        }

        List<Shown> old = Show(before, at => at >= low && at < high, at => at);
        List<Shown> now = Show(after, at => at >= low && at < high + shift, at => at < edit.Start ? at : at - shift);
        if (!KeepsAttributes(before, after, edit))
        {
            return false;
        }

        if (Same(old, now) || Continues(before, after, edit, old, now))
        {
            return true;
        }

        if (before.Blocks.Any(block => block.Start <= edit.Start && edit.Start <= block.End) || now.Count != old.Count + 1)
        {
            return false;
        }

        int added = after.Blocks
            .Select((block, index) => (block, index))
            .Where(entry => entry.block.Kind == BlockKind.Paragraph && edit.Writes(entry.block.Start)
                && now[entry.index].Cells.All(cell => cell == "\n"))
            .Select(entry => entry.index)
            .DefaultIfEmpty(-1)
            .First();
        if (added < 0)
        {
            return false;
        }

        now.RemoveAt(added);
        return Same(old, now);
    }

    /// <summary>
    /// Whether every marked text outside the replaced range that has an attribute list still has it. An id or a role does not always
    /// show, and marks written between a list and its text would take it over.
    /// </summary>
    private static bool KeepsAttributes(RenderDocument before, RenderDocument after, Edit edit)
    {
        int shift = edit.Length - (edit.End - edit.Start);
        static IEnumerable<(InlineSpan Span, int End)> Attributed(RenderDocument doc) => doc.Blocks.SelectMany(block => block.InlineSpans
            .Where(span => span.Opener.StartsWith('['))
            .Select(span => (span, block.Start + span.OuterEnd)));

        var now = Attributed(after).Select(entry => (entry.Span.Kind, entry.Span.Opener, entry.End)).ToHashSet();
        return Attributed(before)
            .Select(entry => (entry.Span, entry.End, Start: entry.End - (entry.Span.OuterEnd - entry.Span.OuterStart)))
            .Where(entry => !(entry.Start >= edit.Start && entry.End <= edit.End))
            .All(entry => now.Contains((entry.Span.Kind, entry.Span.Opener, entry.End <= edit.Start ? entry.End : entry.End + shift)));
    }

    /// <summary>Whether an insertion on an empty line only continues the block above (see <see cref="KeepsTheRest"/>).</summary>
    private static bool Continues(RenderDocument before, RenderDocument after, Edit edit, List<Shown> old, List<Shown> now)
    {
        string source = before.Text;
        if (edit.Start != edit.End || edit.Start == 0 || old.Count != now.Count)
        {
            return false;
        }

        int lineStart = source.LastIndexOf('\n', edit.Start - 1) + 1;
        int newline = source.IndexOf('\n', edit.Start);
        int lineEnd = newline < 0 ? source.Length : newline;
        if (lineStart == 0 || source.AsSpan(lineStart, edit.Start - lineStart).ContainsAnyExcept(' ', '\t', '>')
            || !source.AsSpan(edit.Start, lineEnd - edit.Start).IsWhiteSpace() && lineEnd > edit.Start)
        {
            return false;
        }

        int brk = lineStart >= 2 && source[lineStart - 2] == '\r' ? lineStart - 2 : lineStart - 1;
        string blankAtBreak = $"\0{brk}";
        bool tolerated = false;
        for (int index = 0; index < old.Count; index++)
        {
            if (old[index].Block != now[index].Block)
            {
                return false;
            }

            ImmutableArray<string> was = old[index].Cells;
            ImmutableArray<string> cells = now[index].Cells;
            if (was.SequenceEqual(cells))
            {
                continue;
            }

            RenderBlock block = after.Blocks[index];
            int extra = Enumerable.Range(0, cells.Length).FirstOrDefault(i => i >= was.Length || was[i] != cells[i]);
            bool visible = cells[extra] == "\n" || (cells[extra].StartsWith(" \0", StringComparison.Ordinal) && cells[extra].EndsWith(blankAtBreak, StringComparison.Ordinal));
            if (tolerated || !visible || block.Start > edit.Start || block.End < edit.Start || !was.SequenceEqual(cells.RemoveAt(extra)))
            {
                return false;
            }

            tolerated = true;
        }

        return tolerated;
    }

    /// <summary>
    /// Writes a verified edit of a table cell through the table writer, which keeps an aligned table aligned. Returns the new source and
    /// the offset after the code, or null when the table writer refuses or the result shows something else than the verified edit.
    /// </summary>
    private static (string Text, int Caret)? Align(IDocumentSyntax syntax, RenderDocument doc, RenderDocument after, Edit edit)
    {
        for (int index = 0; index < doc.Blocks.Length; index++)
        {
            RenderBlock block = doc.Blocks[index];
            if (block.Kind != BlockKind.Table || edit.Start < block.Start || edit.End > block.End)
            {
                continue;
            }

            RenderBlock changed = after.Blocks[index];
            int run = Enumerable.Range(0, changed.Runs.Length)
                .First(r => changed.Runs[r].Cells.Any(cell => cell.IsMapped && edit.Writes(changed.Start + cell.Offset)));
            int columns = block.Table!.Alignments.Length;
            int row = run / columns;
            int column = run % columns;
            TableSource source = TableSource.Parse(doc.Text, block);
            if (column >= source.Row(row).Contents.Length)
            {
                return null;
            }

            SourceRange old = source.Row(row).Contents[column];
            int low = Math.Min(old.Start, edit.Start);
            int high = Math.Max(old.End, edit.End) + edit.Length - (edit.End - edit.Start);
            string content = after.Text[low..high];
            int lead = content.Length - content.TrimStart(' ', '\t').Length;
            TableEditResult result = TableEdit.SetCellSource(doc.Text, block, row, column, content.Trim(' ', '\t'));
            if (result.IsRefused)
            {
                return null;
            }

            string text = string.Concat(doc.Text.AsSpan(0, result.Start), result.Text, doc.Text.AsSpan(result.Start + result.Length));
            RenderDocument parsed = syntax.Parse(text);
            if (parsed.Blocks.Length != after.Blocks.Length || parsed.Blocks[index].Kind != BlockKind.Table
                || !Same(Show(after, _ => false, _ => 0), Show(parsed, _ => false, _ => 0)))
            {
                return null;
            }

            SourceRange written = TableSource.Parse(text, parsed.Blocks[index]).Row(row).Contents[column];
            return (text, written.Start + edit.Start - low + edit.Length - lead);
        }

        return null;
    }
}
