namespace Termex;

/// <summary>
/// The display choices shared by every text editor: the workspace saves and restores them. The factory of the text tabs holds them, and each
/// editor applies them when it is made and when its tab is shown again.
/// </summary>
internal sealed class TextDisplayOptions
{
    /// <summary>
    /// Whether the lines are numbered: the editor's gutter at the left of the text. On by default, and toggled with Alt+L (see
    /// <see cref="TextEditorView.LineNumbersKey"/>).
    /// </summary>
    public bool LineNumbers { get; set; } = true;
}
