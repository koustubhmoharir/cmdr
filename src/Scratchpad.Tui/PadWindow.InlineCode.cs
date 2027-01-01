using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Shared.Tui;

namespace Scratchpad.Tui;

/// <summary>
/// Inline code (see <see cref="PadWindow.InlineCodeKey"/>, as in mdedit). With a selection it makes the selected text, or the whole
/// text of the selected items or cells, inline code. Without one inside a text it asks for the text, as mdedit does.
/// </summary>
internal sealed partial class PadWindow
{
    private void WriteInlineCode()
    {
        if (_editor.Cursor is TextCursor text && text.Offset == text.Anchor)
        {
            AskInlineCode();
        }
        else
        {
            Format(_editor.WriteInlineCode);
        }
    }

    /// <summary>
    /// Asks for the text of the code and writes it. An empty text writes nothing, and neither does the text the code already shows. A code
    /// with a tab is not asked about: the field would drop the tab.
    /// </summary>
    private void AskInlineCode()
    {
        string? current = _editor.InlineCodeAtCaret();
        if (current is not null && current.Contains('\t'))
        {
            ShowMessage(MainWindow.TabInCode, error: true);
            return;
        }

        var before = _editor.Pad;
        TextInputDialog.Ask(Ui, this, MainWindow.InlineCodeTitle, current ?? string.Empty, code =>
        {
            if (string.IsNullOrEmpty(code) || code == current)
            {
                return;
            }

            // The offsets are those of the text the dialog was opened on.
            if (!ReferenceEquals(_editor.Pad, before))
            {
                ShowMessage(MainWindow.ChangedUnderDialog, error: true);
                return;
            }

            Format(() => _editor.WriteInlineCodeAtCaret(code));
        });
    }
}
