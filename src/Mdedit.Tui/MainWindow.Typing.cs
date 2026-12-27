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
            // Marks and text that are written here go where the planners would write the text.
            at = ViewEdit.InsertionOffset(_view.Document, at);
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
            InlineFormat?[] wanted = [_typingBold == true && !activeBold ? InlineFormat.Bold : null,
                _typingItalic == true && !activeItalic ? InlineFormat.Italic : null];
            if (wanted.Any(format => format is not null) && !string.IsNullOrWhiteSpace(typed))
            {
                WriteFormatted(typed, at, wanted.OfType<InlineFormat>());
                _typingDocument = _view.Document;
                _typingOffset = _view.InsertionOffset;
                return true;
            }
        }
        if (typed == " ")
        {
            var ending = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
                .Where(x => x.Block.Start + x.Span.InnerEnd == at && Spaced(x.Span.Kind))
                .OrderByDescending(x => x.Block.Start + x.Span.OuterEnd).FirstOrDefault();
            if (ending.Span is not null) at = ending.Block.Start + ending.Span.OuterEnd;
            else
            {
                var starting = _view.Document.Blocks.Where(b => b.Start <= at && at <= b.End).SelectMany(b => b.InlineSpans.Select(s => (Block: b, Span: s)))
                    .Where(x => x.Block.Start + x.Span.InnerStart == at && Spaced(x.Span.Kind))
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

    // The formats whose marks are not read with a space just inside them.
    private static bool Spaced(InlineSpanKind kind) =>
        kind is InlineSpanKind.Strong or InlineSpanKind.Emphasis or InlineSpanKind.Strikethrough or InlineSpanKind.Highlight;

    // The text is written and then formatted, which reads the result back. A character that no marks can
    // be written around stays literal; the typing style stays for what follows it.
    private void WriteFormatted(string typed, int at, IEnumerable<InlineFormat> formats)
    {
        var literal = MarkdownTyping.Plan(_view.Document, at, typed, preserveAdjacent: false).Literal;
        string old = _view.Document.Text;
        var source = FormatSource.Of(_syntax, old.Insert(at, literal.Text));
        int start = at, end = literal.Caret;
        foreach (var format in formats)
        {
            var result = InlineFormatter.Set(_syntax, source, start, end, format, InlineFormat.On);
            if (result.Refusal is not null) continue;
            (source, start, end) = (FormatSource.Of(_syntax, result.Text), result.Start, result.End);
        }

        // A format can widen over text that was there, as over code: the caret stays after what was typed.
        int caret = end;
        if (source.Text[start..end] != literal.Text)
        {
            static List<int> Shown(RenderDocument document) => [.. document.Blocks.SelectMany(block =>
                block.Runs.SelectMany(run => run.Cells).Where(cell => cell.IsMapped).Select(cell => block.Start + cell.Offset))];
            var shown = Shown(source.Document);
            int before = Shown(_view.Document).Count(offset => offset < at);
            if (before < shown.Count) caret = shown[before] + typed.Length;
        }

        WriteReplacement(new FormatResult(source.Text, start, end, caret).ChangeOf(old) with { Caret = caret }, RunKind.Typing,
            shared: null, typedSpace: false);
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
        var plan = PlanMarkdownPaste(ViewEdit.InsertionOffset(_view.Document, _view.InsertionOffset), text);
        if (plan.Format is null && plan.Literal.Length == 0) return false;
        WriteTypingPlan(plan, null, false);
        EndRun();
        return true;
    }

    private void WriteTypingPlan(MarkdownTypingPlan plan, EditHistory? shared, bool typedSpace)
    {
        if (plan.Live is { } live)
        {
            WriteReplacement(plan.Literal, RunKind.Typing, shared, typedSpace, live);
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
        var typed = WriteHistory(literal.Start, literal.Length, literal.Text);
        typed.After = new Snapshot(literal.Caret, null, null, _fragments, _saveGeneration);
        var recognized = WriteHistory(format.Start, format.Length, format.Text, before: typed.After);
        RenderBuffer(format.Caret);
        RefreshDirty();
        _view.SetPending(null);
        // A marker typed before text makes an item or heading of it, with no empty place left.
        string text = _view.Document.Text;
        if (!IsAsciidoc && format.Text.EndsWith(' ') && (format.Caret == text.Length || text[format.Caret] is '\r' or '\n'))
            ActivateEmptyPosition(format.Caret);
        EndRun();
        recognized.After = CaptureSnapshot();
        ShowStatus();
    }
}
