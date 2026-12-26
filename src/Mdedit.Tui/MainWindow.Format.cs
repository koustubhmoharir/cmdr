using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// Bold and italic (see <see cref="InlineFormatter"/>): Ctrl+B and Ctrl+I format the selection, or take the format off when all of it has it.
/// Without a selection it is the word at the caret. In edit mode, where there is no word, the marks are written around the caret. The
/// text stays selected, so that the other key can follow, and a change is one undo step.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>The key for bold text, in view mode and edit mode.</summary>
    internal static readonly Key BoldKey = Key.B.WithCtrl;

    /// <summary>The key for italic text, in view mode and edit mode.</summary>
    internal static readonly Key ItalicKey = Key.I.WithCtrl;

    private void ToggleFormat(InlineFormat format)
    {
        if (_editing)
        {
            FormatInSource(format);
        }
        else if (!RefusedOnFoldedHead())
        {
            FormatInView(format);
        }
    }

    private void FormatInSource(InlineFormat format)
    {
        // The included files are left out, as for inline code.
        string text = _editor.Buffer.Text;
        FormatSource source = FormatSource.Of(_syntax, text);
        int caret = _editor.CaretOffset;
        bool selected = _editor.HasSelection;
        bool backwards = selected && caret == _editor.SelectionStart;
        FormatResult result = selected
            ? InlineFormatter.Toggle(_syntax, source, _editor.SelectionStart, _editor.SelectionEnd, format)
            : InlineFormatter.ToggleAt(_syntax, source, caret, format, canType: true);
        if (result.Refusal is { } message)
        {
            ShowMessage(message, error: true);
            return;
        }

        if (result.Text != text)
        {
            ApplySourceCode(result.ChangeOf(text));
        }

        PlaceFormatted(_editor.PlaceCaret, result, selected, backwards);
    }

    private void FormatInView(InlineFormat format)
    {
        if (IsAsciidoc && ProtectedAsciidoc()) return;
        if (IsAsciidoc && _view.SelectionRange is null)
        {
            SetTypingStyle(style => format.Kind == InlineFormatKind.Bold
                ? style with { Bold = !style.Bold } : style with { Italic = !style.Italic });
            return;
        }

        if (_view.SelectionRange is null && (CanPlanTyping() || HasEmptyPosition))
        {
            ToggleTypingFormat(format);
            return;
        }

        EndRun();
        _view.SetPending(null);
        string text = _view.Document.Text;
        var source = new FormatSource(text, _view.Document, changed => FormatSource.Of(_syntax, changed));
        int caret = _view.CursorOffset;
        SourceRange? selection = _view.SelectionRange;
        FormatResult result = selection is { } range
            ? InlineFormatter.Toggle(_syntax, source, range.Start, range.End, format, alignTables: !IsAsciidoc)
            : InlineFormatter.ToggleAt(_syntax, source, caret, format, canType: false, alignTables: !IsAsciidoc);
        if (result.Refusal is { } message)
        {
            ShowMessage(message, error: true);
            return;
        }

        ApplyViewEdit(result.ChangeOf(text), RunKind.Structure, shared: null, typedSpace: false);
        PlaceFormatted(_view.PlaceCaret, result, selection is not null, backwards: selection is { } old && caret == old.Start);
        EndRun();
    }

    private static void PlaceFormatted(Action<int, int?> place, FormatResult result, bool selected, bool backwards)
    {
        if (selected)
        {
            place(backwards ? result.Start : result.End, backwards ? result.End : result.Start);
        }
        else
        {
            place(result.Caret, null);
        }
    }
}
