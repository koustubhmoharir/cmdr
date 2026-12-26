using System.Text.RegularExpressions;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private ViewEditResult.Pending? _emptyPosition;
    private int _prefixOffset;

    // Only an unfinished prefix or an unrendered inline space needs transient state.
    // Blank paragraphs are ordinary source positions supplied by the editable layout.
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

    private void ExtendBlank(int at)
    {
        string newline = _editor.LineBreak;
        if (FollowsHardBreak(_view.Document.Text, at)) newline += newline;
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, newline, at + newline.Length), RunKind.Structure, null, false);
        EndRun();
    }

    private static int BeforeBreak(string text, int offset) =>
        offset == 0 || text[offset - 1] != '\n' ? offset :
        offset >= 2 && text[offset - 2] == '\r' ? offset - 2 : offset - 1;

    private static int AfterBreak(string text, int offset) =>
        text.AsSpan(offset).StartsWith("\r\n") ? offset + 2 :
        offset < text.Length && text[offset] == '\n' ? offset + 1 : offset;

    private bool FollowsHardBreak(string text, int offset)
    {
        int before = BeforeBreak(text, offset);
        if (before == offset) return false;
        if (IsAsciidoc) return before >= 2 && text.AsSpan(before - 2, 2).SequenceEqual(" +");
        int slash = before;
        while (slash > 0 && text[slash - 1] == '\\') slash--;
        return (before - slash) % 2 == 1;
    }

    // An extra line left between two paragraphs by repeated Enter can have
    // only one newline on its right. Filling it must not merge the next block.
    private ViewEditResult.Replacement SeparateFollowingParagraph(ViewEditResult.Replacement edit)
    {
        if (edit.Length != 0 || edit.Start != _view.BlankCaret || edit.Text.Length == 0 || edit.Text.EndsWith('\n'))
            return edit;
        string text = _view.Document.Text;
        int next = AfterBreak(text, edit.Start);
        if (next == edit.Start || next == text.Length || AfterBreak(text, next) != next)
            return edit;
        return edit with { Text = edit.Text + text[edit.Start..next] };
    }

    private void DeleteBlank(int at, bool backward)
    {
        string text = _view.Document.Text;
        int start = at, end = at;
        if (backward && at > 0 && text[at - 1] == ' ') start--;
        else if (!backward && at < text.Length && text[at] == ' ') end++;
        else if (backward)
        {
            start = BeforeBreak(text, at);
            int previous = BeforeBreak(text, start);
            // The first empty paragraph owns its separator. Further empty lines
            // each own one line ending. A hard break owns its explicit marker.
            if (FollowsHardBreak(text, at))
                start -= IsAsciidoc ? 2 : 1;
            else if (previous < start && previous > 0 &&
                     (BeforeBreak(text, previous) == previous || FollowsHardBreak(text, previous)))
            {
                int following = AfterBreak(text, at);
                if (following == text.Length || AfterBreak(text, following) != following) start = previous;
            }
        }
        else
        {
            end = AfterBreak(text, at);
            int next = AfterBreak(text, end);
            if (next > end && AfterBreak(text, next) == next) end = next;
        }

        if (start == end) return;
        ApplyViewEdit(new ViewEditResult.Replacement(start, end - start, string.Empty, start),
            backward ? RunKind.Backspace : RunKind.Delete, null, false);
        EndRun();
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
        int previous = BeforeBreak(text, line);
        if (previous == line) return false;
        int start = BeforeBreak(text, previous);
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
        if (!HasPendingPrefix && _view.BlankCaret is { } blank)
        {
            ExtendBlank(blank);
            return true;
        }
        string source = _view.Document.Text;
        int at = EmptyOffset ?? source.Length;
        int line = at == 0 ? 0 : source.LastIndexOf('\n', at - 1) + 1;
        string prefix = source[line..at];
        string newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Match marker = Regex.Match(prefix, @"^([ \t]*)(?:[-+*]|\d{1,9}[.)]|>)[ \t]+$");
        int start = marker.Success ? line : at;
        int length = marker.Success ? at - line : 0;
        string insertion = marker.Success ? marker.Groups[1].Value + newline : newline;
        _view.SetPending(null);
        ApplyViewEdit(new ViewEditResult.Replacement(start, length, insertion, start + insertion.Length), RunKind.Structure, null, false);
        ActivateEmptyPosition(start + insertion.Length, placement: _view.Document.Blocks.Length == 0 ? PendingPlacement.Inline : PendingPlacement.Below);
        return true;
    }

    private void HardBreakInView()
    {
        if (RefusedOnFoldedHead() || _view.SelectionRange is not null) return;
        if (_view.BlankCaret is { } blank)
        {
            ExtendBlank(blank);
            return;
        }
        int at = EmptyOffset ?? _view.InsertionOffset;
        string text = _view.Document.Text;
        if (_view.Document.Blocks.Any(b => b.Kind == BlockKind.Table && b.Start <= at && at <= b.End)) return;
        if (_view.Document.Blocks.Any(b => b.Kind == BlockKind.Code && b.Start <= at && at <= b.End))
        {
            EnterInView();
            return;
        }
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        _view.SetPending(null);
        EndRun();
        int lineEnd = text.IndexOf('\n', at);
        if (lineEnd < 0) lineEnd = text.Length;
        if (lineEnd > at && text[lineEnd - 1] == '\r') lineEnd--;
        string marker;
        if (IsAsciidoc) marker = " +";
        else if (at < lineEnd) marker = "  ";
        else
        {
            int slash = at;
            while (slash > 0 && text[slash - 1] == '\\') slash--;
            marker = (at - slash) % 2 == 0 ? "\\" : "\\\\";
        }
        string insertion = marker + newline;
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, insertion, at + insertion.Length), RunKind.Structure, null, false);
        EndRun();
    }

}
