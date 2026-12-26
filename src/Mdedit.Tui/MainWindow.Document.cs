using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Editor.Document;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private FormatSource FormattedSource => new(_view.Document.Text, _view.Document, s => FormatSource.Of(_syntax, s));
    private SourceFragments _fragments = null!;
    private sealed record Snapshot(EditableText? Leaf, SourceFragments Source, int Save,
        int? SelectionCaret = null, int? SelectionAnchor = null);
    private Snapshot? _restored;
    private int _saveGeneration;

    private void TrackSource(object? sender, TextChangeEventArgs change)
    {
        // Pasting, reloading and moving existing source can all be structural
        // operations. Only explicit serializer output is eligible for rewriting.
        _fragments = _fragments.Replace(change.Offset, change.RemovalLength, change.InsertedText.Text, SourceOrigin.Authored);
        _view.Leaf = null;
    }

    private void NormalizeEditing()
    {
        // The source projection is always serializable. Committing it only drops
        // the extra live affinity, never rewrites the rest of the document.
        _view.Leaf = null;
        EndRun();
        ResetTypingFormat();
        _view.SetNeedsDraw();
    }

    private void SimplifyGeneratedMarks()
    {
        if (!IsAsciidoc || _editing || _reading || _view.SelectionRange != null) return;
        var marks = AsciidocNormalization.RedundantMarks(_view.Document, _fragments);
        if (marks.Count == 0) return;
        int caret = _view.InsertionOffset;
        var buffer = _editor.Buffer;
        buffer.UndoStack.StartUndoGroup();
        try
        {
            foreach (int at in marks)
            {
                buffer.Remove(at, 1);
                if (at < caret) caret--;
            }
        }
        finally
        {
            buffer.UndoStack.EndUndoGroup();
        }
        RenderBuffer(caret);
    }

    private bool TryDeleteInLeaf(bool word)
    {
        if (_reading || _view.SelectionRange != null || _view.Pending != null || _view.CursorOnFoldedHead ||
            HasEmptyPosition || (IsAsciidoc && ProtectedAsciidoc())) return false;
        var leaf = EditableText.At(FormattedSource, _view.InsertionOffset, IsAsciidoc, _view.Leaf);
        if (leaf == null) return false;
        int? wordStart = word ? _view.WordRange(false)?.Start : null;
        if (word && wordStart == null) return false;
        if (leaf.DeleteAdjacentText(wordStart) is { } restore)
        {
            WriteReplacement(restore, RunKind.Backspace, SharedGroup(RunKind.Backspace, false), false, leaf);
            EndRun();
            return true;
        }
        var deletion = wordStart is int from ? leaf.DeleteBackTo(from) : leaf.Backspace();
        if (deletion == null) return false;
        if (word) EndRun();
        WriteLeaf(leaf, deletion, RunKind.Backspace, false);
        if (word) EndRun();
        return true;
    }

    private bool TryEditLeaf(string typed, int caret)
    {
        if (_view.SelectionRange != null || _view.Pending != null || HasEmptyPosition) return false;
        bool explicitStyle = TypingStateCurrent();
        EditableText? previous = _view.Leaf;
        if (explicitStyle && previous?.HasUnnormalizedStyle != true)
        {
            if (IsAsciidoc && _asciidocStyle != AsciidocEditing.StyleAt(FormattedSource, caret)) return false;
            if (!IsAsciidoc && (_typingBold != ActiveTypingFormat(InlineSpanKind.Strong, caret) ||
                _typingItalic != ActiveTypingFormat(InlineSpanKind.Emphasis, caret))) return false;
        }
        var leaf = EditableText.At(FormattedSource, previous?.Caret ?? caret, IsAsciidoc, previous);
        if (leaf?.Insert(typed) is not { } change) return false;
        WriteLeaf(leaf, change, RunKind.Typing, typed == " ");
        if (explicitStyle)
        {
            _typingDocument = _view.Document;
            _typingOffset = _view.InsertionOffset;
        }
        ShowStatus();
        return true;
    }

    private void WriteLeaf(EditableText before, TextTransaction transaction, RunKind kind, bool space)
    {
        WriteReplacement(transaction.Change, kind, SharedGroup(kind, !space), space, before, transaction.After);
        _view.Leaf = transaction.After;
        _view.SetNeedsDraw();
    }

    // One pair of immutable snapshots per undo group, even on very long typing runs.
    private sealed class EditHistory(MainWindow owner, Snapshot before) : IUndoableOperation
    {
        private Snapshot Before { get; } = before;
        public Snapshot After { get; set; } = before;
        public void Undo() => owner._restored = Before;
        public void Redo() => owner._restored = After;
    }
}
