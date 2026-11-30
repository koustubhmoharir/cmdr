namespace Shared.Tui;

/// <summary>One row of the File path dialog: what the path is relative to (the label) and the text the row copies.</summary>
/// <param name="Label">The label of the row, such as <c>Relative to repository cmdr</c> or <c>Absolute</c>.</param>
/// <param name="Text">The path as the row shows it and copies it: with <c>/</c> as the separator.</param>
public sealed record FilePathEntry(string Label, string Text);

/// <summary>
/// The paths of a file that the File path dialog offers: relative to the outermost git repository that holds the file (or else to the current
/// directory, when the file lies inside it), absolute, and the bare name. Pure apart from the <c>hasGit</c> check the caller passes in, so the
/// rows are tested without a file system. Every path uses <c>/</c> as the separator, also on Windows.
/// </summary>
public static class FilePaths
{
    /// <summary>
    /// The rows for a file, in order: the relative path (only when the file is in a git repository, or lies inside
    /// <paramref name="currentDirectory"/>), the absolute path and the file name. Relative paths are taken from the outermost repository
    /// (see <see cref="RepoRoot.Outermost"/>), so a file in a nested repository is relative to the outer one.
    /// </summary>
    /// <param name="path">The file's path, relative or absolute.</param>
    /// <param name="currentDirectory">The current directory, that a file outside every repository is relative to when it lies inside it.</param>
    /// <param name="hasGit">Whether a folder holds a <c>.git</c> entry (see <see cref="RepoRoot.HasGitEntry"/>).</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<FilePathEntry> Describe(string path, string currentDirectory, Func<string, bool> hasGit)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(currentDirectory);
        ArgumentNullException.ThrowIfNull(hasGit);

        string full = Path.GetFullPath(path);
        var entries = new List<FilePathEntry>();

        if (RelativeEntry(full, currentDirectory, hasGit) is { } relative)
        {
            entries.Add(relative);
        }

        entries.Add(new FilePathEntry("Absolute", Slashes(full)));
        entries.Add(new FilePathEntry("Name", Path.GetFileName(full)));
        return entries;
    }

    // The relative row: to the outermost repository that holds the file, else to the current directory when the file is inside it. Null when
    // the file is in neither.
    private static FilePathEntry? RelativeEntry(string full, string currentDirectory, Func<string, bool> hasGit)
    {
        string? directory = Path.GetDirectoryName(full);
        if (directory is not null && RepoRoot.Outermost(directory, hasGit) is { } repository)
        {
            string name = Path.GetFileName(repository);
            if (name.Length == 0)
            {
                name = repository;
            }

            return Inside(repository, full) is { } inRepository
                ? new FilePathEntry($"Relative to repository {name}", Slashes(inRepository))
                : null;
        }

        string cwd = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        return Inside(cwd, full) is { } inCwd ? new FilePathEntry("Relative to current directory", Slashes(inCwd)) : null;
    }

    // The path of a file relative to a folder, when the file is inside the folder: the relative path is neither rooted nor climbs out with a
    // ".." segment. A file named "..x" is inside. Null when it is not.
    private static string? Inside(string folder, string full)
    {
        string relative = Path.GetRelativePath(folder, full);
        if (Path.IsPathRooted(relative))
        {
            return null;
        }

        string firstSegment = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        return firstSegment == ".." ? null : relative;
    }

    // The separator of the rows is "/": a Windows path's backslashes become it. On Linux the directory separator is already "/", and a
    // backslash in a file name is kept.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
}
