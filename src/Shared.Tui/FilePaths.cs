namespace Shared.Tui;

/// <summary>What a path of a file is: the file's name, its path relative to a folder, or its absolute path.</summary>
public enum FilePathKind
{
    /// <summary>The file's name.</summary>
    Name,

    /// <summary>The path relative to the outermost git repository that holds the file, or else to the current directory.</summary>
    Relative,

    /// <summary>The full path.</summary>
    Absolute,
}

/// <summary>One path of a file: its kind and its text, which the file path menu copies.</summary>
/// <param name="Kind">What the path is (see <see cref="FilePathKind"/>). The menu's item is named for it.</param>
/// <param name="Text">The path as the menu copies it: with <c>/</c> as the separator.</param>
public sealed record FilePathEntry(FilePathKind Kind, string Text);

/// <summary>
/// The paths of a file that the file path menu offers (see <see cref="FilePathMenu"/>): relative to the outermost git repository that holds the file (or else to the current
/// directory, when the file lies inside it), absolute, and the bare name. Pure apart from the <c>hasGit</c> check the caller passes in, so the
/// rows are tested without a file system. Every path uses <c>/</c> as the separator, also on Windows.
/// </summary>
public static class FilePaths
{
    /// <summary>
    /// The paths of a file, in order: the relative path (only when the file is in a git repository, or lies inside
    /// <paramref name="currentDirectory"/>), the absolute path and the file name. Relative paths are taken from the outermost repository
    /// (see <see cref="RepoRoot.Outermost"/>), so a file in a nested repository is relative to the outer one. The relative path is given even
    /// when it is the name; the file path menu leaves that item out.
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

        entries.Add(new FilePathEntry(FilePathKind.Absolute, Slashes(full)));
        entries.Add(new FilePathEntry(FilePathKind.Name, Path.GetFileName(full)));
        return entries;
    }

    // The relative row: to the outermost repository that holds the file, else to the current directory when the file is inside it. Null when
    // the file is in neither.
    private static FilePathEntry? RelativeEntry(string full, string currentDirectory, Func<string, bool> hasGit)
    {
        string? directory = Path.GetDirectoryName(full);
        if (directory is not null && RepoRoot.Outermost(directory, hasGit) is { } repository)
        {
            return Inside(repository, full) is { } inRepository
                ? new FilePathEntry(FilePathKind.Relative, Slashes(inRepository))
                : null;
        }

        string cwd = Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory));
        return Inside(cwd, full) is { } inCwd ? new FilePathEntry(FilePathKind.Relative, Slashes(inCwd)) : null;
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

    /// <summary>
    /// The text cut to <paramref name="columns"/> columns with an ellipsis in the middle, so that both its start and its end stay visible: the
    /// start gets the extra column when the room is odd. Cut at grapheme boundaries. Text that fits is returned unchanged (control characters are
    /// shown as one column each, as <see cref="TextWidth.Clean"/> does).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="columns">The columns it may take.</param>
    public static string CutMiddle(string text, int columns) => CutMiddle(text, columns, out _, out _);

    /// <summary>
    /// The text cut as <see cref="CutMiddle(string, int)"/> cuts it, and which of its characters are kept: the first <paramref name="head"/> characters
    /// of the text start the result, and the last <paramref name="tail"/> characters of it end it, with an ellipsis between them. A text that fits is kept
    /// whole, so its head is all of it and its tail is none. A highlight of the text follows the characters kept.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="columns">The columns it may take.</param>
    /// <param name="head">The number of characters of the text at its start that the result keeps.</param>
    /// <param name="tail">The number of characters of the text at its end that the result keeps.</param>
    public static string CutMiddle(string text, int columns, out int head, out int tail)
    {
        ArgumentNullException.ThrowIfNull(text);

        string shown = TextWidth.Clean(text);
        head = 0;
        tail = 0;
        if (columns <= 0)
        {
            return string.Empty;
        }

        if (TextWidth.Columns(shown) <= columns)
        {
            head = shown.Length;
            return shown;
        }

        const string ellipsis = "…";
        int budget = columns - TextWidth.Columns(ellipsis);
        if (budget <= 0)
        {
            return ellipsis;
        }

        int headBudget = (budget + 1) / 2;
        int tailBudget = budget - headBudget;
        List<(int Offset, int Length, int Width)> graphemes = TextWidth.Graphemes(shown).ToList();

        int headEnd = 0;
        int headWidth = 0;
        foreach ((int offset, int length, int width) in graphemes)
        {
            if (headWidth + width > headBudget)
            {
                break;
            }

            headWidth += width;
            headEnd = offset + length;
        }

        int tailStart = shown.Length;
        int tailWidth = 0;
        for (int i = graphemes.Count - 1; i >= 0; i--)
        {
            (int offset, _, int width) = graphemes[i];
            if (offset < headEnd || tailWidth + width > tailBudget)
            {
                break;
            }

            tailWidth += width;
            tailStart = offset;
        }

        head = headEnd;
        tail = shown.Length - tailStart;
        return shown[..headEnd] + ellipsis + shown[tailStart..];
    }

    /// <summary>Keep the last path segment whole when possible, shortening the directory first.</summary>
    public static (string Directory, string Name) FitPath(string path, int width)
    {
        string shown = TextWidth.Clean(path);
        int start = shown.LastIndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) + 1;
        string name = shown[start..];
        int remaining = width - TextWidth.Columns(name);
        return remaining < 0
            ? ("", TextWidth.Truncate(name, Math.Max(0, width)))
            : (CutMiddle(shown[..start], remaining), name);
    }
}
