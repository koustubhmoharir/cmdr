using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

/// <summary>
/// Go to line, in both modes: Ctrl+G opens the <see cref="GoToLineDialog"/> with the caret's line in its field, and the line chosen is gone to
/// as a heading is (see <c>GoToHeading</c> in <c>MainWindow.Outline.cs</c>): in view mode the view's caret goes to the line's first rendered
/// character, and in edit mode the editor's caret goes to the line's start, with the folds that hide it opened.
/// </summary>
/// <remarks>
/// <para>
/// <b>Typing.</b> Going to a line ends the typing run and drops a pending insertion, as a command does. A cancelled dialog changes nothing,
/// including the run.
/// </para>
/// <para>
/// <b>Search.</b> An open search stays open, as it does for the outline.
/// </para>
/// </remarks>
internal sealed partial class MainWindow : ILineNavigation
{
    /// <summary>The key that goes to a line, in both modes.</summary>
    internal static readonly Key GoToLineKey = Key.G.WithCtrl;

    /// <summary>
    /// The window's go-to-line key: Ctrl+G, in both modes. Returns false for a key it does not bind.
    /// </summary>
    private bool HandleGoToLineKey(Key key)
    {
        if (key != GoToLineKey)
        {
            return false;
        }

        ShowGoToLine();
        return true;
    }

    /// <summary>
    /// Opens the dialog with the caret's line, and goes to the line chosen. The line is the start of that line in the buffer, which is the
    /// same text in both modes.
    /// </summary>
    private void ShowGoToLine()
    {
        int caret = _editing ? _editor.CaretOffset : _view.CursorOffset;
        int current = _editor.Buffer.GetLocation(caret).Line;

        // The dialog is in this window's tab. The buffer cannot change while it is open: its keys go to the dialog, and the external check waits.
        GoToLineDialog.Ask(Ui, this, current, _editor.Buffer.LineCount, line =>
        {
            if (line is not { } chosen)
            {
                return;
            }

            ReleaseTypingFor(GoToLineKey);
            GoToHeading(_editor.Buffer.GetLineByNumber(chosen).Offset);
        });
    }

    /// <summary>
    /// Goes to a line and a column, as the dialog's line does, from outside the window (the browser's content find). The line is clamped to the
    /// document's lines, and the column to the length of its line. Before the view has a width, the view keeps the place for its first layout.
    /// </summary>
    /// <param name="line">The line, counted from 1.</param>
    /// <param name="column">The column, counted from 0 in UTF-16 units.</param>
    public void GoToLine(int line, int column)
    {
        var target = _editor.Buffer.GetLineByNumber(Math.Clamp(line, 1, _editor.Buffer.LineCount));
        ReleaseTypingFor(GoToLineKey);
        GoToHeading(target.Offset + Math.Clamp(column, 0, target.Length));
    }
}
