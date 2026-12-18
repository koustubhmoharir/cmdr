namespace Termex;

/// <summary>
/// The display choices of one run of the application, shared by every text editor the run opens: a choice is kept for the run and is not saved
/// to disk. The factory of the text tabs holds it, and each editor applies it when it is made and when its tab is shown again.
/// </summary>
internal sealed class TextDisplayOptions
{
    /// <summary>
    /// Whether the lines are numbered: the editor's gutter at the left of the text. On by default, and toggled with Alt+L (see
    /// <see cref="TextEditorView.LineNumbersKey"/>).
    /// </summary>
    public bool LineNumbers { get; set; } = true;
}
