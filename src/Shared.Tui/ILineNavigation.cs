namespace Shared.Tui;

/// <summary>
/// An editor that can go to a line and a column. The browser's content find opens a file at the line that matched through it, and an editor that is
/// not one is opened as the browser opens a file.
/// </summary>
public interface ILineNavigation
{
    /// <summary>
    /// Goes to a line and a column of the text, and shows the caret there. A line is clamped to the lines of the text, and a column to the length
    /// of its line. Raised on the UI thread.
    /// </summary>
    /// <param name="line">The line, counted from 1.</param>
    /// <param name="column">The column, counted from 0 in UTF-16 units.</param>
    void GoToLine(int line, int column);
}
