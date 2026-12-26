using Mdedit.Core.Editing;
using System.Text;

namespace Scratchpad.Core.Canvas;

/// <summary>Commands that write and delete text.</summary>
public sealed partial class PadEditor
{
    /// <summary>
    /// Typed text: inside a text at the caret, on the canvas a new text block, on a grid cell instead of its text. Elsewhere
    /// nothing, so that a stray key does not wipe out text.
    /// </summary>
    public bool Type(string text) => Write(text, Run.Typing);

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
        TextCursor text => Command(Run.Deleting, () => DeleteBack(text)),
        GridCursor cell => Command(Run.None, () => ClearCells(cell)),
        _ => false,
    };

    /// <summary>Deletes text, items with those under them, the text of grid cells, or a block.</summary>
    public bool Delete() => Cursor switch
    {
        TextCursor text => Command(Run.Deleting, () => DeleteForward(text)),
        ItemCursor item => Command(Run.None, () => RemoveItems(item)),
        GridCursor cell => Command(Run.None, () => ClearCells(cell)),
        OnBlockCursor on => Command(Run.None, () => RemoveBlock(on)),
        _ => false,
    };

    /// <summary>Ctrl+Backspace inside a text.</summary>
    public bool DeleteWordLeft() => Cursor is TextCursor text && Command(Run.Deleting, () =>
    {
        if (text.Offset != text.Anchor || text.Offset == 0)
        {
            return DeleteBack(text);
        }

        string old = TextOf(Find(text.Block)!, text.Place);
        int from = text.Source ? Graphemes.PreviousWord(old, text.Offset) : VisibleWord(text, false);
        return text.Source ? Splice(text, from, text.Offset, string.Empty) : ReplaceVisible(text, from, text.Offset, string.Empty);
    });

    /// <summary>Ctrl+Delete inside a text.</summary>
    public bool DeleteWordRight() => Cursor is TextCursor text && Command(Run.Deleting, () =>
    {
        string old = TextOf(Find(text.Block)!, text.Place);
        return text.Offset != text.Anchor || text.Offset == old.Length
            ? DeleteForward(text)
            : text.Source ? Splice(text, text.Offset, Graphemes.NextWord(old, text.Offset), string.Empty)
            : ReplaceVisible(text, text.Offset, VisibleWord(text, true), string.Empty);
    });

    /// <summary>A new line inside a text; in a text block it keeps the indentation.</summary>
    public bool NewLine() => Cursor is TextCursor text && Command(Run.None, () => BreakLine(text));

    /// <summary>
    /// The text to put on the clipboard, or null: the selected text inside, the items with 2 blanks for each level, the
    /// cells separated by tabs, or the source of the block without its place.
    /// </summary>
    public string? Copy()
    {
        switch (Cursor)
        {
            case TextCursor { } text when text.Offset != text.Anchor:
                return TextOf(Find(text.Block)!, text.Place)
                    [Math.Min(text.Offset, text.Anchor)..Math.Max(text.Offset, text.Anchor)];

            case ItemCursor item:
                var list = (ListBlock)Find(item.Block)!;
                (int first, int end) = Group(list, item.Item, item.Anchor);
                return string.Join('\n', list.Items.Skip(first).Take(end - first).Select(entry =>
                {
                    string indent = new(' ', 2 * entry.Level);
                    return indent + entry.Text.Replace("\n", "\n" + indent, StringComparison.Ordinal);
                }));

            case GridCursor cell:
                var grid = (GridBlock)Find(cell.Block)!;
                (int top, int bottom, int left, int right) = Selected(grid, cell);
                return string.Join('\n', Enumerable.Range(top, bottom - top + 1).Select(row =>
                    string.Join('\t', Enumerable.Range(left, right - left + 1).Select(column => Quoted(grid.Rows[row][column])))));

            case EdgeCursor or OnBlockCursor:
                return WithoutPlace(Find(((BlockBoundCursor)Cursor).Block)!);

            default:
                return null;
        }
    }

    /// <summary>Copies and then deletes, or empties the cells; null when nothing was cut.</summary>
    public string? Cut()
    {
        string? copy = Copy();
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

    /// <summary>Replaces <c>[from, to)</c> of the cursor's text and puts the caret after what was inserted.</summary>
    private bool Splice(TextCursor cursor, int from, int to, string inserted)
    {
        PadBlock block = Find(cursor.Block)!;
        string old = TextOf(block, cursor.Place);
        string text = string.Concat(old.AsSpan(0, from), inserted, old.AsSpan(to));

        // What was inserted or left can join its neighbours to one grapheme cluster.
        int caret = Graphemes.Snap(text, from + inserted.Length);
        return Apply(Pad.With(WithText(block, cursor.Place, text)), cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null });
    }

    private bool ReplaceVisible(TextCursor cursor, int from, int to, string inserted, bool paste = false)
    {
        if (from == to && inserted.Length == 0) return false;
        PadBlock block = Find(cursor.Block)!;
        string old = TextOf(block, cursor.Place);
        FormatSource source = _formatted.FormatSource(KindOf(cursor.Place), old);
        if (!paste && from == to && inserted.Length > 0 &&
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

    private (int Start, int End)? VisibleCharacter(TextCursor cursor, bool forward)
    {
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        Glyph[] glyphs = Body(Find(cursor.Block)!, cursor).Unit(cursor.Place).Rows.Rows
            .SelectMany(row => row.Glyphs).Where(glyph => glyph.Offset >= 0 && glyph.Offset < text.Length).ToArray();
        Glyph? found = forward ? glyphs.Cast<Glyph?>().FirstOrDefault(g => g!.Value.Offset >= cursor.Offset)
            : glyphs.Cast<Glyph?>().LastOrDefault(g => (g!.Value.SourceEnd >= 0 ? g.Value.SourceEnd : Graphemes.Next(text, g.Value.Offset)) <= cursor.Offset);
        return found is { } glyph ? (glyph.Offset, glyph.SourceEnd >= 0 ? glyph.SourceEnd : Graphemes.Next(text, glyph.Offset)) : null;
    }

    private int VisibleWord(TextCursor cursor, bool forward)
    {
        string text = TextOf(Find(cursor.Block)!, cursor.Place);
        Glyph[] glyphs = Body(Find(cursor.Block)!, cursor).Unit(cursor.Place).Rows.Rows.SelectMany(row => row.Glyphs)
            .Where(glyph => glyph.Offset >= 0 && glyph.Offset < text.Length).ToArray();
        var visible = new StringBuilder();
        var offsets = new List<int>();
        foreach (Glyph glyph in glyphs)
        {
            foreach (char c in glyph.Text)
            {
                visible.Append(c);
                offsets.Add(glyph.Offset);
            }
        }

        string shown = visible.ToString();
        int at = offsets.FindIndex(offset => offset >= cursor.Offset);
        if (at < 0) at = shown.Length;
        int target = forward ? Graphemes.NextWord(shown, at) : Graphemes.PreviousWord(shown, at);
        int result = target >= offsets.Count ? (glyphs.Length == 0 ? cursor.Offset : Graphemes.Next(text, glyphs[^1].Offset)) : offsets[target];
        if (forward && target >= offsets.Count)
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
        if (!cursor.Source && EditableText.At(_formatted.FormatSource(KindOf(cursor.Place), current),
                cursor.Offset, true, cursor.Editing)?.Backspace() is { Change: ViewEditResult.Replacement change } transaction)
        {
            return ApplyEditing(cursor, block, current, change, transaction.After);
        }
        if (!cursor.Source && cursor.Offset > 0 && current[cursor.Offset - 1] == '\n')
        {
            return Splice(cursor, cursor.Offset - 1, cursor.Offset, string.Empty);
        }

        if (!cursor.Source && VisibleCharacter(cursor, false) is { } previous)
        {
            return ReplaceVisible(cursor, previous.Start, previous.End, string.Empty);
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
        if (!cursor.Source && cursor.Offset < text.Length && text[cursor.Offset] == '\n')
        {
            return Splice(cursor, cursor.Offset, cursor.Offset + 1, string.Empty);
        }

        if (!cursor.Source && VisibleCharacter(cursor, true) is { } next)
        {
            return ReplaceVisible(cursor, next.Start, next.End, string.Empty);
        }

        if (cursor.Source && cursor.Offset < text.Length)
        {
            return Splice(cursor, cursor.Offset, Graphemes.Next(text, cursor.Offset), string.Empty);
        }

        return block is ListBlock list && cursor.Place.Row < list.Items.Length - 1 && JoinItems(cursor, cursor.Place.Row);
    }

    private bool BreakLine(TextCursor cursor)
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

        return Splice(cursor, from, Math.Max(cursor.Offset, cursor.Anchor), inserted);
    }

    private bool EnterInside(TextCursor cursor) => cursor.Place.Kind switch
    {
        TextPlaceKind.Whole => BreakLine(cursor),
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
