using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Editor.Document;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private FormatSource FormattedSource => new(_view.Document.Text, _view.Document, s => FormatSource.Of(_syntax, s));
    private SourceFragments _fragments = null!;

    // The first undo notification of a typing run removes the last letter.
    // The logical caret belongs to the beginning of the entire run.
    private sealed record Snapshot(int Caret, int? Anchor, EditableText? Leaf, SourceFragments Source, int Save,
        ViewEditResult.Pending? Pending = null, int? Prefix = null, bool? Bold = null, bool? Italic = null,
        AsciidocStyle? Style = null, SourceRange? ExactSelection = null);

    private Snapshot? _restored;
    private int _saveGeneration;

    private Snapshot CaptureSnapshot()
    {
        bool typing = TypingStateCurrent();
        int? anchor = _view.SelectionAnchor;
        return new(anchor.HasValue ? _view.CursorOffset : _view.InsertionOffset, anchor, _view.Leaf,
            _fragments, _saveGeneration, _view.Pending, HasPendingPrefix ? _prefixOffset : null,
            typing ? _typingBold : null, typing ? _typingItalic : null, typing ? _asciidocStyle : null, _view.ExactSelection);
    }

    private void RestoreSnapshot(Snapshot state)
    {
        if (state.Save == _saveGeneration) _fragments = state.Source;
        RenderBuffer(state.Caret);
        if (state.ExactSelection is { } range) _view.SelectRange(range);
        else if (state.Anchor.HasValue) _view.PlaceCaret(state.Caret, state.Anchor);
        _view.Leaf = state.Leaf;
        if (state.Prefix is int prefix)
        {
            _prefixOffset = prefix;
            _emptyPosition = state.Pending;
        }
        _view.SetPending(state.Pending);
        if (state.Bold != null || state.Italic != null || state.Style != null)
        {
            _typingBold = state.Bold;
            _typingItalic = state.Italic;
            _asciidocStyle = state.Style;
            _typingDocument = _view.Document;
            _typingOffset = _view.InsertionOffset;
        }
        _view.SetNeedsDraw();
    }

    // A command can clear a pending prefix before writing, or place a selection
    // and update typing affinity after writing. Capture the full command boundary.
    private sealed class EditCommand(Snapshot before)
    {
        public Snapshot Before { get; } = before;
        public EditHistory? Last { get; set; }
    }

    private EditCommand? _command;

    private EditHistory WriteHistory(int start, int length, string text, EditHistory? continuation = null,
        Snapshot? before = null)
    {
        var history = continuation ?? new EditHistory(this, before ?? _command?.Before ?? CaptureSnapshot());
        var stack = _editor.Buffer.UndoStack;
        if (continuation == null) stack.StartUndoGroup(history);
        else stack.StartContinuedUndoGroup(history);
        try
        {
            _editor.Buffer.Replace(start, length, text);
            // A continued group already owns its snapshot operation. Only its
            // final state changes as more characters join the same undo step.
            if (continuation == null) stack.PushOptional(history);
            if (_command != null) _command.Last = history;
            return history;
        }
        finally
        {
            stack.EndUndoGroup();
        }
    }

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
        var history = new EditHistory(this, CaptureSnapshot());
        buffer.UndoStack.StartUndoGroup(history);
        try
        {
            foreach (int at in marks)
            {
                buffer.Remove(at, 1);
                if (at < caret) caret--;
            }
            buffer.UndoStack.PushOptional(history);
        }
        finally
        {
            buffer.UndoStack.EndUndoGroup();
        }
        RenderBuffer(caret);
        history.After = CaptureSnapshot();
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
            WriteReplacement(restore, RunKind.Backspace, SharedGroup(RunKind.Backspace, false), false);
            EndRun();
            return true;
        }
        var deletion = wordStart is int from ? leaf.DeleteBackTo(from) : leaf.Backspace();
        if (deletion == null) return false;
        if (word) EndRun();
        WriteLeaf(deletion, RunKind.Backspace, false);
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
        // Only the planner keeps a line apart from a delimiter below that would underline it.
        if (IsAsciidoc && AsciidocEditing.IsAboveUnderline(_view.Document.Text, previous?.Caret ?? caret)) return false;
        var leaf = EditableText.At(FormattedSource, previous?.Caret ?? caret, IsAsciidoc, previous);
        if (leaf?.Insert(typed) is not { } change) return false;
        WriteLeaf(change, RunKind.Typing, typed == " ");
        if (explicitStyle)
        {
            _typingDocument = _view.Document;
            _typingOffset = _view.InsertionOffset;
        }
        ShowStatus();
        return true;
    }

    private void WriteLeaf(TextTransaction transaction, RunKind kind, bool space)
    {
        WriteReplacement(transaction.Change, kind, SharedGroup(kind, !space), space, transaction.After);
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
