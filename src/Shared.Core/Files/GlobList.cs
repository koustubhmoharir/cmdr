namespace Shared.Core;

/// <summary>
/// The comma-separated globs of a find row's include or exclude field. Each glob is a gitignore line relative to the searched folder, with the
/// same anchoring rules: a glob without a slash matches a name at any depth, and one with a slash is anchored to the searched folder.
/// </summary>
/// <remarks>
/// <para>
/// A glob here is never negated: a leading <c>!</c> is an ordinary character, so <c>!old</c> matches a name that starts with <c>!</c>. A glob that
/// starts with <c>#</c> is no glob, as a comment line is none in a gitignore file, and it is dropped.
/// </para>
/// <para>
/// Items are split at commas, except a comma inside a bracket class (<c>[a,b]</c>) or one that a backslash escapes. Each item is trimmed, and an
/// empty one is skipped.
/// </para>
/// </remarks>
public sealed class GlobList
{
    private readonly GlobPattern[] _patterns;

    private GlobList(GlobPattern[] patterns)
    {
        _patterns = patterns;
    }

    /// <summary>Whether the list holds no glob. An empty include field includes every file, and an empty exclude field excludes nothing.</summary>
    public bool IsEmpty => _patterns.Length == 0;

    /// <summary>Parses the text of a field. Letter case follows <see cref="PathComparison"/>.</summary>
    /// <param name="text">The text the user typed, such as <c>*.cs, docs/**</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    public static GlobList Parse(string text)
    {
        return Parse(text, GlobCase.Default);
    }

    /// <summary>Parses the text of a field with the given letter case.</summary>
    internal static GlobList Parse(string text, bool ignoreCase)
    {
        ArgumentNullException.ThrowIfNull(text);

        var patterns = new List<GlobPattern>();
        foreach (string item in SplitItems(text))
        {
            string glob = item.Trim();
            if (glob.Length > 0
                && GlobPattern.Parse(glob, ignoreCase, fastPaths: true, allowNegation: false, out GlobPattern? pattern)
                && pattern is not null)
            {
                patterns.Add(pattern);
            }
        }

        return new GlobList(patterns.ToArray());
    }

    /// <summary>
    /// Whether the entry itself matches one of the globs. It is used for the exclude field: a folder that matches is not entered, and a file that
    /// matches is left out.
    /// </summary>
    /// <param name="relativePath">The path relative to the searched folder, with <c>/</c> between names.</param>
    /// <param name="isFolder">Whether the entry is a folder.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is <c>null</c>.</exception>
    public bool MatchesEntry(string relativePath, bool isFolder)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        foreach (GlobPattern pattern in _patterns)
        {
            if (pattern.Matches(relativePath, isFolder))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a file is included by the globs of the include field: the file matches one of them, or one of its ancestor folders does as a folder.
    /// That makes <c>src</c>, <c>src/</c> and <c>docs/**</c> include what a user expects. The caller checks <see cref="IsEmpty"/> first, as an
    /// empty list includes nothing here.
    /// </summary>
    /// <param name="relativePath">The path of the file relative to the searched folder, with <c>/</c> between names.</param>
    /// <exception cref="ArgumentNullException"><paramref name="relativePath"/> is <c>null</c>.</exception>
    public bool IncludesFile(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        foreach (GlobPattern pattern in _patterns)
        {
            if (pattern.Matches(relativePath, isFolder: false))
            {
                return true;
            }
        }

        for (int slash = relativePath.IndexOf('/'); slash >= 0; slash = relativePath.IndexOf('/', slash + 1))
        {
            string ancestor = relativePath[..slash];
            foreach (GlobPattern pattern in _patterns)
            {
                if (pattern.Matches(ancestor, isFolder: true))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The items of the text: the parts between commas that are not inside a bracket class or escaped.</summary>
    private static List<string> SplitItems(string text)
    {
        var items = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                i++; // the escaped character, a comma included, stays in the item
            }
            else if (c == '[')
            {
                int end = GlobMatcher.ClassEnd(text, i);
                if (end >= 0)
                {
                    i = end;
                }
            }
            else if (c == ',')
            {
                items.Add(text[start..i]);
                start = i + 1;
            }
        }

        items.Add(text[start..]);
        return items;
    }
}
