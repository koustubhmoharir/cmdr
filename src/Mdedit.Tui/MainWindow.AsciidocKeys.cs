using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private bool ProtectedAsciidoc()
    {
        int from = _view.SelectionRange?.Start ?? AsciidocCaret;
        int to = _view.SelectionRange?.End ?? from;
        foreach (var block in _view.Document.Blocks)
        {
            if (block.End < from || block.Start > to) continue;
            if (_view.SelectionRange is not null && block.Table != null)
            {
                var cells = block.Table.SourceCells;
                if (cells.IsDefault || !cells.SelectMany(row => row).Any(c => c != null && from >= c.Start && to <= c.End))
                {
                    ShowMessage("Select text within one cell or edit the table source", error: true);
                    return true;
                }
            }
            foreach (var run in block.Runs)
            {
                if (run.IncludeOffset is not int offset) continue;
                int line = block.Start + offset;
                if (line > to || line == to && from < to) continue;
                // The expansion maps to the start of its directive. Protect the entire
                // directive, including the insertion point after the last visible cell.
                int end = _view.Document.Text.IndexOf('\n', line);
                if (end >= 0 && from > end) continue;
                ShowMessage("Included text is read-only. Open the included file to edit it.", error: true);
                return true;
            }
        }
        return false;
    }

    private bool HandleAsciidocEdit(Key key)
    {
        bool tab = key == Key.Tab || key == Key.Tab.WithShift;
        if (!tab && !RenderedView.IsEditKey(key)) return false;
        if (tab && (_view.TableCellAtCaret() != null || _view.CaretLink != null || _view.SelectionRange != null)) return false;
        if (RefusedOnFoldedHead() || ProtectedAsciidoc()) return true;
        if (tab)
        {
            if (AsciidocStructure.Indent(_view.Document, AsciidocCaret, key == Key.Tab.WithShift) is not { } indent) return false;
            WriteAsciidoc(indent, RunKind.Structure, separate: true);
            return true;
        }
        if (RenderedView.IsTyping(key))
        {
            TypeAsciidoc(key.AsRune.ToString(), paste: false);
            return true;
        }
        if (HandleAsciidocTableEdit(key)) return true;

        if (key == Key.Enter || key == Key.Enter.WithShift)
            EnterAsciidoc(key == Key.Enter.WithShift);
        else
            DeleteAsciidoc(key == Key.Backspace || key == Key.Backspace.WithCtrl || key == Key.W.WithCtrl,
                RenderedView.IsWordDeleteKey(key));
        return true;
    }

    private void EnterAsciidoc(bool hard)
    {
        var doc = _view.Document;
        int at = AsciidocCaret;
        if (_view.SelectionRange is { } selection)
        {
            var removal = AsciidocEditing.Replace(AsciidocSource, selection.Start, selection.End, "");
            doc = _syntax.Parse(removal.Text);
            at = removal.Caret;
        }
        var plan = AsciidocStructure.Enter(doc, at, hard);
        if (plan == null && (HasEmptyPosition || doc.Blocks.IsEmpty))
        {
            string nl = _editor.LineBreak;
            plan = new AsciidocPlan(doc.Text.Insert(at, nl), at + nl.Length);
        }
        if (plan == null)
        {
            EditLocalSource();
            return;
        }
        if (_view.SelectionRange is null && (at == doc.Text.Length || doc.Text[at] is '\r' or '\n')
            && plan.Caret > at && plan.Text.AsSpan(at, plan.Caret - at) is "\n\n" or "\r\n\r\n")
        {
            ResetTypingFormat();
            InsertEmptyParagraph(at, plan.Text[at..plan.Caret]);
            return;
        }
        WriteAsciidoc(plan, RunKind.Structure, separate: true);
        if (_view.InsertionOffset != plan.Caret)
        {
            int line = plan.Caret == 0 ? 0 : plan.Text.LastIndexOf('\n', plan.Caret - 1) + 1;
            string prefix = plan.Text[line..plan.Caret];
            ActivateEmptyPosition(plan.Caret, prefix, plan.Caret <= at ? PendingPlacement.Above : PendingPlacement.Below);
        }
    }

    private void DeleteAsciidoc(bool backward, bool word)
    {
        if (HasEmptyPosition)
        {
            // A new line may start with an AsciiDoc list marker. Only the host that
            // wrote it knows where its source ends.
            DeleteInView(backward);
            return;
        }
        var doc = _view.Document;
        int at = AsciidocCaret;
        var range = _view.SelectionRange;
        bool separate = word || range != null;
        if (range == null && AsciidocStructure.Join(doc, at, backward) is { } join)
        {
            WriteAsciidoc(join, RunKind.Structure, separate: true);
            return;
        }
        if (word) range ??= _view.WordRange(!backward);
        range ??= _view.CharacterRange(backward);
        if (range is not { } span || span.Start >= span.End) return;
        var plan = AsciidocEditing.Replace(AsciidocSource, span.Start, span.End, "");
        WriteAsciidoc(plan, backward ? RunKind.Backspace : RunKind.Delete, separate: separate);
    }
}
