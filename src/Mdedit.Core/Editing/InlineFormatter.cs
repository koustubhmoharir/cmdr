using System.Collections.Immutable;
using System.Text;
using Mdedit.Core.Render;
using Mdedit.Core.Tables;

namespace Mdedit.Core.Editing;

/// <summary>A text whose formatting is changed, and how it is read.</summary>
/// <param name="Text">The text.</param>
/// <param name="Document">What it reads as. Its source may have more around the text.</param>
/// <param name="Read">Reads another text the same way.</param>
public sealed record FormatSource(string Text, RenderDocument Document, Func<string, FormatSource> Read)
{
    /// <summary>The offset in <see cref="Text"/> for an offset in the document's source. It never decreases.</summary>
    public Func<int, int> At { get; init; } = static offset => offset;

    /// <summary>The offset in the document's source where the text starts. What is before it is not formatted.</summary>
    public int From { get; init; }

    /// <summary>A whole document.</summary>
    public static FormatSource Of(IDocumentSyntax syntax, string text) =>
        new(text, syntax.Parse(text), changed => Of(syntax, changed));
}

/// <summary>A changed text, or why there is none.</summary>
/// <param name="Text">The new text; the old one when nothing was to be changed or <paramref name="Refusal"/> is not null.</param>
/// <param name="Start">Where the formatted characters start in it.</param>
/// <param name="End">Where they end, before the closing mark.</param>
/// <param name="Caret">Where the caret goes when nothing was selected.</param>
/// <param name="Refusal">The message when the format cannot be written, else null.</param>
public sealed record FormatResult(string Text, int Start, int End, int Caret, string? Refusal = null)
{
    /// <summary>The new text as it was read, when it was.</summary>
    internal FormatSource? After { get; init; }

    /// <summary>The replacement that turns the old text into the new one.</summary>
    /// <param name="old">The old text.</param>
    public ViewEditResult.Replacement ChangeOf(string old)
    {
        (int start, int length, string replacement) = TextChange.Of(old, Text);
        return new ViewEditResult.Replacement(start, length, replacement, Caret);
    }
}

/// <summary>
/// Formats a part of a text, or takes a format off it, in any <see cref="IDocumentSyntax"/>. The marks of the format that touch the
/// part are taken away and written again around the characters that are to have it, inside other markup where the part cuts that.
/// The result is read again: every shown character must be as before but for the format, and exactly the wanted ones must have it.
/// Where the usual marks do not do that, others are tried.
/// </summary>
public static class InlineFormatter
{
    /// <summary>The message where there is no text to format.</summary>
    public const string NothingToFormat = "Select text, or put the cursor in a word";

    /// <summary>The message for text in a code, HTML or raw block.</summary>
    public const string InBlock = "Text in a code block or raw text can't be formatted";

    /// <summary>The message when no marks give exactly the wanted format.</summary>
    public const string CantFormat = "The markup can't format exactly this text; try whole words";

    /// <summary>The message when the format does not exist in the syntax.</summary>
    public const string NoSuchFormat = "This format is not available here";

    /// <summary>Whether all the text between two offsets has a value of a format. Null when there is no text that can have it.</summary>
    public static bool? Has(FormatSource source, int start, int end, InlineFormat format, string value = InlineFormat.On)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(format);

        var model = new Model(source, format);
        var selected = model.Touching(start, end).SelectMany(block => block.Selected(start, end).Select(index => block.Cells[index]))
            .Where(cell => !cell.Blank).ToList();
        return selected.Count == 0 ? null : selected.All(cell => cell.Value == value);
    }

    /// <summary>Formats the text between two offsets, or takes the format off it when all of it has it.</summary>
    /// <param name="syntax">The syntax of the text.</param>
    /// <param name="source">The text.</param>
    /// <param name="start">The start of the part.</param>
    /// <param name="end">The offset after it.</param>
    /// <param name="format">Bold or italic.</param>
    /// <param name="alignTables">Whether an aligned Markdown table stays aligned.</param>
    public static FormatResult Toggle(IDocumentSyntax syntax, FormatSource source, int start, int end, InlineFormat format, bool alignTables = false) =>
        Set(syntax, source, start, end, format, Has(source, start, end, format) == true ? null : InlineFormat.On, alignTables);

    /// <summary>
    /// Formats the word at a caret, or takes the format off it. In the source (<paramref name="canType"/>) the marks are written around
    /// the caret where there is no word, an empty pair of them is removed again, and a caret at the end of formatted text goes behind it.
    /// </summary>
    /// <param name="syntax">The syntax of the text.</param>
    /// <param name="source">The text.</param>
    /// <param name="caret">The offset of the caret.</param>
    /// <param name="format">Bold or italic.</param>
    /// <param name="canType">Whether the caret is in the source, where marks without content can stand.</param>
    /// <param name="alignTables">Whether an aligned Markdown table stays aligned.</param>
    public static FormatResult ToggleAt(
        IDocumentSyntax syntax,
        FormatSource source,
        int caret,
        InlineFormat format,
        bool canType,
        bool alignTables = false)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(format);

        string text = source.Text;
        if (canType && syntax.FormatMarks(format.Kind) is [var mark, ..])
        {
            if (IsAround(text, caret, mark))
            {
                int open = caret - mark.Open.Length;
                return new FormatResult(text.Remove(open, mark.Open.Length + mark.Close.Length), open, open, open);
            }

            var model = new Model(source, format);
            Span? ended = model.Touching(caret, caret).SelectMany(block => block.Spans)
                .FirstOrDefault(span => span.Value is not null && caret == span.OuterEnd - span.Marks && caret > span.OuterStart);
            if (ended is not null)
            {
                return new FormatResult(text, ended.OuterEnd, ended.OuterEnd, ended.OuterEnd);
            }

            if (Word(source, caret, inView: false) is null)
            {
                if (source.Document.Blocks.Any(block => IsVerbatim(block) && block.Start >= source.From
                    && source.At(block.Start) <= caret && caret <= source.At(block.End)))
                {
                    return Refused(text, InBlock);
                }

                int inside = caret + mark.Open.Length;
                return new FormatResult(text.Insert(caret, mark.Open + mark.Close), inside, inside, inside);
            }
        }

        return Word(source, caret, inView: !canType) is { } word
            ? AtCaret(source, caret, word, Toggle(syntax, source, word.Start, word.End, format, alignTables))
            : Refused(text, NothingToFormat);
    }

    /// <summary>As <see cref="Set"/>, for the word at a caret.</summary>
    public static FormatResult SetAt(IDocumentSyntax syntax, FormatSource source, int caret, InlineFormat format, string? value)
    {
        ArgumentNullException.ThrowIfNull(source);

        return Word(source, caret, inView: false) is { } word
            ? AtCaret(source, caret, word, Set(syntax, source, word.Start, word.End, format, value))
            : Refused(source.Text, NothingToFormat);
    }

    /// <summary>Gives the text between two offsets a value of a format, or with null takes the format off it.</summary>
    /// <param name="syntax">The syntax of the text.</param>
    /// <param name="source">The text.</param>
    /// <param name="start">The start of the part.</param>
    /// <param name="end">The offset after it.</param>
    /// <param name="format">The format.</param>
    /// <param name="value">The value, or null for none.</param>
    /// <param name="alignTables">Whether an aligned Markdown table stays aligned.</param>
    public static FormatResult Set(
        IDocumentSyntax syntax,
        FormatSource source,
        int start,
        int end,
        InlineFormat format,
        string? value,
        bool alignTables = false)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(format);

        ImmutableArray<InlineMark> marks = syntax.FormatMarks(format.Kind);
        if (marks.IsEmpty)
        {
            return Refused(source.Text, NoSuchFormat);
        }

        var model = new Model(source, format);
        var changes = new List<Change>();
        (Block Block, int Cell)? first = null;
        (Block Block, int Cell)? last = null;
        foreach (Block block in model.Touching(start, end))
        {
            SortedSet<int> selected = block.Selected(start, end);
            if (selected.All(index => block.Cells[index].Blank))
            {
                continue;
            }

            first ??= (block, selected.Min);
            last = (block, selected.Max);
            if (selected.Any(index => !block.Cells[index].Blank && block.Cells[index].Value != value))
            {
                changes.Add(new Change(block, selected, value));
            }
        }

        if (first is not { } from || last is not { } to)
        {
            bool verbatim = source.Document.Blocks.Any(block => IsVerbatim(block) && block.Start >= source.From
                && source.At(block.Start) < end && source.At(block.End) > start);
            return Refused(source.Text, verbatim ? InBlock : NothingToFormat);
        }

        string text = source.Text;
        Model after = model;
        if (changes.Count > 0)
        {
            if (Write(source, format, marks, model, changes) is not var (written, read))
            {
                return Refused(source.Text, CantFormat);
            }

            (text, after) = (written, read);
            if (alignTables && Align(source, format, model, changes, read) is var (aligned, realigned))
            {
                (text, after) = (aligned, realigned);
            }
        }

        // The shown characters are the same ones, so the formatted ones are found by their places among them.
        int low = after.Blocks[from.Block.Index].Cells[from.Cell].Start;
        int high = after.Blocks[to.Block.Index].Cells[to.Cell].End;
        return new FormatResult(text, low, high, high) { After = after.Source };
    }

    private static FormatResult Refused(string text, string message) => new(text, 0, 0, 0, message);

    private static bool IsVerbatim(RenderBlock block) => block.Kind is BlockKind.Code or BlockKind.Html or BlockKind.Raw;

    // The caret keeps its place in a word: as far from its start, or at its end.
    private static FormatResult AtCaret(FormatSource source, int caret, (int Start, int End) word, FormatResult result)
    {
        if (result.Refusal is not null || caret >= word.End)
        {
            return result;
        }

        // Markup inside the word can move what is behind it, so the distance is counted in shown characters.
        int Shown(FormatSource read, int at, int low) =>
            new Model(read, InlineFormat.Bold).Touching(low, at).SelectMany(block => block.Cells).Count(cell => cell.Start >= low && cell.Start < at);

        int before = Shown(source, caret, word.Start);
        FormatSource changed = result.After ?? source.Read(result.Text);
        int place = new Model(changed, InlineFormat.Bold).Touching(result.Start, result.End).SelectMany(block => block.Cells)
            .Where(cell => cell.Start >= result.Start).Skip(before).Select(cell => cell.Start).FirstOrDefault(result.End);
        return result with { Caret = place };
    }

    /// <summary>Whether a caret is between an opening and a closing mark with nothing in them, which are not a part of longer marks.</summary>
    private static bool IsAround(string text, int caret, InlineMark mark)
    {
        int open = caret - mark.Open.Length;
        int close = caret + mark.Close.Length;
        return open >= 0 && close <= text.Length
            && text.AsSpan(open, mark.Open.Length).SequenceEqual(mark.Open)
            && text.AsSpan(caret, mark.Close.Length).SequenceEqual(mark.Close)
            && Run(text, caret, -1, mark.Open[0]) is var before && (before == mark.Open.Length || before == 3)
            && Run(text, caret, 1, mark.Close[0]) == before;
    }

    private static int Run(string text, int caret, int step, char mark)
    {
        int count = 0;
        for (int index = step < 0 ? caret - 1 : caret; index >= 0 && index < text.Length && text[index] == mark; index += step)
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// The letters and digits that a caret is in or beside, or null. In the rendered view a caret after a word can stand behind the word's closing
    /// marks, which are not shown.
    /// </summary>
    private static (int Start, int End)? Word(FormatSource source, int caret, bool inView)
    {
        foreach (Block block in new Model(source, InlineFormat.Bold).Touching(caret, caret))
        {
            ImmutableArray<Cell> cells = block.Cells;
            int at = -1;
            for (int index = 0; index < cells.Length; index++)
            {
                // The character behind the caret is taken before the one in front of it.
                if (cells[index].IsWord && cells[index].Start <= caret && caret <= cells[index].End)
                {
                    at = index;
                }
            }

            if (at < 0 && inView && source.At(block.Source.Start) <= caret && caret <= source.At(block.Source.End))
            {
                int before = cells.Count(cell => cell.Start < caret) - 1;
                at = before >= 0 && cells[before].IsWord ? before : -1;
            }

            if (at < 0)
            {
                continue;
            }

            int first = at;
            int last = at;
            while (first > 0 && cells[first - 1].IsWord && cells[first - 1].Run == cells[at].Run)
            {
                first--;
            }

            while (last + 1 < cells.Length && cells[last + 1].IsWord && cells[last + 1].Run == cells[at].Run)
            {
                last++;
            }

            return (cells[first].Start, cells[last].End);
        }

        return null;
    }

    // ----- Writing -----

    /// <summary>A block that changes: the cells whose value is set.</summary>
    private sealed record Change(Block Block, SortedSet<int> Selected, string? Value);

    /// <summary>Text that replaces a range. Of those at one offset a closing mark is written first, then an opening one.</summary>
    private readonly record struct Edit(int Start, int Length, string Text, int Order);

    /// <summary>The other markup that marks are written inside of.</summary>
    private enum Inside
    {
        /// <summary>Only what the part cuts.</summary>
        Cut,

        /// <summary>Also what is at the ends.</summary>
        Ends,

        /// <summary>All of it.</summary>
        All,
    }

    /// <summary>The most blocks that are written one after the other, each of which reads the text again.</summary>
    private const int MaxAlone = 20;

    private static (string Text, Model After)? Write(
        FormatSource source,
        InlineFormat format,
        ImmutableArray<InlineMark> marks,
        Model model,
        List<Change> changes)
    {
        var wanted = changes.ToDictionary(change => change.Block.Index, change => Wanted(change));

        // Each block starts with the usual marks, which fit nearly always, and those that do not come out right get the next ones. The
        // blocks do not depend on each other, so a round reads the text once for all of them.
        int forms = 3 * marks.Length;
        int[] form = new int[changes.Count];
        while (form.All(tried => tried < forms))
        {
            string text = Apply(source.Text, changes.SelectMany((change, index) =>
                Edits(source.Text, format, marks, change.Block, wanted[change.Block.Index], form[index] / 3, (Inside)(form[index] % 3))));
            var after = new Model(source.Read(text), format);
            if (Wrong(model, after, wanted) is not { } wrong)
            {
                break;
            }

            if (wrong.Count == 0)
            {
                return (text, after);
            }

            if (wrong.Any(index => !wanted.ContainsKey(index)))
            {
                break;
            }

            for (int index = 0; index < form.Length; index++)
            {
                form[index] += wrong.Contains(changes[index].Block.Index) ? 1 : 0;
            }
        }

        if (form.Any(tried => tried >= forms) || changes.Count > MaxAlone)
        {
            return null;
        }

        // Marks in one block changed what another one is: block by block, each with the first marks that work.
        var kept = new List<Edit>();
        var done = new Dictionary<int, string?[]>();
        (string, Model)? result = null;
        foreach (Change change in changes)
        {
            int index = change.Block.Index;
            done[index] = wanted[index];
            result = null;
            for (int next = 0; next < forms && result is null; next++)
            {
                List<Edit> edits = Edits(source.Text, format, marks, change.Block, wanted[index], next / 3, (Inside)(next % 3));
                result = Check(source, format, model, done, kept.Concat(edits));
                if (result is not null)
                {
                    kept.AddRange(edits);
                }
            }

            if (result is null)
            {
                return null;
            }
        }

        return result;
    }

    /// <summary>The value that each cell of a block is to have.</summary>
    private static string?[] Wanted(Change change) =>
        [.. change.Block.Cells.Select((cell, index) => change.Selected.Contains(index) ? change.Value : cell.Value)];

    private static (string, Model)? Check(
        FormatSource source,
        InlineFormat format,
        Model before,
        Dictionary<int, string?[]> wanted,
        IEnumerable<Edit> edits)
    {
        string changed = Apply(source.Text, edits);
        var after = new Model(source.Read(changed), format);
        return Shows(before, after, wanted) ? (changed, after) : null;
    }

    private static string Apply(string source, IEnumerable<Edit> edits)
    {
        var text = new StringBuilder(source.Length + 16);
        int copied = 0;
        foreach (Edit edit in edits.OrderBy(edit => edit.Start).ThenBy(edit => edit.Order))
        {
            text.Append(source, copied, edit.Start - copied).Append(edit.Text);
            copied = edit.Start + edit.Length;
        }

        return text.Append(source, copied, source.Length - copied).ToString();
    }

    /// <summary>Whether a text shows the same as before, with the wanted values.</summary>
    private static bool Shows(Model before, Model after, Dictionary<int, string?[]> wanted) => Wrong(before, after, wanted) is { Count: 0 };

    /// <summary>The blocks that do not show the same as before with the wanted values. Null when the blocks are not the same ones.</summary>
    private static HashSet<int>? Wrong(Model before, Model after, Dictionary<int, string?[]> wanted)
    {
        if (before.Blocks.Length != after.Blocks.Length || !before.Shape.SequenceEqual(after.Shape))
        {
            return null;
        }

        var wrong = new HashSet<int>();
        for (int index = 0; index < before.Blocks.Length; index++)
        {
            // Nearly all blocks of a large document are as they were.
            string?[]? values = wanted.GetValueOrDefault(index);
            if (!(values is null && IsSame(before.Blocks[index].Source, after.Blocks[index].Source))
                && !HasValues(before.Blocks[index].Cells, after.Blocks[index].Cells, values))
            {
                wrong.Add(index);
            }
        }

        return wrong;
    }

    private static bool HasValues(ImmutableArray<Cell> old, ImmutableArray<Cell> now, string?[]? values)
    {
        if (old.Length != now.Length)
        {
            return false;
        }

        for (int cell = 0; cell < old.Length; cell++)
        {
            if (old[cell].Look != now[cell].Look || old[cell].Run != now[cell].Run
                || (!old[cell].Blank && now[cell].Value != (values is null ? old[cell].Value : values[cell])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSame(RenderBlock a, RenderBlock b) =>
        a.End - a.Start == b.End - b.Start && a.ContentKey == b.ContentKey && a.Runs.Length == b.Runs.Length
        && a.Runs.Zip(b.Runs).All(pair => pair.First.Cells.AsSpan().SequenceEqual(pair.Second.Cells.AsSpan()))
        && a.InlineSpans.AsSpan().SequenceEqual(b.InlineSpans.AsSpan())
        && a.Links.Select(link => link.Url).SequenceEqual(b.Links.Select(link => link.Url));

    /// <summary>The edits that give the cells of a block their wanted values.</summary>
    /// <param name="text">The text.</param>
    /// <param name="format">The format.</param>
    /// <param name="marks">The marks that can be written.</param>
    /// <param name="block">The block.</param>
    /// <param name="wanted">The value of each cell.</param>
    /// <param name="from">The index of the first of the marks to use.</param>
    /// <param name="inside">
    /// Which other markup the marks go inside, though they could stand around it. AsciiDoc does not read <c>_*a* b_</c>, since the underscore is a
    /// word character beside the asterisk, but reads <c>*_a_* _b_</c>. It reads marks in code too; where that is not so, the check refuses them.
    /// </param>
    private static List<Edit> Edits(
        string text,
        InlineFormat format,
        ImmutableArray<InlineMark> marks,
        Block block,
        string?[] wanted,
        int from,
        Inside inside)
    {
        ImmutableArray<Cell> cells = block.Cells;
        bool[] rewritten = Rewritten(block, wanted);
        var edits = new List<Edit>();
        foreach (Span span in block.Spans.Where(span => span.Value is not null))
        {
            if (Enumerable.Range(span.First, span.Count).Any(index => rewritten[index]))
            {
                Strip(span, format, edits);
            }
        }

        var removed = edits.ToList();
        for (int first = 0; first < cells.Length;)
        {
            string? value = rewritten[first] ? wanted[first] : null;
            int next = first + 1;
            while (next < cells.Length && rewritten[next] && wanted[next] == value && (!block.IsTable || cells[next].Run == cells[first].Run))
            {
                next++;
            }

            if (value is not null)
            {
                Wrap(first, next - 1, 0, value);
            }

            first = next;
        }

        return edits;

        // Writes marks around cells: around markup that lies wholly between them, and apart in and beside markup that they cut.
        void Wrap(int first, int last, int depth, string value)
        {
            int start = -1;
            for (int index = first; index <= last;)
            {
                Span? span = cells[index].Spans.ElementAtOrDefault(depth);
                int next = index + 1;
                while (span is not null && next <= last && cells[next].Spans.ElementAtOrDefault(depth) == span)
                {
                    next++;
                }

                bool whole = span is null || next - index == span.Count;
                bool atEdge = index == first || next > last;
                if (span is null || (whole && !((inside == Inside.All || (inside == Inside.Ends && atEdge)) && span.Kind is not (InlineSpanKind.Image or InlineSpanKind.Other))))
                {
                    start = start < 0 ? index : start;
                }
                else
                {
                    Mark(start, index - 1, depth, value);
                    start = -1;
                    Wrap(index, next - 1, depth + 1, value);
                }

                index = next;
            }

            Mark(start, last, depth, value);
        }

        void Mark(int first, int last, int depth, string value)
        {
            // No marks beside a blank.
            while (first >= 0 && first <= last && cells[first].Blank)
            {
                first++;
            }

            while (last >= first && first >= 0 && cells[last].Blank)
            {
                last--;
            }

            if (first < 0 || first > last)
            {
                return;
            }

            int start = cells[first].Spans.ElementAtOrDefault(depth)?.OuterStart ?? cells[first].Start;
            int end = cells[last].Spans.ElementAtOrDefault(depth)?.OuterEnd ?? cells[last].End;
            InlineMark mark = marks.Skip(from).FirstOrDefault(mark => !mark.AtWordEdges || AtEdges(text, removed, start, end)) ?? marks[^1];
            string attributes = format.Kind == InlineFormatKind.Role ? $"[.{value}]" : string.Empty;
            edits.Add(new Edit(start, 0, attributes + mark.Open, 1));
            edits.Add(new Edit(end, 0, mark.Close, 0));
        }
    }

    /// <summary>
    /// The cells whose marks are written anew: those that change, all others inside the marks around them, and those right beside them
    /// that have the same value, since marks do not touch each other well.
    /// </summary>
    private static bool[] Rewritten(Block block, string?[] wanted)
    {
        ImmutableArray<Cell> cells = block.Cells;
        bool[] rewritten = [.. cells.Select((cell, index) => cell.Value != wanted[index])];
        for (bool more = true; more;)
        {
            more = false;
            foreach (Span span in block.Spans.Where(span => span.Value is not null))
            {
                bool Joins(int index, int beside) => index >= 0 && index < cells.Length && rewritten[index] && wanted[index] is { } value
                    && value == wanted[beside] && (!block.IsTable || cells[index].Run == cells[beside].Run);

                bool touched = Enumerable.Range(span.First, span.Count).Any(index => rewritten[index])
                    || Joins(span.First - 1, span.First) || Joins(span.First + span.Count, span.First + span.Count - 1);
                if (!touched)
                {
                    continue;
                }

                for (int index = span.First; index < span.First + span.Count; index++)
                {
                    more |= !rewritten[index];
                    rewritten[index] = true;
                }
            }
        }

        return rewritten;
    }

    /// <summary>Takes a format off marked text. An attribute list that has more in it stays, on neutral marks if need be.</summary>
    private static void Strip(Span span, InlineFormat format, List<Edit> edits)
    {
        int open = span.OuterStart + span.Attributes.Length;
        int close = span.OuterEnd - span.Marks;
        if (format.Kind == InlineFormatKind.Role)
        {
            string left = format.WithoutRoles(span.Attributes);
            bool all = left.Length == 0 && span.Kind == InlineSpanKind.Highlight;
            edits.Add(new Edit(span.OuterStart, span.Attributes.Length + (all ? span.Marks : 0), left, 2));
            if (all)
            {
                edits.Add(new Edit(close, span.Marks, string.Empty, 2));
            }

            return;
        }

        string neutral = span.Attributes.Length == 0 ? string.Empty : new string('#', span.Marks);
        edits.Add(new Edit(open, span.Marks, neutral, 2));
        edits.Add(new Edit(close, span.Marks, neutral, 2));
    }

    /// <summary>Whether marks that need the edge of a word can stand around a range, once the removed marks are gone.</summary>
    private static bool AtEdges(string text, List<Edit> removed, int start, int end)
    {
        for (int at = start; ;)
        {
            if (removed.Where(edit => edit.Length > 0 && edit.Start + edit.Length == at).Select(edit => (Edit?)edit).FirstOrDefault() is { } edit)
            {
                if (edit.Text.Length > 0)
                {
                    break;
                }

                at = edit.Start;
                continue;
            }

            if (at > 0 && (IsWordCharacter(text[at - 1]) || text[at - 1] is ';' or ':' or '}' or '<' or '>' or '&'))
            {
                return false;
            }

            break;
        }

        for (int at = end; ;)
        {
            if (removed.Where(edit => edit.Length > 0 && edit.Start == at).Select(edit => (Edit?)edit).FirstOrDefault() is { } edit)
            {
                if (edit.Text.Length > 0)
                {
                    return true;
                }

                at += edit.Length;
                continue;
            }

            return at >= text.Length || !IsWordCharacter(text[at]);
        }
    }

    private static bool IsWordCharacter(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Writes the changed cells of aligned tables through the table writer, which aligns them again. Null when nothing is in such a
    /// table, or the writer cannot do it.
    /// </summary>
    private static (string, Model)? Align(FormatSource source, InlineFormat format, Model before, List<Change> changes, Model after)
    {
        string text = source.Text;
        bool aligned = false;
        foreach (Change change in changes)
        {
            RenderBlock table = before.Blocks[change.Block.Index].Source;
            if (table.Kind != BlockKind.Table || table.Table is null)
            {
                // Mixed with other text the marks stay as they were written.
                return null;
            }

            aligned = true;
            RenderBlock written = after.Blocks[change.Block.Index].Source;
            TableSource contents = TableSource.Parse(after.Text, written);
            int columns = table.Table.Alignments.Length;
            foreach (int run in change.Selected.Select(index => change.Block.Cells[index].Run).Distinct())
            {
                RenderBlock current = source.Read(text).Document.Blocks[change.Block.Index];
                SourceRange content = contents.Row(run / columns).Contents[run % columns];
                TableEditResult result = TableEdit.SetCellSource(text, current, run / columns, run % columns, after.Text[content.Start..content.End]);
                if (result.IsRefused)
                {
                    return null;
                }

                text = string.Concat(text.AsSpan(0, result.Start), result.Text, text.AsSpan(result.Start + result.Length));
            }
        }

        var read = new Model(source.Read(text), format);
        return aligned && Shows(before, read, changes.ToDictionary(change => change.Block.Index, Wanted)) ? (text, read) : null;
    }

    // ----- Reading -----

    /// <summary>A marked part of a block, with offsets of the text.</summary>
    private sealed class Span
    {
        public required InlineSpanKind Kind { get; init; }

        public required int OuterStart { get; init; }

        public required int OuterEnd { get; init; }

        /// <summary>The attribute list in front of the opening mark, or empty.</summary>
        public required string Attributes { get; init; }

        /// <summary>The length of the opening and of the closing mark, for text that a format can mark.</summary>
        public required int Marks { get; init; }

        /// <summary>Whether no marks can be written inside.</summary>
        public required bool Atomic { get; init; }

        /// <summary>The value it gives of the format that is looked at, or null.</summary>
        public required string? Value { get; init; }

        /// <summary>The index of its first cell, and how many it has.</summary>
        public int First { get; set; } = -1;

        public int Count { get; set; }
    }

    /// <summary>A shown character of the source.</summary>
    /// <param name="Run">The run it is in: for a table the cell.</param>
    /// <param name="Start">The offset of its source, with the backslash of an escape.</param>
    /// <param name="End">The offset after its source.</param>
    /// <param name="Blank">Whether it shows nothing.</param>
    /// <param name="IsWord">Whether it is a letter, a digit or an underscore.</param>
    /// <param name="Look">All that is shown of it but the format that is looked at.</param>
    /// <param name="Spans">The marked parts around it, outermost first.</param>
    /// <param name="Value">Its value of the format, or null.</param>
    private sealed record Cell(int Run, int Start, int End, bool Blank, bool IsWord, string Look, ImmutableArray<Span> Spans, string? Value);

    private sealed class Block(int index, RenderBlock source, Func<(ImmutableArray<Cell> Cells, ImmutableArray<Span> Spans)> read)
    {
        // Read when asked for: most blocks of a document are not looked into.
        private readonly Lazy<(ImmutableArray<Cell> Cells, ImmutableArray<Span> Spans)> _content = new(read);

        public int Index { get; } = index;

        public RenderBlock Source { get; } = source;

        public ImmutableArray<Cell> Cells => _content.Value.Cells;

        /// <summary>The marked parts that show something.</summary>
        public ImmutableArray<Span> Spans => _content.Value.Spans;

        public bool IsTable => Source.Kind == BlockKind.Table;

        /// <summary>The cells between two offsets, and the rest of what can only be marked as a whole.</summary>
        public SortedSet<int> Selected(int start, int end)
        {
            var selected = new SortedSet<int>();
            for (int index = 0; index < Cells.Length; index++)
            {
                // Half of an escape is all of it.
                if (Cells[index].Start < end && Cells[index].End > start)
                {
                    selected.Add(index);
                    if (Cells[index].Spans.FirstOrDefault(span => span.Atomic) is { } whole)
                    {
                        selected.UnionWith(Enumerable.Range(whole.First, whole.Count));
                        index = Math.Max(index, whole.First + whole.Count - 1);
                    }
                }
            }

            return selected;
        }
    }

    /// <summary>The shown characters of a text, with their values of a format.</summary>
    private sealed class Model
    {
        public Model(FormatSource source, InlineFormat format)
        {
            Source = source;
            var blocks = ImmutableArray.CreateBuilder<Block>();
            var shape = ImmutableArray.CreateBuilder<string>();
            foreach (RenderBlock block in source.Document.Blocks)
            {
                string containers = string.Join(';', block.Containers.Select(c => $"{c.Kind},{c.Alert},{c.BulletDepth},{c.Marker},{c.IsFirstLeaf}"));
                shape.Add($"{block.Kind},{block.HeadingLevel},{block.Language},{block.Runs.Length},{containers}");
                blocks.Add(new Block(blocks.Count, block, () => Read(source, format, block)));
            }

            Blocks = blocks.ToImmutable();
            Shape = shape.ToImmutable();
        }

        public FormatSource Source { get; }

        public string Text => Source.Text;

        public ImmutableArray<Block> Blocks { get; }

        /// <summary>What each block is.</summary>
        public ImmutableArray<string> Shape { get; }

        /// <summary>The blocks that reach a range of the text.</summary>
        public IEnumerable<Block> Touching(int start, int end) =>
            Blocks.Where(block => Source.At(block.Source.Start) <= end && Source.At(block.Source.End) >= start);

        private static (ImmutableArray<Cell>, ImmutableArray<Span>) Read(FormatSource source, InlineFormat format, RenderBlock block)
        {
            var spans = new List<Span>();
            var cells = ImmutableArray.CreateBuilder<Cell>();
            if (!IsVerbatim(block))
            {
                spans.AddRange(block.InlineSpans.Where(span => block.Start + span.OuterStart >= source.From).Select(span => Of(source, format, block, span)));
                spans.AddRange(block.Links.Where(link => link.IsAutolink && link.Start >= source.From).Select(link => new Span
                {
                    Kind = InlineSpanKind.Other,
                    OuterStart = source.At(link.Start),
                    OuterEnd = source.At(link.End),
                    Attributes = string.Empty,
                    Marks = 0,
                    Atomic = true,
                    Value = null,
                }));
                spans.Sort((a, b) => a.OuterStart != b.OuterStart ? a.OuterStart.CompareTo(b.OuterStart) : b.OuterEnd.CompareTo(a.OuterEnd));
                Characters(source, format, block, spans, cells);
            }

            return (cells.ToImmutable(), [.. spans.Where(span => span.Count > 0)]);
        }

        private static void Characters(FormatSource source, InlineFormat format, RenderBlock block, List<Span> spans, ImmutableArray<Cell>.Builder cells)
        {
            var offsets = block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped).Select(cell => cell.Offset).ToHashSet();
            var open = new List<Span>();
            int next = 0;
            for (int r = 0; r < block.Runs.Length; r++)
            {
                Run run = block.Runs[r];
                var others = new MappedOffsets(run);
                for (int c = 0; c < run.Cells.Length; c++)
                {
                    Render.Cell cell = run.Cells[c];
                    int offset = block.Start + cell.Offset;
                    if (!cell.IsMapped || offset < source.From || cell.Style.Role is StyleRole.TaskBox or StyleRole.ImageMarker or StyleRole.Html)
                    {
                        continue;
                    }

                    // The backslash of an escape belongs to the character.
                    bool escaped = cell.Offset > 0 && source.Document.Text[offset - 1] == '\\' && !offsets.Contains(cell.Offset - 1);
                    int start = source.At(escaped ? offset - 1 : offset);
                    int end = source.At(offset + SourceLength.Of(source.Document, block, run, c, others));
                    int at = source.At(offset);
                    while (next < spans.Count && spans[next].OuterStart <= at)
                    {
                        open.Add(spans[next++]);
                    }

                    open.RemoveAll(span => span.OuterEnd <= at);
                    foreach (Span span in open)
                    {
                        span.First = span.First < 0 ? cells.Count : span.First;
                        span.Count = cells.Count - span.First + 1;
                    }

                    string attributes = string.Concat(open.Select(span =>
                        format.Kind == InlineFormatKind.Role ? format.WithoutRoles(span.Attributes) : span.Attributes));
                    string url = cell.LinkId >= 0 ? block.Links[cell.LinkId].Url : string.Empty;
                    cells.Add(new Cell(
                        r,
                        start,
                        end,
                        string.IsNullOrWhiteSpace(cell.Text),
                        cell.Text.Length > 0 && Rune.GetRuneAt(cell.Text, 0) is var rune && (Rune.IsLetterOrDigit(rune) || rune.Value == '_'),
                        $"{cell.Text}\0{cell.Style.Role}\0{cell.Style.Inline & ~format.Flag}\0{attributes}\0{url}",
                        [.. open],
                        open.LastOrDefault(span => span.Value is not null)?.Value));
                }
            }
        }

        private static Span Of(FormatSource source, InlineFormat format, RenderBlock block, InlineSpan span)
        {
            // The marks of other markup right inside can be in the opener and the closer, so its own ones are counted.
            int attributes = InlineFormat.AttributesEnd(span.Opener);
            char mark = span.Opener.Length > attributes ? span.Opener[attributes] : '\0';
            bool isDouble = span.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight
                && span.Opener.AsSpan(attributes).StartsWith([mark, mark]) && span.Closer.EndsWith(new string(mark, 2), StringComparison.Ordinal);
            return new Span
            {
                Kind = span.Kind,
                OuterStart = source.At(block.Start + span.OuterStart),
                OuterEnd = source.At(block.Start + span.OuterEnd),
                Attributes = span.Opener[..attributes],
                Marks = span.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Highlight ? isDouble ? 2 : 1 : 0,
                Atomic = span.Kind is InlineSpanKind.Code or InlineSpanKind.Image or InlineSpanKind.Other,
                Value = format.ValueOf(span.Kind, span.Opener),
            };
        }
    }
}
