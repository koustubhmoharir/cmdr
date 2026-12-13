using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>The path row: typing a path to open a folder or file, and the completion of names.</summary>
internal sealed partial class BrowserView
{
    // Ctrl+L: the path takes the focus with its text selected, so that a new path replaces the folder.
    private void FocusPath()
    {
        _path.SetFocus();
        _path.SelectAll();
    }

    // Enter in the path: an existing folder is shown in the list, an existing file is opened, and anything else is reported and left as typed.
    private void OpenTypedPath()
    {
        string typed = _path.Text.Trim();
        string? resolved = ResolvePath(typed, Folder);
        if (resolved is not null && Directory.Exists(resolved))
        {
            _list.Open(resolved);
            _list.SetFocus();
            return;
        }

        if (resolved is not null && File.Exists(resolved))
        {
            // The list has the focus when the user comes back from the document.
            _list.SetFocus();
            _host.OpenFile(resolved);
            return;
        }

        _host.ShowInfo($"{typed} does not exist.");
    }

    /// <summary>
    /// The full path that typed text names: relative text is resolved against the folder, and "~" or "~/x" against the home folder. Null when the
    /// text is not a usable path. Pure apart from the home folder.
    /// </summary>
    /// <param name="typed">The text typed. Blank means the folder itself.</param>
    /// <param name="folder">The folder that relative text is resolved against.</param>
    internal static string? ResolvePath(string typed, string folder)
    {
        try
        {
            string text = typed.Trim();
            if (text.Length == 0) return Path.GetFullPath(folder);
            if (text == "~" || (text.Length > 1 && text[0] == '~' && IsSeparator(text[1])))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string rest = text[1..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                text = rest.Length == 0 ? home : Path.Combine(home, rest);
            }

            return Path.GetFullPath(text, folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;

    // The path's field. Its completion would take the first Esc to drop a suggestion, which the user may not even have seen, so Esc goes past it to
    // the browser.
    private sealed class PathField : TextField
    {
        protected override bool OnKeyDown(Key key) => key != Key.Esc && base.OnKeyDown(key);
    }
}
