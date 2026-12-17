namespace Shared.Core;

/// <summary>What the patterns of an ignore file say about one path.</summary>
public enum IgnoreMatch
{
    /// <summary>No pattern matches the path, so the file does not decide.</summary>
    None,

    /// <summary>The last pattern that matches is an ordinary one, so the path is ignored.</summary>
    Ignored,

    /// <summary>The last pattern that matches is negated, so the path is included even though an earlier rule would ignore it.</summary>
    Included,
}

/// <summary>
/// The patterns of one ignore file, in the order they are written. The file says nothing about the folder it lies in: its owner gives each path
/// relative to that folder. The last pattern that matches a path decides, as in git.
/// </summary>
/// <remarks>An instance never changes after it is made, so it can be shared by many threads.</remarks>
public sealed class IgnoreFile
{
    private readonly GlobPattern[] _patterns;

    private IgnoreFile(GlobPattern[] patterns)
    {
        _patterns = patterns;
    }

    /// <summary>The number of patterns in the file. Blank lines and comments are not patterns.</summary>
    public int PatternCount => _patterns.Length;

    /// <summary>
    /// Parses the text of an ignore file. A byte order mark at its start is skipped, and each line is parsed by <see cref="GlobPattern.TryParse"/>.
    /// </summary>
    /// <param name="text">The text of the file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    public static IgnoreFile Parse(string text)
    {
        return Parse(text, GlobCase.Default);
    }

    /// <summary>
    /// Reads and parses an ignore file. A file that is missing or cannot be read gives null, as an absent file ignores nothing; the
    /// failures are not thrown to the caller.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <c>null</c>.</exception>
    public static IgnoreFile? Read(string path)
    {
        return Read(path, GlobCase.Default);
    }

    /// <summary>Parses the text of an ignore file with the given letter case.</summary>
    internal static IgnoreFile Parse(string text, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(text);

        string body = text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
        var patterns = new List<GlobPattern>();
        foreach (string line in body.Split('\n'))
        {
            if (GlobPattern.Parse(line, ignoreCase, fastPaths: true, allowNegation: true, out GlobPattern? pattern) && pattern is not null)
            {
                patterns.Add(pattern);
            }
        }

        return new IgnoreFile(patterns.ToArray());
    }

    /// <summary>Reads and parses an ignore file with the given letter case. See <see cref="Read(string)"/>.</summary>
    internal static IgnoreFile? Read(string path, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(path);

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null; // missing, a folder, or not readable: the file ignores nothing
        }

        return Parse(text, ignoreCase);
    }

    /// <summary>
    /// The answer of the file for a path: the last pattern that matches decides, and a negated one includes the path.
    /// </summary>
    /// <param name="relativePath">The path relative to the folder of the file, with <c>/</c> between names.</param>
    /// <param name="isFolder">Whether the path is a folder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is <c>null</c>.</exception>
    public IgnoreMatch Match(string relativePath, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        for (int i = _patterns.Length - 1; i >= 0; i--)
        {
            if (_patterns[i].Matches(relativePath, isFolder))
            {
                return _patterns[i].Negated ? IgnoreMatch.Included : IgnoreMatch.Ignored;
            }
        }

        return IgnoreMatch.None;
    }
}
