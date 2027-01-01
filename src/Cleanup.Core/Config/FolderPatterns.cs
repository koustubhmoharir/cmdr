using System.Text.RegularExpressions;
using Shared.Core;

namespace Cleanup.Core.Config;

/// <summary>Expands folder patterns: a full path in which a name may hold <c>*</c>, which stands for any characters of that name.</summary>
internal static class FolderPatterns
{
    /// <summary>
    /// The existing folders that the patterns match, each once, in the order of the patterns. A name without <c>*</c> must be a folder; a
    /// link is not followed through a pattern, so the folders it names are not matched. A folder that cannot be listed matches nothing.
    /// </summary>
    public static IReadOnlyList<string> Existing(IEnumerable<string> patterns)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(PathComparison.Comparer);
        foreach (string pattern in patterns)
        {
            foreach (string folder in Expand(pattern))
            {
                if (seen.Add(folder))
                {
                    found.Add(folder);
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The folders that cannot be listed and so hide what a pattern names: the folders it matches, a folder whose names a <c>*</c> stands for,
    /// and the nearest existing folder above one that is not seen. A folder that is only missing is not one of them.
    /// </summary>
    public static IEnumerable<string> Unlistable(string pattern)
    {
        var blocked = new List<string>();
        string root = Path.GetPathRoot(pattern) ?? string.Empty;
        var current = new List<string> { root };
        foreach (string name in pattern[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = new List<string>();
            foreach (string folder in current)
            {
                if (name.Contains('*'))
                {
                    if (CanList(folder))
                    {
                        next.AddRange(Children(folder, name));
                    }
                    else
                    {
                        blocked.Add(folder);
                    }
                }
                else
                {
                    string child = Path.Join(folder, name);
                    if (!Directory.Exists(child))
                    {
                        if (!CanList(folder))
                        {
                            blocked.Add(folder);
                        }
                    }
                    else if (!OperatingSystem.IsWindows() || IsPlainFolder(child))
                    {
                        next.Add(child);
                    }
                }
            }

            current = next;
        }

        blocked.AddRange(current.Where(folder => !CanList(folder)));
        return blocked;
    }

    // Whether a folder that exists can be listed. One that is not there (an empty drive, say) hides nothing.
    private static bool CanList(string folder)
    {
        if (folder.Length == 0)
        {
            return true;
        }

        try
        {
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether a name matches a pattern, whose <c>*</c> stands for any characters and <c>?</c> for one. Case follows the file system.</summary>
    public static bool NameMatches(string name, string pattern)
    {
        if (!pattern.Contains('*') && !pattern.Contains('?'))
        {
            return PathComparison.Comparer.Equals(name, pattern);
        }

        string body = string.Concat(pattern.Select(c => c switch
        {
            '*' => ".*",
            '?' => ".",
            _ => Regex.Escape(c.ToString()),
        }));
        var options = RegexOptions.CultureInvariant | (PathComparison.Comparer.Equals("a", "A") ? RegexOptions.IgnoreCase : RegexOptions.None);
        return Regex.IsMatch(name, "^" + body + "$", options);
    }

    private static IEnumerable<string> Expand(string pattern)
    {
        string root = Path.GetPathRoot(pattern) ?? string.Empty;
        string[] names = pattern[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = new List<string> { root };
        foreach (string name in names)
        {
            var next = new List<string>();
            foreach (string folder in current)
            {
                if (name.Contains('*'))
                {
                    next.AddRange(Children(folder, name));
                }
                else
                {
                    string child = Path.Join(folder, name);
                    if (Directory.Exists(child) && (!OperatingSystem.IsWindows() || IsPlainFolder(child)))
                    {
                        next.Add(child);
                    }
                }
            }

            current = next;
        }

        return current.Where(folder => folder.Length > 0 && Directory.Exists(folder));
    }

    private static bool IsPlainFolder(string path) =>
        (new DirectoryInfo(path).Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0;

    private static IEnumerable<string> Children(string folder, string pattern)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateDirectories(folder)
                .Where(child => IsPlainFolder(child) && NameMatches(Path.GetFileName(child), pattern))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
