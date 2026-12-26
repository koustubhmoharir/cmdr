using System.Text.RegularExpressions;
using Mdedit.Core.Editing;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private ViewEditResult.Pending? _emptyPosition;
    private int _emptySourceOffset;
    private int? _emptySeparatorStart;

    private void ActivateEmptyPosition(int sourceOffset, string display = "", PendingPlacement placement = PendingPlacement.Inline,
        int? separatorStart = null)
    {
        _emptySourceOffset = sourceOffset;
        _emptySeparatorStart = separatorStart;
        _emptyPosition = new ViewEditResult.Pending(_view.CursorOffset, string.Empty, placement, display);
        _view.SetPending(_emptyPosition);
    }

    private bool HasEmptyPosition => _emptyPosition is not null && ReferenceEquals(_view.Pending, _emptyPosition);

    // The parser skips a blank paragraph. Render at the preceding block's end so the
    // temporary row is below it, but type and switch to source after the new separator.
    private void InsertEmptyParagraph(int start, string separator)
    {
        ApplyViewEdit(new ViewEditResult.Replacement(start, 0, separator, start), RunKind.Structure, null, false);
        ActivateEmptyPosition(start + separator.Length, placement: PendingPlacement.Below, separatorStart: start);
        EndRun();
    }

    private bool TryTypeAtEmptyPosition(string typed)
    {
        // Removing the last text of a heading or item leaves a prefix for ViewEdit.Insert.
        if (!HasEmptyPosition && (_view.Pending is not null || _view.Document.Blocks.Length != 0)) return false;
        if (TypingIndicator.Length > 0) return HasEmptyPosition ? TryTypeMarkdown(typed, _emptySourceOffset) : TryTypeMarkdown(typed);
        int at = HasEmptyPosition ? _emptySourceOffset : _view.Document.Text.Length;
        string source = _view.Document.Text;
        int line = at == 0 ? 0 : source.LastIndexOf('\n', at - 1) + 1;
        string escaped = ViewEdit.EscapeEmpty(typed, source[line..at]);
        object? shared = SharedGroup(RunKind.Typing, breaksWord: typed != " ");
        _view.SetPending(null);
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, escaped, at + escaped.Length), RunKind.Typing, shared, typed == " ");
        if (typed == " " || _view.Document.Blocks.Length == 0)
            ActivateEmptyPosition(at + escaped.Length, typed == " " ? " " : "");
        return true;
    }

    private bool EnterAtEmptyPosition()
    {
        if (!HasEmptyPosition && _view.Document.Blocks.Length != 0) return false;
        string source = _view.Document.Text;
        int at = HasEmptyPosition ? _emptySourceOffset : source.Length;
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
        int at = HasEmptyPosition ? _emptySourceOffset : _view.InsertionOffset;
        string text = _view.Document.Text;
        if (_view.Document.Blocks.Any(b => b.Kind == Mdedit.Core.Render.BlockKind.Table && b.Start <= at && at <= b.End)) return;
        if (_view.Document.Blocks.Any(b => b.Kind == Mdedit.Core.Render.BlockKind.Code && b.Start <= at && at <= b.End))
        {
            EnterInView();
            return;
        }
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        _view.SetPending(null);
        EndRun();
        ApplyViewEdit(new ViewEditResult.Replacement(at, 0, "  " + newline, at + 2 + newline.Length), RunKind.Structure, null, false);
        if (at == text.Length || text[at] is '\r' or '\n')
            ActivateEmptyPosition(at + 2 + newline.Length, placement: PendingPlacement.Below);
        EndRun();
    }

}
