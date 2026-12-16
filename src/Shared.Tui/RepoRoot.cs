using Shared.Core;

namespace Shared.Tui;

/// <summary>
/// Finds the git repository a folder lies in, for the picker's colouring of a directory. Pure apart from <see cref="HasGitEntry"/>,
/// which is the file system's check; <see cref="Outermost"/> takes the check as a parameter.
/// </summary>
public static class RepoRoot
{
    /// <summary>
    /// The outermost folder, from <paramref name="directory"/> up to the file system root, that <paramref name="hasGit"/> reports as a
    /// repository, or null when none does. A repository nested in another (a submodule, a worktree's folder inside a checkout) is
    /// therefore reported as its outermost enclosing folder. The walk uses the Path APIs, so drive roots and UNC shares end it.
    /// </summary>
    /// <param name="directory">The directory to start from. It is included in the walk.</param>
    /// <param name="hasGit">Whether a folder holds a <c>.git</c> entry.</param>
    public static string? Outermost(string directory, Func<string, bool> hasGit)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(hasGit);

        if (directory.Length == 0)
        {
            return null;
        }

        string? outermost = null;
        for (string? folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
             folder is not null;
             folder = Path.GetDirectoryName(folder))
        {
            if (hasGit(folder))
            {
                outermost = folder;
            }
        }

        return outermost;
    }

    /// <summary>
    /// The nearest folder, from <paramref name="directory"/> up to the file system root, that <paramref name="hasGit"/> reports as a
    /// repository, or null when none does. Unlike <see cref="Outermost"/>, a repository nested in another is reported as itself, which is
    /// what a view of one repository's files wants: the files of a submodule belong to the submodule.
    /// </summary>
    /// <param name="directory">The directory to start from. It is included in the walk.</param>
    /// <param name="hasGit">Whether a folder holds a <c>.git</c> entry.</param>
    public static string? Nearest(string directory, Func<string, bool> hasGit)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(hasGit);

        if (directory.Length == 0)
        {
            return null;
        }

        for (string? folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
             folder is not null;
             folder = Path.GetDirectoryName(folder))
        {
            if (hasGit(folder))
            {
                return folder;
            }
        }

        return null;
    }

    /// <summary>Whether a folder holds a <c>.git</c> entry (see <see cref="GitEntry.Exists"/>).</summary>
    /// <param name="folder">The folder to look in.</param>
    public static bool HasGitEntry(string folder) => GitEntry.Exists(folder);
}
