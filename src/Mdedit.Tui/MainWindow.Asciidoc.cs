using Mdedit.Core;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Mdedit.Tui;

/// <summary>AsciiDoc uses the document buffer and undo stack, with syntax-specific edit plans.</summary>
internal sealed partial class MainWindow
{
    private bool IsAsciidoc => _syntax is AsciidocSyntax;
    private AsciidocStyle? _asciidocStyle;
    private int AsciidocCaret => EmptyOffset ?? _view.InsertionOffset;

    private void SetTypingStyle(Func<AsciidocStyle, AsciidocStyle> change)
    {
        int at = _view.Leaf?.ActiveSpan?.Start ?? AsciidocCaret;
        var style = TypingStateCurrent() && _asciidocStyle != null
            ? _asciidocStyle : AsciidocEditing.StyleAt(FormattedSource, at);
        _view.Leaf = null;
        _asciidocStyle = change(style);
        _typingBold = _asciidocStyle.Bold;
        _typingItalic = _asciidocStyle.Italic;
        _typingDocument = _view.Document;
        _typingOffset = _view.InsertionOffset;
        EndRun();
        ShowStatus();
    }

    private void ShowTextColors()
    {
        if (!_editing && (RefusedOnFoldedHead() || ProtectedAsciidoc())) return;
        var at = _editing ? _editor.FrameToScreen().Location : _view.CursorScreenPosition;
        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(at.X, at.Y, 1, 1), AsciidocPalette.Commands(SetTextColor));
    }

    private void SetTextColor(string? color)
    {
        if (!_editing && _view.SelectionRange is null)
        {
            SetTypingStyle(style => style with { Color = color });
            return;
        }

        var source = _editing ? FormatSource.Of(_syntax, _editor.Buffer.Text) : FormattedSource;
        int start = _editing ? _editor.SelectionStart : _view.SelectionRange!.Value.Start;
        int end = _editing ? _editor.SelectionEnd : _view.SelectionRange!.Value.End;
        int caret = _editing ? _editor.CaretOffset : _view.CursorOffset;
        bool selected = !_editing || _editor.HasSelection;
        FormatResult result = selected
            ? InlineFormatter.Set(_syntax, source, start, end, AsciidocColors.Format, color)
            : InlineFormatter.SetAt(_syntax, source, caret, AsciidocColors.Format, color);
        if (result.Refusal is { } message)
        {
            ShowMessage(message, error: true);
            return;
        }

        EndRun();
        if (result.Text != source.Text)
        {
            if (_editing) ApplySourceCode(result.ChangeOf(source.Text));
            else ApplyViewEdit(result.ChangeOf(source.Text), RunKind.Structure, null, false);
        }
        PlaceFormatted(_editing ? _editor.PlaceCaret : _view.PlaceCaret, result, selected, caret == start);
        EndRun();
    }

    private void WriteAsciidoc(AsciidocPlan plan, RunKind kind, bool space = false, bool separate = false)
    {
        string old = _view.Document.Text;
        if (plan.Refusal is { } refusal)
        {
            ApplyViewEdit(new ViewEditResult.Refusal(refusal), kind, null, false);
            return;
        }
        if (plan.Text == old) return;
        bool keepStyle = kind == RunKind.Typing && TypingStateCurrent();
        _view.SetPending(null);
        if (plan.LiteralChangeOf(old) is { } literal)
        {
            WriteRecognizedTyping(literal, plan.ChangeOf(plan.Literal!));
        }
        else if (plan.Insertions.Count > 0)
        {
            WriteReplacement(plan.ChangeOf(old), kind, separate ? null : SharedGroup(kind, !space),
                space, projection: plan.ProjectOnto(_fragments));
        }
        else
        {
            ApplyViewEdit(plan.ChangeOf(old), kind, separate ? null : SharedGroup(kind, !space), space);
        }
        if (keepStyle)
        {
            _typingDocument = _view.Document;
            _typingOffset = _view.InsertionOffset;
        }
        else ResetTypingFormat();
        if (separate) EndRun();
        ShowStatus();
    }

    // The document as the last typed text that formatted what was there left it, and its caret, text and caret before: Backspace
    // right there takes the format back with the text.
    private (RenderDocument Document, int Caret, string Text, int Before)? _brought;

    private void TypeAsciidoc(string typed, bool paste)
    {
        if (RefusedOnFoldedHead() || ProtectedAsciidoc()) return;
        int start = _view.SelectionRange?.Start ?? AsciidocCaret;
        int end = _view.SelectionRange?.End ?? start;
        var style = TypingStateCurrent() ? _asciidocStyle : null;
        if (paste) typed = typed.ReplaceLineEndings(_editor.LineBreak);
        if (TryAsciidocTableText(start, end, typed, paste)) return;
        if (start == end && typed == " ") start = end = AsciidocEditing.OutsideOpening(FormattedSource, start);
        if (!paste && start == end && TryEditLeaf(typed, start)) return;
        if (style == null && typed == " " && start == end)
        {
            var before = AsciidocEditing.StyleAt(FormattedSource, start);
            if (before.Bold || before.Italic || before.Color != null) SetTypingStyle(_ => before);
        }
        string old = _view.Document.Text;
        var plan = AsciidocEditing.Replace(FormattedSource, start, end, typed, style, paste);
        WriteAsciidoc(plan, RunKind.Typing, typed == " ", paste || start != end);
        _brought = plan.Widened && plan.Literal is null ? (_view.Document, _view.InsertionOffset, old, start) : null;
    }
}
