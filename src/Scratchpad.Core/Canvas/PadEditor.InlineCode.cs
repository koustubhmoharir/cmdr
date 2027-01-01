using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>Inline code, written as mdedit writes it (see <see cref="InlineCode"/>).</summary>
public sealed partial class PadEditor
{
    private static readonly IDocumentSyntax CodeSyntax = AsciidocSyntax.Instance;

    /// <summary>
    /// Writes inline code over the selection of a text, or over the whole text of each selected item or cell that has text. One step
    /// for all of them. A text that is inline code already stays as it is; any other refusal stops the rest and changes nothing.
    /// </summary>
    /// <returns>The message when nothing could be done, or null.</returns>
    public string? WriteInlineCode()
    {
        switch (Cursor)
        {
            case TextCursor text when text.Offset != text.Anchor:
            {
                string old = TextOf(Find(text.Block)!, text.Place);
                int start = Math.Min(text.Offset, text.Anchor);
                int end = Math.Max(text.Offset, text.Anchor);
                FormattedText.CodeText code = _formatted.Code(KindOf(text.Place), old);
                ViewEditResult result = code.Write(document => text.Source
                    ? InlineCode.Replace(CodeSyntax, document, code.Offset(start), code.Offset(end), old[start..end])
                    : SelectedCode(document, code.Offset(start), code.Offset(end)));
                return WriteChange(text, result);
            }

            case ItemCursor item:
            {
                int first = Math.Min(item.Item, item.Anchor);
                int last = Math.Max(item.Item, item.Anchor);
                return CodeWhole(item, Enumerable.Range(first, last - first + 1).Select(TextPlace.Item));
            }

            case GridCursor cell:
            {
                (int top, int bottom, int left, int right) = Selected((GridBlock)Find(cell.Block)!, cell);
                return CodeWhole(
                    cell,
                    Enumerable.Range(top, bottom - top + 1).SelectMany(row => Enumerable.Range(left, right - left + 1).Select(column => TextPlace.Cell(row, column))));
            }

            default:
                return InlineFormatter.NothingToFormat;
        }
    }

    /// <summary>The inline code that the caret is in, as the text it shows; null when it is not in code, or a text has a selection.</summary>
    public string? InlineCodeAtCaret()
    {
        if (Cursor is not TextCursor text || text.Offset != text.Anchor)
        {
            return null;
        }

        FormattedText.CodeText code = _formatted.Code(KindOf(text.Place), TextOf(Find(text.Block)!, text.Place));
        return InlineCode.At(code.Document, code.Offset(text.Offset), inView: !text.Source)?.Text;
    }

    /// <summary>
    /// Writes inline code at the caret of a text, with no selection: over the code the caret is in, else inserted at the caret. Spaces that
    /// are typed stay.
    /// </summary>
    /// <param name="code">The text the code shows.</param>
    /// <returns>The message when nothing could be done, or null.</returns>
    public string? WriteInlineCodeAtCaret(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (Cursor is not TextCursor text || text.Offset != text.Anchor)
        {
            return InlineFormatter.NothingToFormat;
        }

        bool view = !text.Source;
        string old = TextOf(Find(text.Block)!, text.Place);
        FormattedText.CodeText written = _formatted.Code(KindOf(text.Place), old);
        ViewEditResult result = written.Write(document =>
        {
            int at = written.Offset(text.Offset);
            if (InlineCode.At(document, at, inView: view) is { } found)
            {
                return InlineCode.Replace(CodeSyntax, document, found.Start, found.End, code);
            }

            // In an empty text, and after a space, the code is written where it is typed, as mdedit does at its editable blanks.
            bool plain = !view || old.Length == 0 || text.Offset > 0 && old[text.Offset - 1] == ' ';
            return plain
                ? InlineCode.Replace(CodeSyntax, document, at, at, code)
                : InlineCode.ViewInsert(CodeSyntax, document, at, code);
        });
        return WriteChange(text, result);
    }

    /// <summary>The code over a selection of a text's rendered view, with the range of the source that it covers.</summary>
    private static ViewEditResult SelectedCode(RenderDocument document, int start, int end)
    {
        InlineCodeTarget target = InlineCode.ViewSelection(document, start, end);
        return target.Refusal is { } message
            ? new ViewEditResult.Refusal(message)
            : InlineCode.Replace(CodeSyntax, document, target.Start, target.End, target.Text);
    }

    /// <summary>The whole text of each place that has text, as one step. A text that is inline code already is left as it is.</summary>
    private string? CodeWhole(ContentCursor cursor, IEnumerable<TextPlace> places)
    {
        PadBlock block = Find(cursor.Block)!;
        PadBlock changed = block;
        bool any = false;
        foreach (TextPlace place in places)
        {
            string old = TextOf(block, place);
            if (string.IsNullOrWhiteSpace(old))
            {
                continue;
            }

            any = true;
            FormattedText.CodeText code = _formatted.Code(KindOf(place), old);
            ViewEditResult result = code.Write(document => SelectedCode(document, code.Offset(0), code.Offset(old.Length)));
            switch (result)
            {
                case ViewEditResult.Refusal { Message: InlineCode.AlreadyCode }:
                    continue;

                case ViewEditResult.Refusal refusal:
                    return refusal.Message;

                case ViewEditResult.Replacement edit:
                    string text = old.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
                    if (text != old)
                    {
                        changed = WithText(changed, place, text);
                    }

                    break;
            }
        }

        if (!any)
        {
            return InlineFormatter.NothingToFormat;
        }

        return ReferenceEquals(changed, block) || Command(Run.None, () => Apply(Pad.With(changed), cursor)) ? null : TooLarge;
    }

    /// <summary>
    /// Puts a written change of the cursor's text into the pad as one step. The caret goes after the code, with nothing selected, so that
    /// the next typed character is plain text.
    /// </summary>
    /// <param name="cursor">The cursor in the text.</param>
    /// <param name="result">The change, or a refusal.</param>
    /// <returns>The message when nothing could be done, or null.</returns>
    private string? WriteChange(TextCursor cursor, ViewEditResult result)
    {
        if (result is ViewEditResult.Refusal refusal)
        {
            return refusal.Message.Length == 0 ? null : refusal.Message;
        }

        var edit = (ViewEditResult.Replacement)result;
        PadBlock block = Find(cursor.Block)!;
        string old = TextOf(block, cursor.Place);
        string text = old.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.Text);
        int caret = Graphemes.Snap(text, Math.Min(edit.Caret, text.Length));
        TextCursor placed = cursor with { Offset = caret, Anchor = caret, Wanted = null, Editing = null };
        bool done = Command(Run.None, () => Apply(text == old ? Pad : Pad.With(WithText(block, cursor.Place, text)), placed));
        if (done)
        {
            _typingStyle = null;
        }

        return done ? null : TooLarge;
    }
}
