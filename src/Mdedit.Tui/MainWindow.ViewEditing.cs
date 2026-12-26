using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// Formatted editing uses exact source insertion points for typing and mapped cells for deletion and selection.
/// A structural edit that cannot be expressed safely can open a local source editor.
/// </summary>
/// <remarks>
/// <para>
/// <b>Undo runs.</b> A run is a series of one kind of edit (typing, Backspace or Delete) in which each edit starts where the last one left the caret.
/// Each run is one undo step, with one group descriptor. A typed character that is not a space, after a typed space, starts a new step, so that a
/// word and the space after it are one step. A selection being replaced starts a new step. Any other key, a mouse caret move, a table edit, an
/// undo or a mode switch ends the run. The buffer's undo stack continues its last group whenever that group was closed (it does not compare
/// descriptors), so a new run starts its group with <c>StartUndoGroup</c> and only a run that continues uses <c>StartContinuedUndoGroup</c>.
/// </para>
/// <para>
/// <b>Structure.</b> Enter is a step of its own, and so is a Backspace or Delete at the edge of a display line (see <see cref="DeleteInView"/>), since
/// those edits join, split or unwrap blocks. Such an edit never continues a run, and no run continues from it. A paste or a cut is a step of its
/// own too (see <c>MainWindow.ViewPaste.cs</c>), and a caret move that Enter makes in a table cell writes nothing and is no step.
/// </para>
/// <para>
/// <b>Empty positions.</b> Enter writes a real separator. The editable layout maps the empty rows between blocks. Deletion may also leave a prefix to reuse if the next key starts typing again.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>The message of an edit on the head of a folded unit, which the view does not edit while it is folded.</summary>
    internal const string FoldedHeadRefusal = "Unfold to edit here; Alt+E edits the source";

    // The kinds of edit that an undo run can hold. Enter is not a run: it is a step of its own, so the kind only marks it.
    private enum RunKind
    {
        Typing,
        Backspace,
        Delete,
        Structure,
    }

    // An undo run in progress: its kind, the group descriptor of its undo step (null while it has none, after a pending insertion), the caret
    // after its last edit, and whether its last typed character was a space.
    private sealed record ViewRun(RunKind Kind, object? Group, int Caret, bool AfterSpace);

    // The run in progress, or null when there is none.
    private ViewRun? _run;

    /// <summary>
    /// The window's text keys in view mode: a typed character, Backspace and Delete. Returns false for any other key, so that the links and
    /// the search keep theirs.
    /// </summary>
    /// <param name="key">The key.</param>
    private bool HandleViewEditKey(Key key)
    {
        if (key == Key.Backspace)
        {
            DeleteInView(backward: true);
            return true;
        }

        if (key == Key.Delete)
        {
            DeleteInView(backward: false);
            return true;
        }

        if (RenderedView.IsWordDeleteKey(key))
        {
            DeleteWordInView(backward: key != Key.Delete.WithCtrl);
            return true;
        }

        if (key == Key.Enter.WithShift)
        {
            HardBreakInView();
            return true;
        }

        if (key == Key.Enter)
        {
            EnterInView();
            return true;
        }

        if (!RenderedView.IsTyping(key))
        {
            return false;
        }

        TypeInView(key.AsRune.ToString());
        return true;
    }

    /// <summary>
    /// Ends the window's handling of a key that is not a text edit, as a command does: the undo run ends, and the pending insertion is dropped.
    /// Ctrl+Z drops a pending insertion only, with no undo, so it returns true when that is what it did (and the key is then taken). A space
    /// that the deletion of a word left was not typed, so Ctrl+Z takes back the deletion.
    /// </summary>
    /// <param name="key">The key.</param>
    private bool ReleaseTypingFor(Key key)
    {
        if (RenderedView.IsEditKey(key) || key == Key.V.WithCtrl)
        {
            return false;
        }

        bool droppedPending = key == Key.Z.WithCtrl && _run is { Group: null } && _view.Pending is not null
            && !ReferenceEquals(_view.Pending, _spaceKept) && !HasEmptyPosition;
        EndRun();
        _view.SetPending(null);
        return droppedPending;
    }

    /// <summary>The last space that was held because the word after it was deleted.</summary>
    private ViewEditResult.Pending? _spaceKept;

    /// <summary>Ends the undo run in progress, so that the next edit starts a step of its own.</summary>
    private void EndRun() => _run = null;

    /// <summary>
    /// The pending insertion that a typed character is written with: the view's pending, or in a document with no block, the empty inline pending at
    /// its start (the document's caret, which has no caret stop of its own).
    /// </summary>
    private ViewEditResult.Pending? TypingPending() =>
        _view.Pending ?? (_view.Document.Blocks.Length == 0 ? new ViewEditResult.Pending(0, string.Empty) : null);

    /// <summary>Types a character at the caret, or over the selection, which it replaces.</summary>
    /// <param name="typed">The typed text: one character.</param>
    private void TypeInView(string typed)
    {
        if (RefusedOnFoldedHead())
        {
            return;
        }

        if (_view.SelectionRange is { } selection)
        {
            ViewEditResult replacing = ViewEdit.ReplaceSelection(_view.Document, selection.Start, selection.End, typed);
            ApplyViewEdit(replacing, RunKind.Typing, shared: null, typedSpace: typed == " ");
            return;
        }

        if (TryTypeAtEmptyPosition(typed))
        {
            return;
        }

        if (CanPlanTyping() && TryEditLeaf(typed, _view.InsertionOffset)) return;

        if (TryTypeMarkdown(typed))
        {
            return;
        }

        object? shared = SharedGroup(RunKind.Typing, breaksWord: typed != " ");
        ViewEditResult result = ViewEdit.Insert(_view.Document, _view.CursorOffset, typed, TypingPending());
        ApplyViewEdit(result, RunKind.Typing, shared, typedSpace: typed == " ");
    }

    /// <summary>
    /// Enter writes a block separator, splits the current block, or ends a list or quote.
    /// It can replace a selection and always ends the current typing run.
    /// </summary>
    private void EnterInView()
    {
        EndRun();
        if (RefusedOnFoldedHead())
        {
            return;
        }

        if (_view.SelectionRange is null && EnterAtEmptyPosition()) return;

        ViewEditResult result = _view.SelectionRange is { } selection
            ? ViewEdit.EnterOver(_view.Document, selection.Start, selection.End)
            : ViewEdit.Enter(_view.Document, _view.CursorOffset, _view.Pending);
        _view.SetPending(null);
        if (result is ViewEditResult.Replacement { Then.Placement: not PendingPlacement.Inline } combined)
        {
            var pendingBlock = combined.Then!;
            var edit = ViewEdit.MaterializeFollowingBlock(_view.Document, combined);
            ApplyViewEdit(edit, RunKind.Structure, null, false);
            ActivateEmptyPosition(edit.Caret, pendingBlock.DisplayText, pendingBlock.Placement);
        }
        else if (result is ViewEditResult.Pending pending)
        {
            var edit = ViewEdit.MaterializeBlock(_view.Document, pending);
            ApplyViewEdit(edit, RunKind.Structure, shared: null, typedSpace: false);
            ActivateEmptyPosition(edit.Caret, pending.DisplayText, pending.Placement);
        }
        else
        {
            ApplyViewEdit(result, RunKind.Structure, shared: null, typedSpace: false);
        }
        EndRun();
    }

    /// <summary>
    /// Deletes the mapped character before the caret (Backspace) or after it (Delete), or the selection. An edit at the edge of a display line
    /// (Backspace at the first character of a line, Delete at its end) may join or unwrap blocks, so it is a step of its own; any other one
    /// continues the run. A source-backed empty position deletes from the buffer. A temporary
    /// prefix left after deletion can simply be dismissed.
    /// </summary>
    /// <param name="backward">True for Backspace.</param>
    private void DeleteInView(bool backward)
    {
        RunKind kind = backward ? RunKind.Backspace : RunKind.Delete;
        if (!HasPendingPrefix && _view.BlankCaret is { } blank)
        {
            DeleteBlank(blank, backward);
            return;
        }
        if (HasPendingPrefix)
        {
            int at = _prefixOffset;
            _view.SetPending(null);
            if (backward && at > 0)
            {
                string text = _view.Document.Text;
                int line = text.LastIndexOf('\n', at - 1) + 1;
                string prefix = text[line..at];
                bool emptyItem = System.Text.RegularExpressions.Regex.IsMatch(prefix, @"^[ \t]*(?:[-+*]|\d{1,9}[.)]|>)[ \t]+$");
                int count = at >= 2 && (text.Substring(at - 2, 2) == "\r\n" || char.IsSurrogatePair(text[at - 2], text[at - 1])) ? 2 : 1;
                int start = emptyItem ? (line > 0 ? line - (line >= 2 && text[line - 2] == '\r' ? 2 : 1) : line) : at - count;
                ApplyViewEdit(new ViewEditResult.Replacement(start, at - start, string.Empty, start), kind, null, false);
            }
            EndRun();
            return;
        }
        if (_view.Pending is not null)
        {
            _view.SetPending(null);
            EndRun();
            return;
        }

        if (RefusedOnFoldedHead() || _view.Document.Blocks.Length == 0)
        {
            return;
        }

        int whitespace = _view.InsertionOffset - (backward ? 1 : 0);
        if (_view.SelectionRange is null && _view.IsEditableWhitespaceOffset(whitespace))
        {
            ApplyViewEdit(new ViewEditResult.Replacement(whitespace, 1, string.Empty, whitespace), kind, null, false);
            EndRun();
            return;
        }

        ViewEditResult result;
        bool edge = _view.CursorAtLineEdge(start: backward);
        if (_view.SelectionRange is { } selection)
        {
            result = ViewEdit.ReplaceSelection(_view.Document, selection.Start, selection.End, string.Empty);
        }
        else
        {
            result = backward
                ? ViewEdit.DeleteBackward(_view.Document, _view.CursorOffset)
                : ViewEdit.DeleteForward(_view.Document, _view.CursorOffset);
        }

        if (result is ViewEditResult.Refusal { Message.Length: 0 })
        {
            return;
        }

        _view.SetPending(null);
        object? shared = (edge || _view.SelectionRange is not null) ? null : SharedGroup(kind, breaksWord: false);
        ApplyViewEdit(result, kind, shared, typedSpace: false);
        if (edge)
        {
            EndRun();
        }
    }

    /// <summary>
    /// Deletes the word before the caret or after it, as a step of its own. With a selection or a pending new block, and where there is no word in the
    /// caret's place (the start or end of a block, a table cell or a line of code), it does what Backspace or Delete does. The space before a last
    /// word is not shown and is left out of the text, so it is held as a typed one is, and the next word is not joined to the one before.
    /// </summary>
    /// <param name="backward">True for the word before the caret.</param>
    private void DeleteWordInView(bool backward)
    {
        RenderDocument document = _view.Document;
        bool held = _view.Pending is { Placement: PendingPlacement.Inline } pending && string.IsNullOrWhiteSpace(pending.SourceText);
        if ((_view.Pending is null || held) && _view.SelectionRange is null && !_view.CursorOnFoldedHead && _view.WordRange(forward: !backward) is { } word
            && !(document.Text.AsSpan(word.Start, word.End - word.Start).Contains('\n')
                && document.Blocks.Any(block => block.Kind == BlockKind.Code && block.Start <= word.Start && word.Start < block.End)))
        {
            ViewEditResult result = ViewEdit.ReplaceSelection(document, word.Start, word.End, string.Empty);
            if (result is ViewEditResult.Replacement)
            {
                // The marks before a formatted word are not shown, so the space before them counts.
                bool spaced = document.Text.AsSpan(0, word.Start).TrimEnd("*_~`").EndsWith(" ");
                _view.SetPending(null);
                ApplyViewEdit(result, backward ? RunKind.Backspace : RunKind.Delete, shared: null, typedSpace: false);
                EndRun();
                int caret = _view.CursorOffset;
                if (spaced && _view.CursorAtLineEdge(start: false) && !_view.CursorAtLineEdge(start: true)
                    && caret > 0 && !char.IsWhiteSpace(_view.Document.Text[caret - 1]))
                {
                    _spaceKept = new ViewEditResult.Pending(caret, " ");
                    _view.SetPending(_spaceKept);
                }

                return;
            }
        }

        DeleteInView(backward);
    }

    /// <summary>
    /// Refuses an edit on the head of a folded unit, whose text is not edited in the view while it is folded: the message is shown, the run ends,
    /// and nothing changes. Returns true when it refused.
    /// </summary>
    private bool RefusedOnFoldedHead()
    {
        if (!_view.CursorOnFoldedHead)
        {
            return false;
        }

        EndRun();
        ShowMessage(FoldedHeadRefusal, error: true);
        return true;
    }

    /// <summary>
    /// The group descriptor of the run in progress, when the next edit continues it: the same kind, the caret where the run left it, the run has an
    /// undo step, and the edit does not start a new word (a typed character that is not a space, after a typed space). Null when the edit starts
    /// a new step.
    /// </summary>
    /// <param name="kind">The kind of the edit.</param>
    /// <param name="breaksWord">Whether the edit is a typed character other than a space.</param>
    private object? SharedGroup(RunKind kind, bool breaksWord) =>
        _run is { Group: { } group } run && run.Kind == kind && run.Caret == _view.CursorOffset && !(breaksWord && run.AfterSpace)
            ? group
            : null;

    /// <summary>
    /// Applies the result of a view edit: a refusal shows its message and ends the run; a pending insertion is held by the view; a move places the
    /// caret and writes nothing; a replacement is written as one undo step (continuing <paramref name="shared"/>'s when it is not null).
    /// </summary>
    /// <param name="result">The result of a <see cref="ViewEdit"/> operation.</param>
    /// <param name="kind">The kind of the edit.</param>
    /// <param name="shared">The group descriptor of the run that the edit continues, or null for a new step.</param>
    /// <param name="typedSpace">Whether the typed text is a space.</param>
    /// <param name="offerSource">Offer local editing for ambiguous source edits. Explicit formatting commands report their own errors.</param>
    private void ApplyViewEdit(ViewEditResult result, RunKind kind, object? shared, bool typedSpace, bool offerSource = true)
    {
        // The keys and the paste are refused in read mode before they get here; this keeps a read-mode window from writing the buffer anyway.
        if (_reading)
        {
            RefuseReadOnly();
            return;
        }

        switch (result)
        {
            case ViewEditResult.Refusal refusal:
                EndRun();
                if (offerSource && refusal.Message.Length != 0 && EditLocalSource()) break;
                ShowMessage(refusal.Message, error: true);
                break;
            case ViewEditResult.Pending pending:
                _view.SetPending(pending);
                _run = new ViewRun(kind, Group: null, _view.CursorOffset, typedSpace);
                break;
            case ViewEditResult.Move move:
                _view.PlaceCaret(move.Caret, null);
                break;
            case ViewEditResult.Replacement replacement:
                WriteReplacement(replacement, kind, shared, typedSpace);
                break;
        }
    }

    /// <summary>
    /// Writes a replacement of the buffer as one undo step, renders the view from the new text, and puts the caret where the edit left it. The
    /// step continues <paramref name="shared"/>'s group when it is not null.
    /// </summary>
    /// <param name="edit">The replacement.</param>
    /// <param name="kind">The kind of the edit.</param>
    /// <param name="shared">The group descriptor of the run that the edit continues, or null for a new step.</param>
    /// <param name="typedSpace">Whether the typed text is a space.</param>
    private void WriteReplacement(ViewEditResult.Replacement edit, RunKind kind, object? shared, bool typedSpace,
        EditableText? before = null, EditableText? after = null, SourceFragments? projection = null)
    {
        edit = SeparateFollowingParagraph(edit);
        var group = shared as EditHistory ?? new EditHistory(this, new(before ?? _view.Leaf, _fragments, _saveGeneration));
        UndoStack stack = _editor.Buffer.UndoStack;
        if (shared is null)
        {
            stack.StartUndoGroup(group);
        }
        else
        {
            stack.StartContinuedUndoGroup(group);
        }

        try
        {
            _editor.Buffer.Replace(edit.Start, edit.Length, edit.Text);
            if (projection != null && projection.Length == _fragments.Length) _fragments = projection;
            group.After = new(after, _fragments, _saveGeneration);
            if (shared is null) stack.PushOptional(group);
        }
        finally
        {
            stack.EndUndoGroup();
        }
        RenderBuffer(edit.Caret);
        RefreshDirty();

        // A pending block that the edit holds (the block its last character was) is drawn where the caret is, and the next typed character writes it.
        // A run does not go on from it: the next edit starts a step of its own.
        _view.SetPending(edit.Then);
        if (typedSpace && edit.Then is null && _view.InsertionOffset != edit.Caret && !_view.IsEditableWhitespaceOffset(edit.Caret - 1))
        {
            ActivateEmptyPosition(edit.Caret, " ");
        }
        _run = edit.Then is null ? new ViewRun(kind, group, _view.CursorOffset, typedSpace) : null;
        ShowStatus();
    }
}
