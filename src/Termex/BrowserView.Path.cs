namespace Termex;

/// <summary>The typed path of the active pane: opening what it names, and resolving it.</summary>
internal sealed partial class BrowserView
{
    // Enter in the path: an existing folder is shown in the list, an existing file is opened, and anything else is reported and left as typed.
    private void OpenTypedPath()
    {
        BrowserPane pane = _active;
        string typed = pane.PathBox.Text.Trim();
        string? resolved = ResolvePath(typed, Folder);
        if (resolved is not null && Directory.Exists(resolved))
        {
            pane.List.Open(resolved);
            pane.List.SetFocus();
            return;
        }

        if (resolved is not null && File.Exists(resolved))
        {
            // The list has the focus when the user comes back from the document.
            pane.List.SetFocus();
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
    /// <param name="trimText">False when creating an entry so spaces in its name are preserved.</param>
    internal static string? ResolvePath(string typed, string folder, bool trimText = true)
    {
        try
        {
            string text = trimText ? typed.Trim() : typed;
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
}
