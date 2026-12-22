using Terminal.Gui.App;

namespace Mdedit.Tui;

/// <summary>
/// The application's clipboard as the editors use it: on Windows, macOS and WSL the system clipboard; on Linux the <c>xclip</c>
/// clipboard when that tool is present, and otherwise an in-process clipboard that holds what this session copied or cut.
/// </summary>
internal static class AppClipboard
{
    /// <summary>
    /// Reads the clipboard's text. Returns false, with an empty text, when the application has no clipboard or it cannot be read.
    /// </summary>
    public static bool TryRead(IApplication? app, out string text)
    {
        if (app?.Clipboard is { } clipboard)
        {
            return clipboard.TryGetClipboardData(out text);
        }

        text = string.Empty;
        return false;
    }

    /// <summary>
    /// Writes text to the clipboard, when there is one, so that a paste in this session reads it back. Where the application has no
    /// clipboard this does nothing.
    /// </summary>
    public static void Write(IApplication? app, string text) => app?.Clipboard?.TrySetClipboardData(text);
}
