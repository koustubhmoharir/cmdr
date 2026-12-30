using Cleanup.Core.Config;
using Shared.Core;

namespace Smgr;

/// <summary>The names that the configs of the cleanup tab are shown by.</summary>
internal static class CleanupConfigNames
{
    /// <summary>
    /// The name of each path: its folder and file, such as <c>devcontainer/cleanup.json</c>. Paths that would look the same get more parent
    /// folders until they differ, and the full path when there are no more.
    /// </summary>
    /// <param name="paths">Full paths. A path that is given twice has one name.</param>
    public static IReadOnlyDictionary<string, string> Of(IEnumerable<string> paths)
    {
        var parts = paths.Distinct(PathComparison.Comparer).ToDictionary(path => path,
            path => path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries),
            PathComparison.Comparer);
        var depth = parts.Keys.ToDictionary(path => path, _ => 2, PathComparison.Comparer);
        string Name(string path) => depth[path] > parts[path].Length ? path : string.Join('/', parts[path].TakeLast(depth[path]));

        while (true)
        {
            string[] alike = parts.Keys.GroupBy(Name, PathComparison.Comparer).Where(group => group.Count() > 1).SelectMany(group => group)
                .Where(path => depth[path] <= parts[path].Length).ToArray();
            if (alike.Length == 0) break;
            foreach (string path in alike) depth[path]++;
        }

        return parts.Keys.ToDictionary(path => path, Name, PathComparison.Comparer);
    }

    /// <summary>
    /// A name of <see cref="Of"/> made shorter for the tab row, which cuts long titles: a file with the usual name goes by its folder alone.
    /// </summary>
    /// <param name="name">The name.</param>
    public static string Short(string name)
    {
        const string usual = "/" + CleanupConfig.FileName;
        return name.Length > usual.Length && name.EndsWith(usual, StringComparison.Ordinal) ? name[..^usual.Length] : name;
    }
}
