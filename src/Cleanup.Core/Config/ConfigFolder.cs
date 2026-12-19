using Shared.Core;

namespace Cleanup.Core.Config;

/// <summary>
/// The folder that the relative paths of a configuration start from, and the git repository it is in. A relative path of a configuration in a
/// repository must stay in that repository, so that a file that came with a checkout cannot reach the rest of the disk with one.
/// </summary>
/// <param name="Folder">The physical folder of the file. A file reached through a link counts where it really is.</param>
/// <param name="Repository">The nearest folder at or above it that holds a <c>.git</c>, or null when it is in no repository.</param>
public sealed record ConfigFolder(string Folder, string? Repository)
{
    /// <summary>The folder of a configuration file, which may not exist yet. Only the file system's folders and links are read.</summary>
    /// <param name="configPath">The full path of the file.</param>
    /// <exception cref="IOException">The path cannot be resolved.</exception>
    public static ConfigFolder Of(string configPath)
    {
        string folder = Path.GetDirectoryName(PhysicalPath.Resolve(configPath)) ?? configPath;
        string? repository = folder;
        while (repository is not null && !GitEntry.Exists(repository))
        {
            repository = Path.GetDirectoryName(repository);
        }

        return new ConfigFolder(folder, repository);
    }

    /// <summary>Whether a path stays in the repository, by its text and by where its links lead. True without a repository.</summary>
    public bool Holds(string fullPath)
    {
        if (Repository is null)
        {
            return true;
        }

        try
        {
            return CleanupPaths.IsSameOrInside(fullPath, Repository) && CleanupPaths.IsSameOrInside(PhysicalPath.Resolve(fullPath), Repository);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false; // it cannot be told, so it is not taken
        }
    }
}
