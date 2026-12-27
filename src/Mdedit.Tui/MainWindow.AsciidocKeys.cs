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
            // A selection with all of a table takes it away.
            if (_view.SelectionRange is not null && block.Table != null && !(from <= block.Start && to >= block.End))
            {
                var cells = block.Table.SourceCells;
                if (cells.IsDefault || !cells.SelectMany(row => row).Any(c => c != null && from >= c.Start && to <= c.End))
                {
                    ShowMessage("Select text within one cell or edit the table source", error: true);
                    return true;
                }
            }
            if (block.Kind == BlockKind.Code && OnOpeningDelimiter(block, from))
            {
                ShowMessage(EditMessages.NoPlace, error: true);
                return true;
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

    // Whether an offset is on a line of a code block above its first line of code: a delimiter or an attribute line.
    private bool OnOpeningDelimiter(RenderBlock block, int at)
    {
        var code = block.Runs.SelectMany(run => run.Cells).FirstOrDefault(c => c.IsMapped);
        string text = _view.Document.Text;
        int first = block.Start + code.Offset;
        return code.Text is not null && at >= block.Start && at < text.LastIndexOf('\n', Math.Max(0, first - 1)) + 1;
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
            string typed = key.AsRune.ToString();
            if (!TryTypeAfterLeadingSpace(typed)) TypeAsciidoc(typed, paste: false);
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
        AsciidocPlan? removed = null;
        if (_view.SelectionRange is { } selection)
        {
            removed = AsciidocEditing.Replace(FormattedSource, selection.Start, selection.End, "");
            if (removed.Refusal is { } refusal)
            {
                ShowMessage(refusal, error: true);
                return;
            }
            doc = _syntax.Parse(removed.Text);
            at = removed.Caret;
        }
        if (!HasPendingPrefix && _view.BlankCaret is { } blank && EmptyPrefix(blank) == null)
        {
            ExtendBlank(blank);
            return;
        }
        // Shift+Enter in a heading or an empty item is Enter.
        hard &= !doc.Blocks.Any(b => b.Kind == BlockKind.Heading && b.Start <= at && at <= b.End) &&
            AsciidocStructure.EmptyPrefix(doc.Text, at, asciidoc: true) is null;
        var plan = AsciidocStructure.Enter(_view.Document, doc, at, hard, removed);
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
        WriteAsciidoc(plan, hard ? RunKind.Structure : RunKind.ParagraphSplit, separate: true);
        // A break that takes the place of an equal selected one writes nothing, and still ends the selection.
        if (removed != null && _view.SelectionRange != null && plan.Text == _view.Document.Text) _view.PlaceCaret(plan.Caret, null);
        // A plan whose text was tidied up as it was written has offsets that no longer hold.
        if (!hard && _view.Document.Text == plan.Text && _view.InsertionOffset != plan.Caret)
        {
            int line = plan.Caret == 0 ? 0 : plan.Text.LastIndexOf('\n', plan.Caret - 1) + 1;
            string prefix = plan.Text[line..plan.Caret];
            ActivateEmptyPosition(plan.Caret, prefix, plan.Caret <= at ? PendingPlacement.Above : PendingPlacement.Below);
        }
    }

    private void DeleteAsciidoc(bool backward, bool word)
    {
        if (backward && !word && _view.SelectionRange == null && _brought is var (typed, caret, without, before) &&
            ReferenceEquals(typed, _view.Document) && caret == _view.InsertionOffset)
        {
            ApplyViewEdit(new AsciidocPlan(without, before).ChangeOf(typed.Text), RunKind.Backspace, null, false);
            EndRun();
            return;
        }
        // An empty heading has a place to type in, and Backspace there takes its marker.
        if (HasEmptyPosition && !(backward && AsciidocStructure.MarkedAt(_view.Document, AsciidocCaret) != null &&
            AsciidocStructure.ItemAt(_view.Document, AsciidocCaret) == null))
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
        if (_view.Document.Blocks.Any(b => b.Runs.SelectMany(run => run.Cells).Any(c =>
                c.Style.Role == StyleRole.TaskBox && b.Start + c.Offset >= span.Start && b.Start + c.Offset < span.End)))
        {
            ShowMessage(EditMessages.CantEdit, error: true);
            return;
        }
        var plan = AsciidocEditing.Replace(FormattedSource, span.Start, span.End, "");
        WriteAsciidoc(plan, backward ? RunKind.Backspace : RunKind.Delete, separate: separate);
    }
}
