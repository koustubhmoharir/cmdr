namespace Mdedit.Tui;

/// <summary>
/// The display choices of one run of the application, shared by every window of the run's tabs: a choice is kept for the run and is not saved
/// to disk. The factory of the Markdown tabs holds it.
/// </summary>
internal sealed class DisplayOptions
{
    /// <summary>
    /// Whether the source lines are numbered: the gutter at the left of the document in both modes (see <see cref="MainWindow"/>). On by
    /// default, and toggled with Alt+L.
    /// </summary>
    public bool LineNumbers { get; set; } = true;
}
