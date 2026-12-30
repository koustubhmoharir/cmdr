namespace Shared.Tui.Files;

/// <summary>A path as the user types it.</summary>
public static class TypedPath
{
    /// <summary>
    /// The full path that typed text names: relative text is resolved against the folder, and "~" or "~/x" against the home folder. Null when the
    /// text is not a usable path. Pure apart from the home folder.
    /// </summary>
    /// <param name="typed">The text typed. Blank means the folder itself.</param>
    /// <param name="folder">The folder that relative text is resolved against.</param>
    /// <param name="trimText">False when creating an entry so spaces in its name are preserved.</param>
    public static string? Resolve(string typed, string folder, bool trimText = true)
    {
        ArgumentNullException.ThrowIfNull(typed);
        ArgumentNullException.ThrowIfNull(folder);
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

    /// <summary>Whether a character separates the folders of a path.</summary>
    /// <param name="c">The character.</param>
    public static bool IsSeparator(char c) => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
}
