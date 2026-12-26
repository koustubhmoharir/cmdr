using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private bool? _typingBold;
    private bool? _typingItalic;
    private RenderDocument? _typingDocument;
    private int _typingOffset;

    internal string TypingIndicator => TypingStateCurrent()
        ? string.Join(" ", new[] { _typingBold == true ? "Bold" : null, _typingItalic == true ? "Italic" : null, _asciidocStyle?.Color }.Where(x => x is not null))
        : string.Empty;

    private void ResetTypingFormat()
    {
        _asciidocStyle = null;
        _typingDocument = null;
        _typingBold = null;
        _typingItalic = null;
    }

    private bool TypingStateCurrent() => ReferenceEquals(_typingDocument, _view.Document) && _typingOffset == _view.InsertionOffset;

    private void ToggleTypingFormat(InlineFormat format)
    {
        int at = _view.InsertionOffset;
        if (!TypingStateCurrent())
        {
            _typingBold = _view.Leaf?.HasFormat(InlineSpanKind.Strong) ?? ActiveTypingFormat(InlineSpanKind.Strong, at);
            _typingItalic = _view.Leaf?.HasFormat(InlineSpanKind.Emphasis) ?? ActiveTypingFormat(InlineSpanKind.Emphasis, at);
        }
        _view.Leaf = null;
        if (format.Kind == InlineFormatKind.Bold) _typingBold = !_typingBold;
        else _typingItalic = !_typingItalic;
        _typingDocument = _view.Document;
        _typingOffset = at;
        EndRun();
        ShowStatus();
    }

    private bool ActiveTypingFormat(InlineSpanKind kind, int at) => _view.Document.Blocks.Any(block =>
        block.Start <= at && at <= block.End && block.InlineSpans.Any(span => span.Kind == kind && block.Start + span.InnerStart <= at && at <= block.Start + span.InnerEnd));

    private bool CanPlanTyping()
    {
        if (!_view.EditableFormatted || _view.Pending is not null) return false;
        int at = _view.InsertionOffset;
        var block = _view.Document.Blocks.FirstOrDefault(b => b.Start <= at && at <= b.End);
        return block is null
            ? _view.Document.Blocks.Length == 0 || _view.IsEditableWhitespaceOffset(at) || _view.IsEditableWhitespaceOffset(at - 1)
            : block.Kind is BlockKind.Paragraph or BlockKind.Heading;
    }

    private bool TryTypeMarkdown(string typed, int? emptyOffset = null)
    {
        if (emptyOffset is null && !CanPlanTyping()) return false;
        int at = emptyOffset ?? _view.InsertionOffset;
        bool stateCurrent = TypingStateCurrent();
        if (emptyOffset is not null) _view.SetPending(null);
        if (stateCurrent && (_typingBold is not null || _typingItalic is not null))
        {
            bool activeBold = ActiveTypingFormat(InlineSpanKind.Strong, at);
            bool activeItalic = ActiveTypingFormat(InlineSpanKind.Emphasis, at);
            if (TryInsertOutsideDisabledSpan(typed, at)) return true;
            // At the end of a span, stepping past its closing marker disables it.
            if ((_typingBold == false && activeBold) || (_typingItalic == false && activeItalic))
            {
                var span = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
                    .Where(x => x.Block.Start + x.Span.InnerEnd == at &&
                        (x.Span.Kind == InlineSpanKind.Strong && _typingBold == false || x.Span.Kind == InlineSpanKind.Emphasis && _typingItalic == false))
                    .OrderByDescending(x => x.Span.OuterEnd).FirstOrDefault();
                if (span.Span is not null)
                {
                    at = span.Block.Start + span.Span.OuterEnd;
                    activeBold = ActiveTypingFormat(InlineSpanKind.Strong, at);
                    activeItalic = ActiveTypingFormat(InlineSpanKind.Emphasis, at);
                }
            }
            string marks = (_typingBold == true && !activeBold ? "**" : "") + (_typingItalic == true && !activeItalic ? "*" : "");
            if (marks.Length > 0 && !string.IsNullOrWhiteSpace(typed))
            {
                var literal = MarkdownTyping.Plan(_view.Document, at, typed, preserveAdjacent: false).Literal;
                string close = new string(marks.Reverse().ToArray());
                var edit = new ViewEditResult.Replacement(at, 0, marks + literal.Text + close, at + marks.Length + literal.Text.Length);
                var source = _fragments.Replace(at, 0, marks, SourceOrigin.Generated)
                    .Replace(at + marks.Length, 0, literal.Text, SourceOrigin.Authored)
                    .Replace(edit.Caret, 0, close, SourceOrigin.Generated);
                WriteReplacement(edit, RunKind.Typing, shared: null, typedSpace: false, projection: source);
                _typingDocument = _view.Document;
                _typingOffset = _view.InsertionOffset;
                return true;
            }
        }
        if (typed == " ")
        {
            var ending = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
                .Where(x => x.Block.Start + x.Span.InnerEnd == at && x.Span.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis)
                .OrderByDescending(x => x.Block.Start + x.Span.OuterEnd).FirstOrDefault();
            if (ending.Span is not null) at = ending.Block.Start + ending.Span.OuterEnd;
            else
            {
                var starting = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
                    .Where(x => x.Block.Start + x.Span.InnerStart == at && x.Span.Kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis)
                    .OrderBy(x => x.Block.Start + x.Span.OuterStart).FirstOrDefault();
                if (starting.Span is not null) at = starting.Block.Start + starting.Span.OuterStart;
            }
        }
        var plan = MarkdownTyping.Plan(_view.Document, at, typed);
        WriteTypingPlan(plan, SharedGroup(RunKind.Typing, breaksWord: typed != " "), typed == " ");
        if (stateCurrent)
        {
            _typingDocument = _view.Document;
            _typingOffset = _view.InsertionOffset;
        }
        else ResetTypingFormat();
        ShowStatus();
        return true;
    }

    private bool TryInsertOutsideDisabledSpan(string typed, int at)
    {
        var disabled = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
            .Where(x => (x.Span.Kind == InlineSpanKind.Strong && _typingBold == false ||
                         x.Span.Kind == InlineSpanKind.Emphasis && _typingItalic == false) &&
                        x.Block.Start + x.Span.InnerStart <= at && at < x.Block.Start + x.Span.InnerEnd)
            .OrderByDescending(x => x.Span.OuterEnd - x.Span.OuterStart).FirstOrDefault();
        if (disabled.Span is null) return false;
        int innerStart = disabled.Block.Start + disabled.Span.InnerStart;
        int outerStart = disabled.Block.Start + disabled.Span.OuterStart;
        string source = _view.Document.Text;
        string literal = MarkdownTyping.Plan(_view.Document, at, typed, preserveAdjacent: false).Literal.Text;
        int start = at == innerStart ? outerStart : at;
        string close = "";
        string open = "";
        string preservedOpen = "";
        string preservedClose = "";
        if (at != innerStart)
        {
            var spans = disabled.Block.InlineSpans
                .Where(span => span.OuterStart >= disabled.Span.OuterStart && span.OuterEnd <= disabled.Span.OuterEnd &&
                    disabled.Block.Start + span.InnerStart < at && at < disabled.Block.Start + span.InnerEnd)
                .OrderBy(span => span.OuterStart).ToArray();
            foreach (var span in spans)
            {
                string opening = source[(disabled.Block.Start + span.OuterStart)..(disabled.Block.Start + span.InnerStart)];
                string closing = source[(disabled.Block.Start + span.InnerEnd)..(disabled.Block.Start + span.OuterEnd)];
                open += opening;
                close = closing + close;
                bool keep = span.Kind == InlineSpanKind.Strong && _typingBold == true || span.Kind == InlineSpanKind.Emphasis && _typingItalic == true;
                if (keep)
                {
                    preservedOpen += opening;
                    preservedClose = closing + preservedClose;
                }
            }
        }
        string inserted = close + preservedOpen + literal + preservedClose + open;
        var edit = new ViewEditResult.Replacement(start, 0, inserted, start + close.Length + preservedOpen.Length + literal.Length + preservedClose.Length);
        ApplyViewEdit(edit, RunKind.Typing, null, typed == " ");
        _typingDocument = _view.Document;
        _typingOffset = _view.InsertionOffset;
        ShowStatus();
        return true;
    }

    private bool TryPasteMarkdown(string text)
    {
        if (!CanPlanTyping()) return false;
        var plan = PlanMarkdownPaste(_view.InsertionOffset, text);
        if (plan.Format is null && plan.Literal.Length == 0) return false;
        WriteTypingPlan(plan, null, false);
        EndRun();
        return true;
    }

    private void WriteTypingPlan(MarkdownTypingPlan plan, object? shared, bool typedSpace)
    {
        if (plan.Live is { } live)
        {
            var previous = EditableText.At(FormattedSource, _view.InsertionOffset, false, _view.Leaf);
            WriteReplacement(plan.Literal, RunKind.Typing, shared, typedSpace, previous, live);
            _view.Leaf = live;
            _view.SetNeedsDraw();
            return;
        }
        if (plan.Format is not { } format)
        {
            ApplyViewEdit(plan.Literal, RunKind.Typing, shared, typedSpace);
            return;
        }
        WriteRecognizedTyping(plan.Literal, format);
    }

    // The intermediate state belongs to undo history. Render only the completed formatting.
    private void WriteRecognizedTyping(ViewEditResult.Replacement literal, ViewEditResult.Replacement format)
    {
        literal = SeparateFollowingParagraph(literal);
        var stack = _editor.Buffer.UndoStack;
        stack.StartUndoGroup(new object());
        _editor.Buffer.Replace(literal.Start, literal.Length, literal.Text);
        stack.EndUndoGroup();
        stack.StartUndoGroup(new object());
        _editor.Buffer.Replace(format.Start, format.Length, format.Text);
        stack.EndUndoGroup();
        RenderBuffer(format.Caret);
        RefreshDirty();
        _view.SetPending(null);
        if (!IsAsciidoc && format.Text.EndsWith(' ')) ActivateEmptyPosition(format.Caret);
        EndRun();
        ShowStatus();
    }
}
