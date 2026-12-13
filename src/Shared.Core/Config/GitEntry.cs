namespace Shared.Core;

/// <summary>The check for a git repository's root folder: the folder holds a <c>.git</c> entry.</summary>
public static class GitEntry
{
    /// <summary>
    /// Whether a folder holds a <c>.git</c> entry: a folder (a clone) or a file (a worktree or a submodule). An IO or permission
    /// failure means no entry.
    /// </summary>
    /// <param name="folder">The folder to look in.</param>
    public static bool Exists(string folder)
    {
        try
        {
            return Directory.Exists(Path.Combine(folder, ".git")) || File.Exists(Path.Combine(folder, ".git"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
