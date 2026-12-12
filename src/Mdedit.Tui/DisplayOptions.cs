namespace Mdedit.Tui;

/// <summary>
/// The display choices of one run of the application, shared by every window the run shows: the window of a document, and the
/// window of the next one after Ctrl+O, a followed link or Alt+Left. A choice is kept for the run and is not saved to disk.
/// </summary>
internal sealed class DisplayOptions
{
    /// <summary>
    /// Whether the source lines are numbered: the gutter at the left of the document in both modes (see <see cref="MainWindow"/>). On by
    /// default, and toggled with Alt+L.
    /// </summary>
    public bool LineNumbers { get; set; } = true;

    /// <summary>
    /// Whether the window opens in read mode: the rendered view, read-only (see <see cref="MainWindow"/>). Off by default. A new file or a
    /// large file still opens in edit mode. The window keeps the choice up to date as the user switches modes (on when it enters read mode,
    /// off when it enters view mode or edit mode), so the next window of the run opens in the same kind of mode.
    /// </summary>
    public bool ReadMode { get; set; }
}
