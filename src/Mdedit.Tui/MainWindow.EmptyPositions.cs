using System.Text.RegularExpressions;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private ViewEditResult.Pending? _emptyPosition;
    private int _prefixOffset;

    // Only a position that the layout has no stop for needs transient state: a new block that no
    // line holds yet, or a space that is not drawn. Blank lines, empty items and quote lines are
    // ordinary source positions supplied by the editable layout.
    private void ActivateEmptyPosition(int sourceOffset, string display = "", PendingPlacement placement = PendingPlacement.Inline)
    {
        if (_view.BlankCaret == sourceOffset) return;
        _prefixOffset = sourceOffset;
        _emptyPosition = new ViewEditResult.Pending(_view.CursorOffset, string.Empty, placement, display);
        _view.SetPending(_emptyPosition);
    }

    private bool HasPendingPrefix => _emptyPosition != null && ReferenceEquals(_view.Pending, _emptyPosition);
    private int? EmptyOffset => HasPendingPrefix ? _prefixOffset : _view.BlankCaret;
    private bool HasEmptyPosition => EmptyOffset.HasValue;

    private Match? EmptyPrefix(int at) => AsciidocStructure.EmptyPrefix(_view.Document.Text, at, IsAsciidoc);

    private void DeleteEmptyPrefix(int at, Match prefix, bool backward)
    {
        if (AsciidocStructure.EmptyRemoval(_view.Document.Text, at, prefix, backward, IsAsciidoc) is not var (start, end)) return;
        RemoveLines(start, end, backward);
    }

    // Removes what is left of a line or its break. In AsciiDoc the lines that are left stay what they are.
    private void RemoveLines(int start, int end, bool backward)
    {
        ViewEditResult.Replacement edit = IsAsciidoc
            ? AsciidocStructure.Remove(_view.Document, start, end).ChangeOf(_view.Document.Text)
            : new(start, end - start, string.Empty, start);
        ApplyViewEdit(edit, backward ? RunKind.Backspace : RunKind.Delete, null, false);
        EndRun();
    }

    private void ExtendBlank(int at)
    {
        string newline = _editor.LineBreak;
        if (HardBreakBefore(_view.Document.Text, at) is not null) newline += newline;
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, newline, at + newline.Length), RunKind.Structure, null, false);
        EndRun();
    }

    private int? HardBreakBefore(string text, int offset) => AsciidocStructure.HardBreakBefore(text, offset, IsAsciidoc);

    // An extra line left between two paragraphs by repeated Enter can have
    // only one newline on its right. Filling it must not merge the next block.
    // A line after a hard break, an empty item or a quote line needs that only
    // when the next block would join it.
    private ViewEditResult.Replacement SeparateFollowingParagraph(ViewEditResult.Replacement edit)
    {
        if (edit.Length != 0 || edit.Start != _view.BlankCaret || edit.Text.EndsWith('\n'))
            return edit;
        string text = _view.Document.Text;
        int next = AsciidocStructure.AfterBreak(text, edit.Start);
        if (next == edit.Start || next == text.Length || AsciidocStructure.AfterBreak(text, next) != next)
            return edit;
        string line = text[(edit.Start == 0 ? 0 : text.LastIndexOf('\n', edit.Start - 1) + 1)..edit.Start];
        if ((!string.IsNullOrWhiteSpace(line) || HardBreakBefore(text, edit.Start) is not null) &&
                KeepsApart(text.Insert(edit.Start, edit.Text), edit.Start, next + edit.Text.Length))
            return edit;
        // In a quote the line added is a quote line.
        return edit with { Text = edit.Text + text[edit.Start..next] + AsciidocStructure.QuoteOf(line, IsAsciidoc) };
    }

    private bool KeepsApart(string text, int at, int next) =>
        !_syntax.Parse(text).Blocks.Any(b => b.Start <= at && next <= b.End);

    // The {empty} that keeps a typed leading space visible goes with that space.
    private ViewEditResult.Replacement DropSpaceProtection(ViewEditResult.Replacement edit)
    {
        const string empty = "{empty}";
        string text = _view.Document.Text;
        int start = edit.Start - empty.Length, end = edit.Start + edit.Length;
        if (!IsAsciidoc || edit.Text.Length != 0 || edit.Length == 0 || start < 0 || text[edit.Start] != ' ' ||
            !text.AsSpan(0, edit.Start).EndsWith(empty) || start > 0 && text[start - 1] != '\n' ||
            end < text.Length && text[end] == ' ' || !_fragments.CanSimplify(start, empty.Length))
            return edit;
        string without = text.Remove(start, end - start);
        bool blank = start == without.Length || without[start] is '\r' or '\n';
        if (!blank && !Reading(without).SequenceEqual(Reading(text.Remove(edit.Start, edit.Length)))) return edit;
        return new(start, end - start, "", start);
    }

    private IEnumerable<(BlockKind, string)> Reading(string text) => _syntax.Parse(text).Blocks.Select(b =>
        (b.Kind, string.Concat(b.Runs.SelectMany(r => r.Cells).Where(c => c.IsMapped).Select(c => c.Text)).Trim()));

    // A leading space would turn the line into a literal block. It stays a space of a paragraph behind a generated {empty}.
    private bool TryTypeAfterLeadingSpace(string typed)
    {
        if (_view.SelectionRange != null) return false;
        const string empty = "{empty}";
        string text = _view.Document.Text;
        int at = typed == " " ? AsciidocEditing.OutsideOpening(FormattedSource, AsciidocCaret) : AsciidocCaret;
        int line = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;
        string typedText = text.Insert(at, typed);
        if (line >= typedText.Length || typedText[line] != ' ') return false;
        bool Literal(RenderDocument doc) => doc.Blocks.Any(b => b.Kind == BlockKind.Code && b.Start <= line && line <= b.End);
        if (Literal(_view.Document) || !Literal(_syntax.Parse(typedText))) return false;
        var plan = AsciidocEditing.Replace(FormatSource.Of(_syntax, text.Insert(line, empty)), at + empty.Length,
            at + empty.Length, typed, TypingStateCurrent() ? _asciidocStyle : null);
        WriteAsciidoc(plan with { Insertions = [(line, empty, SourceOrigin.Generated), .. plan.Insertions] },
            RunKind.Typing, typed == " ");
        return true;
    }

    private void DeleteBlank(int at, bool backward)
    {
        string text = _view.Document.Text;
        int start = at, end = at;
        // A hard break goes with its marker and its new line's prefix.
        if (backward && HardBreakBefore(text, at) is int marker) start = marker;
        else if (backward && at > 0 && text[at - 1] == ' ') start--;
        else if (!backward && at < text.Length && text[at] == ' ') end++;
        else if (backward)
        {
            start = AsciidocStructure.BeforeBreak(text, at);
            int previous = AsciidocStructure.BeforeBreak(text, start);
            // The first empty paragraph owns its separator. Further empty lines
            // each own one line ending.
            if (previous < start && previous > 0 &&
                     (AsciidocStructure.BeforeBreak(text, previous) == previous || HardBreakBefore(text, previous) is not null))
            {
                int following = AsciidocStructure.AfterBreak(text, at);
                if (following == text.Length || AsciidocStructure.AfterBreak(text, following) != following) start = previous;
            }
        }
        else
        {
            end = AsciidocStructure.AfterBreak(text, at);
            int next = AsciidocStructure.AfterBreak(text, end);
            if (next > end && AsciidocStructure.AfterBreak(text, next) == next) end = next;
        }

        if (start == end) return;
        RemoveLines(start, end, backward);
    }

    private bool TryTypeAtEmptyPosition(string typed)
    {
        // Removing the last text of a heading or item leaves a prefix for ViewEdit.Insert.
        if (!HasEmptyPosition && (_view.Pending is not null || _view.Document.Blocks.Length != 0)) return false;
        if (TypingIndicator.Length > 0) return TryTypeMarkdown(typed, EmptyOffset);
        int at = EmptyOffset ?? _view.Document.Text.Length;
        string source = _view.Document.Text;
        int line = at == 0 ? 0 : source.LastIndexOf('\n', at - 1) + 1;
        string escaped = ViewEdit.EscapeEmpty(typed, source[line..at]);
        EditHistory? shared = SharedGroup(RunKind.Typing, breaksWord: typed != " ");
        _view.SetPending(null);
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, escaped, at + escaped.Length), RunKind.Typing, shared, typed == " ");
        if (typed == " " || _view.Document.Blocks.Length == 0)
            ActivateEmptyPosition(at + escaped.Length, typed == " " ? " " : "");
        return true;
    }

    private static bool IsParagraphSeparator(string value) =>
        value is "\n\n" or "\r\n\r\n" or "\n\n{empty}" or "\r\n\r\n{empty}";

    // What the last key, an Enter, Shift+Enter or a letter typed into syntax, left and what it found: Backspace right after
    // it takes it back, whatever the key had to write or what deleting would now make of what is left.
    private (string Text, int Caret, string Before, int BeforeCaret)? _reversible;

    private bool TryTakeBack((string Text, int Caret, string Before, int BeforeCaret)? last)
    {
        if (last is not var (text, caret, before, at) || _view.SelectionRange != null || _view.Document.Text != text ||
            _view.InsertionOffset != caret) return false;
        _view.SetPending(null);
        ApplyViewEdit(new AsciidocPlan(before, at).ChangeOf(text), RunKind.Backspace, null, false);
        EndRun();
        return true;
    }

    // Undo the structural separator at the beginning of the right paragraph.
    // Only remove a protective AsciiDoc prefix if this editor generated it.
    private bool TryJoinSplit()
    {
        if (_view.SelectionRange != null || HasEmptyPosition || _view.Pending != null || _view.CursorOnFoldedHead)
            return false;
        string text = _view.Document.Text;
        int at = _view.InsertionOffset;
        int line = at;
        const string empty = "{empty}";
        if (IsAsciidoc && text.AsSpan(0, at).EndsWith(empty)) line -= empty.Length;
        int previous = AsciidocStructure.BeforeBreak(text, line);
        if (previous == line) return false;
        int start = AsciidocStructure.BeforeBreak(text, previous);
        if (start == previous || !_fragments.CanSimplify(start, at - start)) return false;
        if (!IsParagraphSeparator(text[start..at])) return false;
        ApplyViewEdit(new ViewEditResult.Replacement(start, at - start, "", start), RunKind.Structure, null, false);
        EndRun();
        return true;
    }

    private bool EnterAtEmptyPosition()
    {
        if (!HasEmptyPosition && _view.Document.Blocks.Length != 0)
        {
            int offset = _view.InsertionOffset;
            if (!_view.IsEditableWhitespaceOffset(offset - 1) || !_view.CursorAtLineEdge(start: false)) return false;
            string separator = _editor.LineBreak + _editor.LineBreak;
            ApplyViewEdit(new ViewEditResult.Replacement(offset, 0, separator, offset + separator.Length),
                RunKind.ParagraphSplit, null, false);
            EndRun();
            return true;
        }
        if (!HasPendingPrefix && _view.BlankCaret is { } blank && EmptyPrefix(blank) == null)
        {
            ExtendBlank(blank);
            return true;
        }
        string source = _view.Document.Text;
        int at = EmptyOffset ?? source.Length;
        string newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        // A list ends in the quote that holds it; a quote line with no marker ends the quote.
        Match? prefix = EmptyPrefix(at);
        int start = at, caret;
        string insertion = newline;
        if (prefix != null)
        {
            bool quoted = prefix.Groups["quote"].Length > 0 && prefix.Groups["marker"].Success;
            string quote = prefix.Groups["quote"].Value;
            start = at - prefix.Length + (quoted ? quote.Length + 1 : 0);
            insertion = quoted ? newline + quote + " " : (quote.Length == 0 ? prefix.Groups["indent"].Value : "") + newline;
        }
        caret = start + insertion.Length;
        // The empty paragraph that ends a list stays apart from what follows as well.
        int next = AsciidocStructure.AfterBreak(source, at);
        if (prefix is { } item && item.Groups["marker"].Success && next > at && next < source.Length && AsciidocStructure.AfterBreak(source, next) == next)
        {
            int end = source.IndexOf('\n', next);
            if (source.AsSpan(next, (end < 0 ? source.Length : end) - next).IndexOfAnyExcept(" \t\r>") >= 0)
                insertion += newline + item.Groups["quote"].Value;
        }
        _view.SetPending(null);
        ApplyViewEdit(new ViewEditResult.Replacement(start, at - start, insertion, caret), RunKind.Structure, null, false);
        ActivateEmptyPosition(caret, placement: _view.Document.Blocks.Length == 0 ? PendingPlacement.Inline : PendingPlacement.Below);
        return true;
    }

    private void HardBreakInView()
    {
        if (RefusedOnFoldedHead() || _view.SelectionRange is not null) return;
        // An empty document is one blank line, though it has no stop for it.
        if ((_view.Document.Blocks.IsEmpty ? 0 : _view.BlankCaret) is { } blank && EmptyPrefix(blank) == null)
        {
            ExtendBlank(blank);
            return;
        }
        int at = EmptyOffset ?? _view.InsertionOffset;
        if (_view.Document.Blocks.Any(b => b.Kind == BlockKind.Table && b.Start <= at && at <= b.End)) return;
        // A code line breaks as Enter breaks it, and so does a heading, which holds one line.
        if (_view.Document.Blocks.Any(b => b.Kind is BlockKind.Code or BlockKind.Heading && b.Start <= at && at <= b.End))
        {
            EnterInView();
            return;
        }
        var result = ViewEdit.HardBreak(_view.Document, at);
        _view.SetPending(null);
        EndRun();
        ApplyViewEdit(result, RunKind.Structure, null, false);
        EndRun();
    }
}
