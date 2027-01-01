using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using System.Text;

namespace Scratchpad.Core.Canvas;

/// <summary>Commands that write and delete text.</summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// Typed text: inside a text at the caret, on the canvas a new text block, on a grid cell instead of its text. Elsewhere
    /// nothing, so that a stray key does not wipe out text.
    /// </summary>
    public bool Type(string text) => text.Length == 1 && char.IsLetterOrDigit(text[0]) && Cursor is TextCursor { Source: false } at &&
        AsciidocEditing.IsSyntaxALetterBreaks(TextOf(Find(at.Block)!, at.Place), at.Offset)
        ? Reversibly(() => Write(text, Run.Typing))
        : Write(text, Run.Typing);

    /// <summary>
    /// Pasted text, which goes where typed text goes, as a step of its own. On grid cells it is a block of values, as spreadsheets
    /// copy them: it starts at the top left selected cell, which is then the current one of the selected block, and the grid grows where it is too small.
    /// A single value fills the selected cells.
    /// </summary>
    public bool Paste(string text) => Cursor is GridCursor cell
        ? Clean(text) is { Length: > 0 } clean && Command(Run.None, () => PasteCells(cell, clean))
        : Write(text, Run.None);

    /// <summary>Deletes the selection or what is before the caret, or the text of grid cells.</summary>
    public bool Backspace() => Cursor switch
    {
        TextCursor text when _reversible is var (after, left, unbroken, opened) && ReferenceEquals(after, Pad) && text.Equals(left)
            => Command(Run.Deleting, () => Apply(unbroken, opened)),
        TextCursor text when MarkerDeletion(text, backward: true) is { } plan => Command(Run.None, () => ApplyPlan(text, plan)),
        TextCursor text => Command(Run.Deleting, () => DeleteBack(text)),
        GridCursor cell => Command(Run.None, () => ClearCells(cell)),
        _ => false,
    };

    /// <summary>Deletes text, items with those under them, the text of grid cells, or a block.</summary>
    public bool Delete() => Cursor switch
    {
        TextCursor text when MarkerDeletion(text, backward: false) is { } plan => Command(Run.None, () => ApplyPlan(text, plan)),
        TextCursor text => Command(Run.Deleting, () => DeleteForward(text)),
        ItemCursor item => Command(Run.None, () => RemoveItems(item)),
        GridCursor cell => Command(Run.None, () => ClearCells(cell)),
        OnBlockCursor on => Command(Run.None, () => RemoveBlock(on)),
        _ => false,
    };

    /// <summary>Ctrl+Backspace inside a text.</summary>
    public bool DeleteWordLeft() => Cursor is TextCursor text && Command(Run.None, () =>
    {
        if (MarkerDeletion(text, backward: true) is { } plan)
        {
            return ApplyPlan(text, plan);
        }

        if (text.Offset != text.Anchor || text.Offset == 0 || (!text.Source && VisibleCharacter(text, false) is { IsBreak: true }))
        {
            return DeleteBack(text);
        }

        string old = TextOf(Find(text.Block)!, text.Place);
        int from = text.Source ? Graphemes.PreviousWord(old, text.Offset) : VisibleWord(text, false);
        return text.Source ? Splice(text, from, text.Offset, string.Empty) : ReplaceVisible(text, from, text.Offset, string.Empty);
    });

    /// <summary>Ctrl+Delete inside a text.</summary>
    public bool DeleteWordRight() => Cursor is TextCursor text && Command(Run.None, () =>
    {
        if (MarkerDeletion(text, backward: false) is { } plan)
        {
            return ApplyPlan(text, plan);
        }

        string old = TextOf(Find(text.Block)!, text.Place);
        return text.Offset != text.Anchor || text.Offset == old.Length || (!text.Source && VisibleCharacter(text, true) is { IsBreak: true })
            ? DeleteForward(text)
            : text.Source ? Splice(text, text.Offset, Graphemes.NextWord(old, text.Offset), string.Empty)
            : ReplaceVisible(text, text.Offset, VisibleWord(text, true), string.Empty);
    });

    /// <summary>A new line inside a text; in a text block it keeps the indentation.</summary>
    public bool NewLine() => Cursor is TextCursor text && Reversibly(() => Command(Run.None, () => BreakLine(text)));

    // What the last command, a line break or a letter typed into syntax, left and what it found: Backspace right after it
    // takes it back, whatever the command had to write or what deleting would now make of what is left.
    private (Pad After, PadCursor Cursor, Pad Before, PadCursor From)? _reversible;

    private bool Reversibly(Func<bool> command)
    {
        Pad pad = Pad;
        PadCursor cursor = Cursor;
        bool done = command();
        if (done && cursor is TextCursor text && text.Offset == text.Anchor && !ReferenceEquals(pad, Pad))
        {
            _reversible = (Pad, Cursor, pad, cursor);
        }

        return done;
    }

    /// <summary>
    /// The source to put on the clipboard, or null: the selected source inside a text, the items with 2 blanks for each level,
    /// the cells separated by tabs and quoted, or the source of the block without its place. Cut takes this.
    /// </summary>
    public string? CopySource() => CopyOf(plain: false);

    /// <summary>
    /// The plain text to put on the clipboard, or null: the same parts as <see cref="CopySource"/> as they are shown, without
    /// the markup of the source. A block is its shown content, without its caption. A text in source view is copied as source.
    /// </summary>
    public string? CopyText() => CopyOf(plain: true);

    private string? CopyOf(bool plain)
    {
        switch (Cursor)
        {
            case TextCursor { } text when text.Offset != text.Anchor:
                int from = Math.Min(text.Offset, text.Anchor), to = Math.Max(text.Offset, text.Anchor);
                string value = TextOf(Find(text.Block)!, text.Place);
                return plain && !text.Source ? _formatted.Plain(KindOf(text.Place), value, from, to) : value[from..to];

            case ItemCursor item:
                var list = (ListBlock)Find(item.Block)!;
                (int first, int end) = Group(list, item.Item, item.Anchor);
                return Items(list.Items.Skip(first).Take(end - first), plain);

            case GridCursor cell:
                var grid = (GridBlock)Find(cell.Block)!;
                (int top, int bottom, int left, int right) = Selected(grid, cell);
                return Rows(grid, top, bottom, left, right, plain);

            case EdgeCursor or OnBlockCursor:
                PadBlock block = Find(((BlockBoundCursor)Cursor).Block)!;
                return plain ? ShownContent(block) : WithoutPlace(block);

            default:
                return null;
        }
    }

    // The items, one line each with 2 blanks for each level.
    private string Items(IEnumerable<ListItem> items, bool plain) => string.Join('\n', items.Select(entry =>
    {
        string indent = new(' ', 2 * entry.Level);
        string text = plain ? _formatted.Plain(FormattedKind.Item, entry.Text, 0, entry.Text.Length) : entry.Text;
        return indent + text.Replace("\n", "\n" + indent, StringComparison.Ordinal);
    }));

    // The cells of the rows, separated by tabs.
    private string Rows(GridBlock grid, int top, int bottom, int left, int right, bool plain) => string.Join('\n',
        Enumerable.Range(top, bottom - top + 1).Select(row => string.Join('\t',
            Enumerable.Range(left, right - left + 1).Select(column => Quoted(plain ? CellText(grid.Rows[row][column]) : grid.Rows[row][column])))));

    private string CellText(string cell) => _formatted.Plain(FormattedKind.Cell, cell, 0, cell.Length);

    // What a block shows, without its caption.
    private string ShownContent(PadBlock block) => block switch
    {
        TextBlock text => _formatted.Plain(FormattedKind.Block, text.Content, 0, text.Content.Length),
        ListBlock list => Items(list.Items, plain: true),
        _ => Rows((GridBlock)block, 0, ((GridBlock)block).Rows.Length - 1, 0, ((GridBlock)block).ColumnWidths.Length - 1, plain: true),
    };

    /// <summary>Copies and then deletes, or empties the cells; null when nothing was cut. What is cut is the source.</summary>
    public string? Cut()
    {
        string? copy = CopySource();
        bool cut = copy is not null && Cursor switch
        {
            TextCursor text => Command(Run.None, () => DeleteBack(text)),
            ItemCursor item => Command(Run.None, () => RemoveItems(item)),
            GridCursor cell => Command(Run.None, () => ClearCells(cell)),
            OnBlockCursor on => Command(Run.None, () => RemoveBlock(on)),
            _ => false,
        };
        return cut ? copy : null;
    }

    /// <summary>
    /// The block as the last typed text that formatted what was there left it, and its caret, text and caret before: Backspace
    /// right there takes the format back with the text.
    /// </summary>
    private (PadBlock Block, int Caret, string Text, int Before)? _brought;

    private static string Quoted(string cell) =>
        cell.AsSpan().IndexOfAny("\t\n\r\"") < 0 ? cell : "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string WithoutPlace(PadBlock block)
    {
        var lines = new SourceLines(block.Source);
        ReadBlock read = BlockSyntax.Read(lines, 0);
        var copy = new List<string>();
        for (int line = 0; line <= read.Last; line++)
        {
            if (line != read.AttributeLine)
            {
                copy.Add(lines.Raw(line).ToString());
                continue;
            }

            string attributes = lines.Content(line).ToString();
            string kept = string.Join(',', AttributeLine.Parse(attributes)
                .Where(entry => entry.Name is not ("x" or "y"))
                .Select(entry => attributes[entry.Start..entry.End]));
            if (kept.Length > 0)
            {
                copy.Add("[" + kept + "]");
            }
        }

        return string.Join('\n', copy);
    }

    /// <summary>Text as it can be kept: line breaks as line feeds, no other control character than a tab.</summary>
    private static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (int index = 0; index < text.Length; index++)
        {
            char c = text[index];
            if (c == '\r')
            {
                clean.Append('\n');
                index += index + 1 < text.Length && text[index + 1] == '\n' ? 1 : 0;
            }
            else if (char.IsSurrogate(c))
            {
                // Half of a pair cannot be written to a file.
                if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
                {
                    clean.Append(c).Append(text[++index]);
                }
            }
            else if (c is '\n' or '\t' || !char.IsControl(c))
            {
                clean.Append(c);
            }
        }

        return clean.ToString();
    }

    private bool Write(string text, Run run)
    {
        ArgumentNullException.ThrowIfNull(text);

        string clean = Clean(text);
        if (clean.Length == 0)
        {
            return false;
        }

        return Cursor switch
        {
            TextCursor inside => Command(run, () => inside.Source
                ? Splice(inside, Math.Min(inside.Offset, inside.Anchor), Math.Max(inside.Offset, inside.Anchor), clean)
                : ReplaceVisible(inside, Math.Min(inside.Offset, inside.Anchor), Math.Max(inside.Offset, inside.Anchor), clean, run == Run.None)),
            CanvasCursor canvas => Command(run, () => AddBlock(canvas, new TextBlock { Content = clean }, TextPlace.Whole)),
            GridCursor cell => Command(run, () => ReplaceCell(cell, clean)),
            _ => false,
        };
    }

    private static string TextOf(PadBlock block, TextPlace place) => block switch
    {
        TextBlock text => text.Content,
        ListBlock list => list.Items[place.Row].Text,
        _ => ((GridBlock)block).Rows[place.Row][place.Column],
    };

    private static PadBlock WithText(PadBlock block, TextPlace place, string value) => block switch
    {
        TextBlock text => text with { Content = value },
        ListBlock list => list with { Items = list.Items.SetItem(place.Row, list.Items[place.Row] with { Text = value }) },
        _ => ((GridBlock)block) with
        {
            Rows = ((GridBlock)block).Rows.SetItem(place.Row, ((GridBlock)block).Rows[place.Row].SetItem(place.Column, value)),
        },
    };

    /// <summary>
    /// Replaces <c>[from, to)</c> of the cursor's text and puts the caret at <paramref name="stay"/>, or else after what was
    /// inserted.
    /// </summary>
    private bool Splice(TextCursor cursor, int from, int to, string inserted, int? stay = null)
    {
        PadBlock block = Find(cursor.Block)!;
        string old = TextOf(block, cursor.Place);
        string text = string.Concat(old.AsSpan(0, from), inserted, old.AsSpan(to));

        // What was inserted or left can join its neighbours to one grapheme cluster.
        int caret = Graphemes.Snap(text, stay ?? from + inserted.Length);
        return Apply(Pad.With(WithText(block, cursor.Place, text)), cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null });
    }

    private bool ReplaceVisible(TextCursor cursor, int from, int to, string inserted, bool paste = false)
    {
        if (from == to && inserted.Length == 0) return false;
        PadBlock block = Find(cursor.Block)!;
        string old = TextOf(block, cursor.Place);
        FormatSource source = _formatted.FormatSource(KindOf(cursor.Place), old);
        if (from == to && TakesMarkerBelow(source, old, from, inserted, cursor.Place))
        {
            return Splice(cursor, from, to, inserted + "\n", from + inserted.Length);
        }

        // What is typed into an item without text takes the place of its {empty}, which only the planner knows.
        if (!paste && from == to && inserted.Length > 0 && !AsciidocEditing.HoldsEmptyItem(old, from) && !AsciidocEditing.IsAboveUnderline(old, from) &&
            (cursor.Editing is { HasUnnormalizedStyle: true } || _typingStyle is null || _typingStyle == AsciidocEditing.StyleAt(source, from)))
        {
            EditableText? editing = EditableText.At(source, from, asciidoc: true, previous: cursor.Editing);
            if (editing?.Insert(inserted) is { Change: ViewEditResult.Replacement replacement } transaction)
            {
                return ApplyEditing(cursor, block, old, replacement, transaction.After);
            }
        }

        AsciidocPlan plan = AsciidocEditing.Replace(source, from, to, inserted, _typingStyle, paste);
        if (plan.Refusal is { } refusal)
        {
            LastEditError = refusal;
            return false;
        }

        int caret = Graphemes.Snap(plan.Text, plan.Caret);
        if (plan.Widened && plan.Literal is null)
        {
            if (!Apply(Pad.With(WithText(block, cursor.Place, plan.Text)), cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null }))
            {
                return false;
            }

            _brought = (Find(cursor.Block)!, caret, old, from);
            return true;
        }

        if (plan.Literal is { } literal)
        {
            int literalCaret = Graphemes.Snap(literal, plan.LiteralCaret);
            Pad literalPad = Pad.With(WithText(block, cursor.Place, literal));
            Pad finalPad = Pad.With(WithText(block, cursor.Place, plan.Text));
            if (Size(literalPad) > PadLimits.MaxBytes || Size(finalPad) > PadLimits.MaxBytes)
            {
                return false;
            }

            _merge = false;
            Apply(literalPad, cursor with { Offset = literalCaret, Anchor = literalCaret, Wanted = null, Editing = null });
            _merge = false;
            return Apply(finalPad, cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null });
        }

        return Apply(Pad.With(WithText(block, cursor.Place, plan.Text)), cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null });
    }

    private bool ApplyEditing(TextCursor cursor, PadBlock block, string old, ViewEditResult.Replacement replacement, EditableText after)
    {
        string updated = string.Concat(old.AsSpan(0, replacement.Start), replacement.Text,
            old.AsSpan(replacement.Start + replacement.Length));
        int position = Graphemes.Snap(updated, replacement.Caret);
        return Apply(Pad.With(WithText(block, cursor.Place, updated)),
            cursor with { Offset = position, Anchor = position, Wanted = null, Editing = after });
    }

    /// <summary>A character that a formatted text shows, with the source that it stands for.</summary>
    private readonly record struct Shown(int Start, int End, string Text)
    {
        public bool IsBreak => Text == "\n";
    }

    /// <summary>What a formatted text shows, in source order: its characters and its line breaks.</summary>
    private Shown[] ShownText(TextCursor cursor)
    {
        PadBlock block = Find(cursor.Block)!;
        string text = TextOf(block, cursor.Place);

        // A glyph for a line break itself is the blank that joins two lines: the break stands for it.
        Glyph[] glyphs = Body(block, cursor).Unit(cursor.Place).Rows.Rows.SelectMany(row => row.Glyphs)
            .Where(glyph => glyph.Offset >= 0 && glyph.Offset < text.Length && (glyph.SourceEnd >= 0 || text[glyph.Offset] != '\n'))
            .ToArray();
        var shown = glyphs.Select(glyph => new Shown(
            glyph.Offset, glyph.SourceEnd >= 0 ? glyph.SourceEnd : Graphemes.Next(text, glyph.Offset), glyph.Text)).ToList();
        Glyph[] generated = glyphs.Where(glyph => glyph.SourceEnd >= 0).ToArray();
        for (int index = text.IndexOf('\n'); index >= 0; index = text.IndexOf('\n', index + 1))
        {
            if (generated.Any(glyph => glyph.Offset <= index && index < glyph.SourceEnd))
            {
                continue;
            }

            // The hidden marker of a hard break is a part of the break.
            bool hard = index >= 2 && text[index - 2] == ' ' && text[index - 1] == '+' && !glyphs.Any(glyph => glyph.Offset == index - 1);
            shown.Add(new Shown(hard ? index - 2 : index, index + 1, "\n"));
        }

        return [.. shown.OrderBy(character => character.Start)];
    }

    private Shown? VisibleCharacter(TextCursor cursor, bool forward)
    {
        Shown[] shown = ShownText(cursor);
        int index = forward
            ? Array.FindIndex(shown, character => character.End > cursor.Offset)
            : Array.FindLastIndex(shown, character => character.End <= cursor.Offset);
        return index < 0 ? null : shown[index];
    }

    /// <summary>Deletes a line break, unless the lines that it would join are a part of the structure.</summary>
    private bool DeleteBreak(TextCursor cursor, Shown lineBreak, int? stay = null)
    {
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        FormatSource source = _formatted.FormatSource(KindOf(cursor.Place), text);
        if (RunsTogether(source, text, lineBreak, forward: stay is not null))
        {
            return false;
        }

        int before = lineBreak.End - 1;
        int after = text.IndexOf('\n', lineBreak.End);
        if (StartsBlock(source, text, lineBreak.End)
            || IsDelimiter(source, text, before == 0 ? 0 : text.LastIndexOf('\n', before - 1) + 1, before)
            || IsDelimiter(source, text, lineBreak.End, after < 0 ? text.Length : after))
        {
            return false;
        }

        AsciidocPlan join = AsciidocEditing.Join(source, lineBreak.Start, lineBreak.End);

        // A caret that stays before the join moves along with the marks added in front of it.
        int caret = stay < lineBreak.Start ? stay.Value + join.Insertions.Count(mark => mark.At < stay) : join.Caret;
        return Splice(cursor, 0, text.Length, join.Text, caret);
    }

    /// <summary>
    /// Whether deleting a line break would run a list item or heading together with the text beside it. A heading or item
    /// after text keeps a blank line before it, and so does text after an item. Delete at the end of a line keeps them all,
    /// as mdedit does; elsewhere only the last one stays.
    /// </summary>
    private static bool RunsTogether(FormatSource source, string text, Shown lineBreak, bool forward)
    {
        bool Blank(int from) => text.IndexOf('\n', from) is var end && text.AsSpan(from, (end < 0 ? text.Length : end) - from).IsWhiteSpace();
        int StartOfLine(int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

        int above = StartOfLine(lineBreak.Start), blanks = 0;
        bool atEnd = !text.AsSpan(above, lineBreak.Start - above).IsWhiteSpace();
        if (!atEnd)
        {
            for (blanks = 1; above > 0 && Blank(above = StartOfLine(above - 1)); blanks++)
            {
            }
        }

        int below = lineBreak.End;
        for (; Blank(below) && text.IndexOf('\n', below) >= 0; below = text.IndexOf('\n', below) + 1)
        {
            blanks++;
        }

        bool all = forward && atEnd;
        bool afterItem = blanks > 0 && EndsItem(source, text, above);

        // Backspace takes back a blank line between two items, which only spaces them out.
        return (all || blanks == 1) && !(!forward && afterItem && EndsItem(source, text, below)) && (afterItem || StartsBlock(source, text, below));
    }

    /// <summary>
    /// Whether text on a blank line would take the marker of the heading or item below into a paragraph, so that a blank line
    /// has to stay between them.
    /// </summary>
    private bool TakesMarkerBelow(FormatSource source, string text, int at, string inserted, TextPlace place)
    {
        int start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1, end = text.IndexOf('\n', at);
        if (end < 0 || !text.AsSpan(start, end - start).IsWhiteSpace() || string.IsNullOrWhiteSpace(inserted) ||
            !StartsBlock(source, text, end + 1))
        {
            return false;
        }

        string written = text.Insert(at, inserted);
        return !StartsBlock(_formatted.FormatSource(KindOf(place), written), written, end + 1 + inserted.Length);
    }

    /// <summary>Whether the line at an offset has text of a list item.</summary>
    private static bool EndsItem(FormatSource source, string text, int line)
    {
        int end = text.IndexOf('\n', line);
        end = end < 0 ? text.Length : end;
        return source.Document.Blocks.Any(block => block.Containers is [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]
            && source.At(block.Start) < end && source.At(block.End) > line);
    }

    /// <summary>
    /// Whether the line at an offset starts a heading or a list item: a join would take its marker into the line before.
    /// </summary>
    private static bool StartsBlock(FormatSource source, string text, int line) => source.Document.Blocks.Any(block =>
    {
        bool heading = block.Kind == BlockKind.Heading;
        if (!heading && !(block.IsFirstInItem && block.Containers is [.., { Kind: ContainerKind.BulletItem or ContainerKind.OrderedItem }]))
        {
            return false;
        }

        // An item starts at its content, a heading at its marker.
        int content = source.At(block.Start + (heading
            ? block.Runs.SelectMany(run => run.Cells).FirstOrDefault(cell => cell.IsMapped).Offset
            : 0));
        return content > line && !text.AsSpan(line, content - line).Contains('\n');
    });

    /// <summary>
    /// Whether the line <c>[from, to)</c> is one that only marks out a block: it shows nothing and is no part of prose.
    /// </summary>
    private static bool IsDelimiter(FormatSource source, string text, int from, int to) =>
        !text.AsSpan(from, to - from).IsWhiteSpace() && !source.Document.Blocks.Any(block =>
            source.At(block.Start) < to && source.At(block.End) > from &&
            (block.Kind is BlockKind.Paragraph or BlockKind.Heading || block.Runs.SelectMany(run => run.Cells)
                .Any(cell => cell.IsMapped && source.At(block.Start + cell.Offset) is var at && at >= from && at < to)));

    private int VisibleWord(TextCursor cursor, bool forward)
    {
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        Shown[] shown = ShownText(cursor);
        var visible = new StringBuilder();
        var characters = new List<Shown>();
        foreach (Shown character in shown)
        {
            foreach (char c in character.Text)
            {
                visible.Append(c);
                characters.Add(character);
            }
        }

        string line = visible.ToString();
        int at = characters.FindIndex(character => character.End > cursor.Offset);
        if (at < 0) at = line.Length;
        int target = forward ? Graphemes.NextWord(line, at) : Graphemes.PreviousWord(line, at);
        int result = target < characters.Count ? characters[target].Start : shown.Length == 0 ? cursor.Offset : shown[^1].End;
        if (forward && target >= characters.Count)
        {
            while (result < text.Length && text[result] is ' ' or '\t') result++;
        }

        return forward ? Math.Max(cursor.Offset, result) : Math.Min(cursor.Offset, result);
    }

    private bool DeleteBack(TextCursor cursor)
    {
        if (cursor.Offset != cursor.Anchor)
        {
            int from = Math.Min(cursor.Offset, cursor.Anchor), to = Math.Max(cursor.Offset, cursor.Anchor);
            return cursor.Source ? Splice(cursor, from, to, string.Empty) : ReplaceVisible(cursor, from, to, string.Empty);
        }

        PadBlock block = Find(cursor.Block)!;
        string current = TextOf(block, cursor.Place);
        if (_brought is var (typed, at, without, before) && ReferenceEquals(typed, block) && at == cursor.Offset)
        {
            return Splice(cursor, 0, current.Length, without, before);
        }

        if (!cursor.Source && EditableText.At(_formatted.FormatSource(KindOf(cursor.Place), current),
                cursor.Offset, true, cursor.Editing)?.Backspace() is { Change: ViewEditResult.Replacement change } transaction)
        {
            return ApplyEditing(cursor, block, current, change, transaction.After);
        }
        if (!cursor.Source && VisibleCharacter(cursor, false) is { } previous)
        {
            return previous.IsBreak
                ? DeleteBreak(cursor, previous)
                : ReplaceVisible(cursor, previous.Start, previous.End, string.Empty);
        }

        if (cursor.Source && cursor.Offset > 0)
        {
            string text = TextOf(Find(cursor.Block)!, cursor.Place);
            return Splice(cursor, Graphemes.Previous(text, cursor.Offset), cursor.Offset, string.Empty);
        }

        return cursor.Place.Kind == TextPlaceKind.Item && cursor.Place.Row > 0 && JoinItems(cursor, cursor.Place.Row - 1);
    }

    private bool DeleteForward(TextCursor cursor)
    {
        if (cursor.Offset != cursor.Anchor)
        {
            return DeleteBack(cursor);
        }

        PadBlock block = Find(cursor.Block)!;
        string text = TextOf(block, cursor.Place);
        if (!cursor.Source && VisibleCharacter(cursor, true) is { } next)
        {
            // Deleting forward leaves the caret before the marks that hide between it and the break.
            return next.IsBreak
                ? DeleteBreak(cursor, next, Math.Min(cursor.Offset, next.Start))
                : ReplaceVisible(cursor, next.Start, next.End, string.Empty);
        }

        if (cursor.Source && cursor.Offset < text.Length)
        {
            return Splice(cursor, cursor.Offset, Graphemes.Next(text, cursor.Offset), string.Empty);
        }

        return block is ListBlock list && cursor.Place.Row < list.Items.Length - 1 && JoinItems(cursor, cursor.Place.Row);
    }

    private bool BreakLine(TextCursor cursor)
    {
        // As in mdedit, a selection goes first and the break follows.
        if (!cursor.Source && cursor.Offset != cursor.Anchor && cursor.Place.Kind == TextPlaceKind.Whole)
        {
            if (!DeleteBack(cursor))
            {
                return false;
            }

            // The break may be refused where the selection went: the command still changed the text.
            BreakAt((TextCursor)Cursor!);
            return true;
        }

        return BreakAt(cursor);
    }

    private bool BreakAt(TextCursor cursor)
    {
        int from = Math.Min(cursor.Offset, cursor.Anchor);
        string inserted = "\n";
        if (cursor.Place.Kind == TextPlaceKind.Whole)
        {
            string text = TextOf(Find(cursor.Block)!, cursor.Place);
            int start = from == 0 ? 0 : text.LastIndexOf('\n', from - 1) + 1;
            int end = start;
            while (end < from && text[end] is ' ' or '\t')
            {
                end++;
            }

            inserted += text[start..end];
        }

        // A break at the start of a heading's text goes before the heading: after its marker it would take it apart.
        if (!cursor.Source && cursor.Offset == cursor.Anchor && AtHeadingStart(cursor))
        {
            int line = from == 0 ? 0 : TextOf(Find(cursor.Block)!, cursor.Place).LastIndexOf('\n', from - 1) + 1;
            return Splice(cursor, line, line, "\n", from + 1);
        }

        if (!cursor.Source && cursor.Offset == cursor.Anchor && cursor.Place.Kind == TextPlaceKind.Whole)
        {
            string text = TextOf(Find(cursor.Block)!, cursor.Place);
            int header = _formatted.Header.Length;
            RenderDocument document = _formatted.Whole(text);

            // A heading is one line: the break splits it, as in mdedit.
            if (AsciidocStructure.ItemAt(document, header + from) is null
                && AsciidocStructure.MarkedAt(document, header + from) is var (_, content) && header + from > content
                && AsciidocStructure.Enter(document, header + from, hard: false) is { } split
                && split.Caret - header < split.Text.Length - header)
            {
                return ApplyPlan(cursor, split);
            }

            // A marker alone on its line is no item. Nor is one with only the marks that open a format.
            if (AsciidocStructure.ItemAt(document, header + from) is var (_, itemText)
                && AsciidocStructure.StartOfMarkedText(document, header + from) is not null && header + from >= itemText)
            {
                return Splice(cursor, itemText - header, itemText - header, "{empty}" + inserted);
            }

            if (AsciidocStructure.BreakFormats(document, header + from, inserted) is var (changed, caret))
            {
                return Write(cursor, changed, caret - header, caret - header);
            }
        }

        if (!cursor.Source && cursor.Offset == cursor.Anchor)
        {
            string text = TextOf(Find(cursor.Block)!, cursor.Place);
            AsciidocPlan plan = AsciidocEditing.Break(_formatted.FormatSource(KindOf(cursor.Place), text), from, inserted);
            return Splice(cursor, 0, text.Length, plan.Text, plan.Caret);
        }

        return Splice(cursor, from, Math.Max(cursor.Offset, cursor.Anchor), inserted);
    }

    private bool AtHeadingStart(TextCursor cursor)
    {
        if (cursor.Place.Kind != TextPlaceKind.Whole)
        {
            return false;
        }

        int at = _formatted.Header.Length + cursor.Offset;
        RenderDocument document = _formatted.Whole(TextOf(Find(cursor.Block)!, cursor.Place));
        return AsciidocStructure.ItemAt(document, at) is null && AsciidocStructure.StartOfMarkedText(document, at) is not null;
    }

    /// <summary>Enter in a list item of a text block, as mdedit does it; null elsewhere, where Enter is a new line.</summary>
    private bool? EnterItem(TextCursor cursor)
    {
        if (cursor.Source)
        {
            return null;
        }

        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        int header = _formatted.Header.Length;
        int from = Math.Min(cursor.Offset, cursor.Anchor);
        RenderDocument document = _formatted.Whole(text);
        if (AsciidocStructure.ItemAt(document, header + from) is not { } item || header + from < item.Content)
        {
            return null;
        }

        RenderDocument edited = document;
        AsciidocPlan? removed = null;
        int at = header + from;
        if (cursor.Offset != cursor.Anchor)
        {
            AsciidocPlan removal = AsciidocEditing.Replace(
                _formatted.FormatSource(FormattedKind.Block, text), from, Math.Max(cursor.Offset, cursor.Anchor), string.Empty);
            if (removal.Refusal is not null)
            {
                return ApplyPlan(cursor, removal);
            }

            edited = _formatted.Whole(removal.Text);
            at = header + removal.Caret;
            removed = new AsciidocPlan(edited.Text, at);
        }

        return ApplyPlan(cursor, AsciidocStructure.Enter(document, edited, at, hard: false, removed)
            ?? new AsciidocPlan(document.Text, at, Refusal: EditMessages.CantEdit));
    }

    /// <summary>
    /// Backspace or Delete where it changes a list item or heading, as in mdedit: an item without text goes, and Backspace at
    /// the start of an item's or heading's text moves the item out a level or makes it a paragraph. Null elsewhere.
    /// </summary>
    private AsciidocPlan? MarkerDeletion(TextCursor cursor, bool backward)
    {
        if (cursor.Source || cursor.Place.Kind != TextPlaceKind.Whole || cursor.Offset != cursor.Anchor)
        {
            return null;
        }

        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        int header = _formatted.Header.Length;
        RenderDocument document = _formatted.Whole(text);
        if (AsciidocStructure.ItemAt(document, header + cursor.Offset) is not null
            && AsciidocStructure.EmptyPrefix(text, cursor.Offset, asciidoc: true) is { } prefix)
        {
            return AsciidocStructure.EmptyRemoval(text, cursor.Offset, prefix, backward, asciidoc: true) is var (start, end)
                ? AsciidocStructure.Remove(document, header + start, header + end)
                : null;
        }

        return backward && AsciidocStructure.StartOfMarkedText(document, header + cursor.Offset) is not null
            ? AsciidocStructure.Join(document, header + cursor.Offset, backwards: true)
            : null;
    }

    /// <summary>Tab in list items of a text block: their level. Null where not every line is an item's.</summary>
    private bool? LevelItems(TextCursor cursor, bool back)
    {
        if (cursor.Source)
        {
            return null;
        }

        int header = _formatted.Header.Length;
        RenderDocument document = _formatted.Whole(TextOf(Find(cursor.Block)!, cursor.Place));
        if (AsciidocStructure.IndentItems(document, header + Math.Min(cursor.Offset, cursor.Anchor),
                header + Math.Max(cursor.Offset, cursor.Anchor), back) is not var (changed, markers))
        {
            return null;
        }

        int Moved(int offset) => offset + ((back ? -1 : 1) * markers.Count(marker => marker < header + offset));
        return markers.Length > 0 && Write(cursor, changed, Moved(cursor.Offset), Moved(cursor.Anchor));
    }

    /// <summary>
    /// Where a caret step to an offset ends in a list or heading. A marker is no place for the caret, since what is typed there
    /// would take the item or heading apart: null. An item without text has one place, before its {empty}.
    /// </summary>
    private int? ListStop(TextCursor cursor, int offset) => ListStop(cursor, offset, out _);

    /// <summary>Where a caret that is placed at an offset goes: in a marker, to the start of the text after it.</summary>
    private int Placed(TextCursor cursor, int offset) => ListStop(cursor, offset, out int content) ?? content;

    private int? ListStop(TextCursor cursor, int offset, out int content)
    {
        content = offset;
        if (cursor.Place.Kind != TextPlaceKind.Whole)
        {
            return offset;
        }

        int header = _formatted.Header.Length;
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        RenderDocument document = _formatted.Whole(text);
        if (AsciidocStructure.OnDelimiter(document, header + offset))
        {
            content = AsciidocStructure.OffDelimiter(document, header + offset, header, header + text.Length) - header;
            return content == offset ? offset : null;
        }

        if (AsciidocStructure.MarkedAt(document, header + offset) is not { } item)
        {
            return offset;
        }

        content = item.Content - header;
        if (AsciidocEditing.HoldsEmptyItem(text, content) && (offset <= content || !text[content..offset].Contains('\n')))
        {
            return content;
        }

        return offset < content ? null : offset;
    }

    private bool OnStructure(TextCursor cursor, int offset) => cursor.Place.Kind == TextPlaceKind.Whole
        && AsciidocStructure.OnDelimiter(_formatted.Whole(TextOf(Find(cursor.Block)!, cursor.Place)), _formatted.Header.Length + offset);

    private bool ApplyPlan(TextCursor cursor, AsciidocPlan plan)
    {
        if (plan.Refusal is { } refusal)
        {
            LastEditError = refusal;
            return false;
        }

        int caret = plan.Caret - _formatted.Header.Length;
        return Write(cursor, plan.Text, caret, caret);
    }

    /// <summary>Takes the text of a planned document, without the header, which no plan may change.</summary>
    private bool Write(TextCursor cursor, string document, int offset, int anchor)
    {
        if (!document.StartsWith(_formatted.Header, StringComparison.Ordinal))
        {
            LastEditError = EditMessages.CantEdit;
            return false;
        }

        string text = document[_formatted.Header.Length..];
        return Apply(Pad.With(WithText(Find(cursor.Block)!, cursor.Place, text)), cursor with
        {
            Offset = Graphemes.Snap(text, offset),
            Anchor = Graphemes.Snap(text, anchor),
            Wanted = null,
            Editing = null,
        });
    }

    private bool EnterInside(TextCursor cursor) => cursor.Place.Kind switch
    {
        TextPlaceKind.Whole => EnterItem(cursor) ?? BreakLine(cursor),
        TextPlaceKind.Item => SplitItem(cursor),
        _ => Neighbour(cursor.Block, cursor.Place, 1, vertical: true) is { } below
            && Caret(cursor, below, int.MaxValue, false),
    };

    /// <summary>Tab in a text block: the selected lines in or out by 2 blanks.</summary>
    private bool Indent(TextCursor cursor, bool back)
    {
        var block = (TextBlock)Find(cursor.Block)!;
        string text = block.Content;
        int low = Math.Min(cursor.Offset, cursor.Anchor);
        int high = Math.Max(cursor.Offset, cursor.Anchor);

        // A selection that ends at the start of a line does not take that line.
        int last = high > low && text[high - 1] == '\n' ? high - 1 : high;
        var starts = new List<int> { low == 0 ? 0 : text.LastIndexOf('\n', low - 1) + 1 };
        for (int index = starts[0]; index < last; index++)
        {
            if (text[index] == '\n')
            {
                starts.Add(index + 1);
            }
        }

        var changed = new StringBuilder(text);
        int offset = cursor.Offset;
        int anchor = cursor.Anchor;
        for (int line = starts.Count - 1; line >= 0; line--)
        {
            int start = starts[line];
            if (!back)
            {
                changed.Insert(start, "  ");
                offset += offset >= start ? 2 : 0;
                anchor += anchor >= start ? 2 : 0;
                continue;
            }

            int count = 0;
            if (start < text.Length && text[start] == '\t')
            {
                count = 1;
            }
            else
            {
                while (count < 2 && start + count < text.Length && text[start + count] == ' ')
                {
                    count++;
                }
            }

            changed.Remove(start, count);
            offset -= Math.Clamp(offset - start, 0, count);
            anchor -= Math.Clamp(anchor - start, 0, count);
        }

        string result = changed.ToString();
        if (result == text)
        {
            return false;
        }

        return Apply(Pad.With(block with { Content = result }), cursor with
        {
            Offset = Graphemes.Snap(result, offset),
            Anchor = Graphemes.Snap(result, anchor),
            Wanted = null,
        });
    }
}
