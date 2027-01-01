using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// Inline code, in view mode and edit mode (see <see cref="InlineCode"/>): Ctrl+' makes the selection inline code. Without a selection it
/// asks for the text, which replaces the code the caret is in, or is inserted at the caret. In read mode the key is refused as the other
/// editing keys are, and in the search field it does nothing.
/// </summary>
/// <remarks>
/// <para>
/// <b>Undo.</b> What is written is one undo step, and it ends the typing run. A refusal and a cancelled dialog change nothing.
/// </para>
/// <para>
/// <b>The caret</b> ends after the written code. The view has no stop between a code and the text typed after it, so there it is on the next
/// shown character, or at the line's end.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>The key that writes inline code, in view mode and edit mode.</summary>
    internal static readonly Key InlineCodeKey = new Key('\'').WithCtrl;

    /// <summary>The message when the text changed while the dialog was open.</summary>
    internal const string ChangedUnderDialog = "The text changed; no code was written";

    /// <summary>The message for a code that holds a tab: the dialog's field would drop it.</summary>
    internal const string TabInCode = "This code has a tab, which the field can't hold; change it in the source";

    /// <summary>The title of the dialog that asks for the text of a code.</summary>
    internal const string InlineCodeTitle = "Inline code";

    private void WriteInlineCode()
    {
        if (_editing)
        {
            InlineCodeInSource();
        }
        else
        {
            InlineCodeInView();
        }
    }

    private void InlineCodeInSource()
    {
        // The included files are left out: the edit is verified by parsing the buffer's own text.
        RenderDocument document = _syntax.Parse(_editor.Buffer.Text);
        if (_editor.HasSelection)
        {
            int start = _editor.SelectionStart;
            int end = _editor.SelectionEnd;
            ApplySourceCode(InlineCode.Replace(_syntax, document, start, end, _editor.Buffer.GetText(start, end - start)));
            return;
        }

        int caret = _editor.CaretOffset;
        InlineCodeSpan? found = InlineCode.At(document, caret, inView: false);
        AskInlineCode(found?.Text, code => ApplySourceCode(
            InlineCode.Replace(_syntax, document, found?.Start ?? caret, found?.End ?? caret, code)));
    }

    private void InlineCodeInView()
    {
        if (RefusedOnFoldedHead() || IsAsciidoc && ProtectedAsciidoc())
        {
            return;
        }

        RenderDocument document = _view.Document;
        if (_view.SelectionRange is { } selection)
        {
            InlineCodeTarget target = InlineCode.ViewSelection(document, selection.Start, selection.End);
            ApplyViewCode(target.Refusal is { } message
                ? new ViewEditResult.Refusal(message)
                : InlineCode.Replace(_syntax, document, target.Start, target.End, target.Text, alignTables: !IsAsciidoc));
            return;
        }

        EndRun();
        int caret = _view.CursorOffset;
        if (HasEmptyPosition || _view.IsEditableWhitespaceOffset(caret - 1))
        {
            int at = EmptyOffset ?? caret;
            AskInlineCode(null, code => ApplyViewCode(InlineCode.Replace(_syntax, document, at, at, code)));
            return;
        }

        // A held space or a new block is written in front of the code, so the caret is then in no code.
        ViewEditResult.Pending? pending = _view.Pending;
        InlineCodeSpan? found = pending is null ? InlineCode.At(document, caret, inView: true) : null;
        AskInlineCode(found?.Text, code => ApplyViewCode(found is null
            ? InlineCode.ViewInsert(_syntax, document, caret, code, pending)
            : InlineCode.Replace(_syntax, document, found.Start, found.End, code, alignTables: !IsAsciidoc)));
    }

    /// <summary>
    /// Asks for the text of a code and writes it. An empty text writes nothing, and neither does the text the code already shows, which
    /// keeps the markup inside it. A code with a tab is not asked about: the field drops tabs, so the answer would lose them.
    /// </summary>
    /// <param name="current">The text of the code the caret is in, or null.</param>
    /// <param name="write">Writes the answer.</param>
    private void AskInlineCode(string? current, Action<string> write)
    {
        if (current is not null && current.Contains('\t'))
        {
            ShowMessage(TabInCode, error: true);
            return;
        }

        int version = _editor.Version;
        TextInputDialog.Ask(Ui, this, InlineCodeTitle, current ?? string.Empty, code =>
        {
            if (string.IsNullOrEmpty(code) || code == current)
            {
                return;
            }

            // The offsets are those of the text the dialog was opened on.
            if (_editor.Version != version)
            {
                ShowMessage(ChangedUnderDialog, error: true);
                return;
            }

            write(code);
        });
    }

    private void ApplySourceCode(ViewEditResult result)
    {
        switch (result)
        {
            case ViewEditResult.Refusal { Message.Length: > 0 } refusal:
                ShowMessage(refusal.Message, error: true);
                break;
            case ViewEditResult.Replacement edit:
                UndoStack stack = _editor.Buffer.UndoStack;
                stack.StartUndoGroup(new object());
                _editor.Buffer.Replace(edit.Start, edit.Length, edit.Text);
                stack.EndUndoGroup();
                _editor.PlaceCaret(edit.Caret, null);
                break;
        }
    }

    private void ApplyViewCode(ViewEditResult result)
    {
        if (result is ViewEditResult.Refusal { Message.Length: 0 })
        {
            return;
        }

        ApplyViewEdit(result, RunKind.Structure, shared: null, typedSpace: false, offerSource: false);
        if (result is ViewEditResult.Replacement edit)
        {
            _view.PlaceCaret(InlineCode.ViewStop(_view.Document, edit.Caret), null);
        }

        EndRun();
    }
}
