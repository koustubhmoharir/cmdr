using Shared.Core;

namespace Termex;

/// <summary>
/// Builds the Recent files list as groups of folder trees: the files under the folder the list is relative to, the files of the repository
/// that holds that folder, and all other files (see <see cref="Build"/>). A pure model: the caller passes the recent paths, the pinned paths and
/// the file system's checks in, so the grouping, the flattening and the filter are tested without a file system. The view that draws the groups
/// is a later step.
/// </summary>
internal static class RecentTree
{
    // A folder whose subtree holds fewer files than this gets no node of its own; its files move up (see Build).
    private const int MinFilesForNode = 3;

    /// <summary>
    /// The groups of the list, in the order Folder, Repository, Elsewhere. A group with nothing to show is left out.
    /// <para>
    /// Grouping. Every file is in exactly one group. A file under <paramref name="context"/> is in the Folder group, headed <c>In</c> and the
    /// folder, with the home folder shown as <c>~</c>. Otherwise a file under the nearest repository root of the context is in the Repository
    /// group, headed <c>In repository</c> and the root's folder name. When the context is that root, the Folder group already holds all of its
    /// files, so no Repository group is made. Every other file is in the Elsewhere group, headed <c>Elsewhere</c>. Without a repository there is
    /// no Repository group.
    /// </para>
    /// <para>
    /// Trees. Inside a group the files are placed by their folders relative to the group's base: the context, the repository root, or the file
    /// system root for Elsewhere. In Elsewhere the home folder is one node named <c>~</c>, so a file under home keeps its home-relative path, and
    /// a file elsewhere keeps its path from the file system root (on Windows the drive is the first node). Each folder that holds files is a
    /// node. A node holds its own files and its child folder nodes. Among the own files, pinned files come first, then the others, each part in
    /// recency order. The child folder nodes are ordered by pinned first, then by the recency of their most recent file.
    /// </para>
    /// <para>
    /// Pins. A pinned folder (any path in <paramref name="pinned"/> that is not a file of <paramref name="files"/>) always gets a node, even with no
    /// recent file under it, and it is placed by the same rules as a file: in the Folder group when it is under the context, in the Repository group
    /// when it is under the repository root, else in Elsewhere. A pinned folder equal to the context or to the repository root is that group's
    /// root, so it adds no node of its own, but its group is shown even when empty. A pinned folder that is an ancestor of the context is in
    /// Elsewhere, as a node of its own. A pinned file is an ordinary file that is marked pinned (see <see cref="RecentFileItem.Pinned"/>).
    /// A pinned folder whose path does not exist is marked missing (see <see cref="RecentTreeNode.Missing"/>); it is still shown.
    /// </para>
    /// <para>
    /// Flattening keeps the trees short, and is applied bottom-up to the filtered files, so each rule sees the result of the rules below it. (1) A
    /// folder whose subtree holds fewer than three files gets no node: its files move up into the nearest kept ancestor's own files, with the
    /// path relative to that ancestor (for example <c>sub/b.md</c>), and they keep recency order among the ancestor's own files. A folder that
    /// is pinned, or that holds a pinned folder, is kept whatever its file count, so the pinned folder has its node. (2) A node that then has no
    /// own files and exactly one child node is merged with that child into one node, named by joining the two names with <c>/</c>
    /// (<c>src/Termex</c>); the merged node takes the child's key, files and children, so a chain of such nodes merges into one. A pinned node is
    /// never merged, neither with its child nor into its parent, so its own name stays, and a child that is pinned is not merged into its parent
    /// either: an unpinned parent above a pinned folder merges only down to the pinned folder's parent. A group's root is never merged, because
    /// its name is the header.
    /// </para>
    /// <para>
    /// The filter. When <paramref name="filter"/> is not empty, only files whose file name contains it (ignoring case) are kept, before the groups
    /// are made, so the flattening applies to the filtered set and the tree stays compact. A pinned folder shows only when a matching file is under
    /// it: an empty pinned folder is hidden while filtering, and the group of a pinned context or repository root is not shown for its pin alone.
    /// </para>
    /// </summary>
    /// <param name="files">The recent paths, most recent first. They are absolute and normalized (see <see cref="RecentFiles"/>).</param>
    /// <param name="context">The folder the groups are relative to: the active document's folder, or the browser's folder. Not empty.</param>
    /// <param name="repoRootOf">The nearest repository root at or above a folder, or null when there is none (see <see cref="Shared.Tui.RepoRoot.Nearest"/>).</param>
    /// <param name="exists">Whether a file exists. A file that does not is marked missing, not dropped.</param>
    /// <param name="folderExists">Whether a folder exists. Asked for the pinned folders only, which are marked missing when it is false.</param>
    /// <param name="pinned">The pinned paths (see <see cref="RecentFiles.Pinned"/>). A path that is also one of <paramref name="files"/> is a
    /// pinned file; any other is a pinned folder.</param>
    /// <param name="home">The home folder, shown as <c>~</c>. Not empty.</param>
    /// <param name="filter">The text the file names must contain, or empty for none.</param>
    public static IReadOnlyList<RecentGroup> Build(
        IReadOnlyList<string> files,
        string context,
        Func<string, string?> repoRootOf,
        Func<string, bool> exists,
        Func<string, bool> folderExists,
        IReadOnlySet<string> pinned,
        string home,
        string filter)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(repoRootOf);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(folderExists);
        ArgumentNullException.ThrowIfNull(pinned);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentException.ThrowIfNullOrEmpty(context);
        ArgumentException.ThrowIfNullOrEmpty(home);

        string folder = Normalize(context);
        string homeFolder = Normalize(home);
        string? repository = repoRootOf(folder) is { Length: > 0 } root ? Normalize(root) : null;
        bool filtering = filter.Length > 0;

        Trie folderGroup = NewGroup(RecentGroupKind.Folder);
        Trie repositoryGroup = NewGroup(RecentGroupKind.Repository);
        Trie elsewhereGroup = NewGroup(RecentGroupKind.Elsewhere);

        // The group of a path and the steps to its node in that group. A file's steps end at its folder, and a folder's include the folder itself.
        (Trie Group, List<(string Name, string FullPath)> Steps) Locate(string path, bool isFolder)
        {
            if (PathComparison.Comparer.Equals(path, folder))
            {
                return (folderGroup, []);
            }

            if (Within(folder, path) is { } inFolder)
            {
                return (folderGroup, Steps(folder, inFolder, isFolder));
            }

            if (repository is not null && PathComparison.Comparer.Equals(path, repository))
            {
                return (repositoryGroup, []);
            }

            // A folder that holds the context is an ancestor of it, and goes to Elsewhere even when it is under the repository.
            if (Within(path, folder) is null && repository is not null && Within(repository, path) is { } inRepository)
            {
                return (repositoryGroup, Steps(repository, inRepository, isFolder));
            }

            return (elsewhereGroup, ElsewhereSteps(path, homeFolder, isFolder));
        }

        // The files of the list. A path that is also a pinned path is marked pinned.
        var listed = new HashSet<string>(files, PathComparison.Comparer);
        for (int index = 0; index < files.Count; index++)
        {
            string full = files[index];
            string fileName = Path.GetFileName(full);
            if (!Matches(fileName, filter))
            {
                continue;
            }

            var item = new RecentFileItem(full, string.Empty, fileName, Extension(fileName), !exists(full), pinned.Contains(full));
            (Trie group, List<(string Name, string FullPath)> steps) = Locate(full, isFolder: false);
            Insert(group, steps, index, item);
        }

        // The pinned folders. Without a filter each one gets its node; with a filter it is marked only where a matching file already made its node.
        foreach (string pin in pinned)
        {
            string path = Normalize(pin);
            if (listed.Contains(path))
            {
                continue;
            }

            (Trie group, List<(string Name, string FullPath)> steps) = Locate(path, isFolder: true);
            if (filtering && steps.Count == 0)
            {
                continue;
            }

            MarkPinned(group, steps, create: !filtering);
        }

        var groups = new List<RecentGroup>();
        AddGroup(groups, RecentGroupKind.Folder, "In " + ShortenHome(folder, homeFolder), folderGroup, folder, folderExists);
        if (repository is not null)
        {
            AddGroup(groups, RecentGroupKind.Repository, "In repository " + NameOf(repository), repositoryGroup, repository, folderExists);
        }

        AddGroup(groups, RecentGroupKind.Elsewhere, "Elsewhere", elsewhereGroup, null, folderExists);
        return groups;
    }

    // A group's trie. Its key is the kind's name, which is also the key of the group's node.
    private static Trie NewGroup(RecentGroupKind kind) => new(kind.ToString(), kind.ToString());

    private static void AddGroup(List<RecentGroup> groups, RecentGroupKind kind, string header, Trie group, string? baseFolder, Func<string, bool> folderExists)
    {
        if (group.Files.Count == 0 && group.Children.Count == 0 && !group.Pinned)
        {
            return;
        }

        groups.Add(new RecentGroup(kind, header, Flatten(group, header, groupRoot: true, folderExists), baseFolder));
    }

    // The node of a trie node, flattened: its children are built first (bottom-up), then the merge with a single child is decided.
    private static RecentTreeNode Flatten(Trie node, string name, bool groupRoot, Func<string, bool> folderExists)
    {
        var own = new List<Pending>(node.Files);
        var folders = new List<RecentTreeNode>();
        IOrderedEnumerable<Trie> children = node.Children.Values
            .OrderBy(child => child.Pinned ? 0 : 1)
            .ThenBy(child => child.FirstIndex)
            .ThenBy(child => child.FullPath, StringComparer.Ordinal);
        foreach (Trie child in children)
        {
            // A folder with fewer than three files is dissolved, except a pinned folder, or one holding a pinned folder, which needs its node.
            if (child.Count < MinFilesForNode && !child.HoldsPinned)
            {
                own.AddRange(Collect(child, child.Name + "/"));
            }
            else
            {
                folders.Add(Flatten(child, child.Name, groupRoot: false, folderExists));
            }
        }

        IReadOnlyList<RecentFileItem> items = own
            .OrderBy(pending => pending.Item.Pinned ? 0 : 1)
            .ThenBy(pending => pending.Index)
            .Select(pending => pending.Item)
            .ToList();

        // A pinned folder keeps its own name: it is not merged with its child, and an unpinned parent is not merged with a pinned child.
        bool pinnedNode = !groupRoot && node.Pinned;
        if (!groupRoot && !pinnedNode && items.Count == 0 && folders.Count == 1 && !folders[0].Pinned)
        {
            RecentTreeNode only = folders[0];
            return new RecentTreeNode(only.Key, name + "/" + only.Name, only.Files, only.Folders, only.Pinned, only.Missing);
        }

        return new RecentTreeNode(node.FullPath, name, items, folders, pinnedNode, pinnedNode && !folderExists(node.FullPath));
    }

    // The files under a dissolved folder, with their directory made relative to the kept ancestor by the given prefix.
    private static IEnumerable<Pending> Collect(Trie node, string prefix)
    {
        foreach (Pending pending in node.Files)
        {
            yield return pending with { Item = pending.Item with { Directory = prefix } };
        }

        foreach (Trie child in node.Children.Values)
        {
            foreach (Pending pending in Collect(child, prefix + child.Name + "/"))
            {
                yield return pending;
            }
        }
    }

    // Adds a file to the trie under its folder steps. Every node on the way counts the file, and the first index seen is the most recent.
    private static void Insert(Trie group, List<(string Name, string FullPath)> steps, int index, RecentFileItem item)
    {
        Trie node = group;
        foreach ((string name, string fullPath) in steps)
        {
            if (!node.Children.TryGetValue(fullPath, out Trie? child))
            {
                child = new Trie(name, fullPath);
                node.Children.Add(fullPath, child);
            }

            node = child;
            node.Count++;
            node.FirstIndex = Math.Min(node.FirstIndex, index);
        }

        node.Files.Add(new Pending(index, item));
    }

    // Marks the node of a pinned folder, and every node on the way as holding a pinned folder. When create is false, a missing node is not made.
    private static void MarkPinned(Trie group, List<(string Name, string FullPath)> steps, bool create)
    {
        Trie node = group;
        foreach ((string name, string fullPath) in steps)
        {
            if (!node.Children.TryGetValue(fullPath, out Trie? child))
            {
                if (!create)
                {
                    return;
                }

                child = new Trie(name, fullPath);
                node.Children.Add(fullPath, child);
            }

            child.HoldsPinned = true;
            node = child;
        }

        node.Pinned = true;
        node.HoldsPinned = true;
    }

    // The folder steps of a path in the Elsewhere group. Under home, the first step is the home node named "~". Elsewhere, the first step is
    // the drive on Windows (named "C:"); on Linux the first step is the first folder under "/".
    private static List<(string Name, string FullPath)> ElsewhereSteps(string full, string home, bool includeLast)
    {
        string? underHome = PathComparison.Comparer.Equals(full, home) ? string.Empty : Within(home, full);
        if (underHome is not null)
        {
            var homeSteps = new List<(string Name, string FullPath)> { ("~", home) };
            homeSteps.AddRange(Steps(home, underHome, includeLast));
            return homeSteps;
        }

        string root = Path.GetPathRoot(full) ?? string.Empty;
        var steps = new List<(string Name, string FullPath)>();
        // The root is the first step, so that the path shown starts at it: the drive on Windows ("C:"), and on Unix a step with an empty name, which
        // the "/" that joins it to the next name turns into the leading "/" (/tmp/x.txt).
        string drive = Slashes(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        steps.Add((drive, root));

        steps.AddRange(Steps(root, full[root.Length..], includeLast));
        return steps;
    }

    // The folders from start down to a path, given the path relative to start. The last part is the file's name for a file, so it is left out
    // unless includeLast is set, which is for a folder.
    private static List<(string Name, string FullPath)> Steps(string start, string relative, bool includeLast)
    {
        var steps = new List<(string Name, string FullPath)>();
        if (relative.Length == 0)
        {
            return steps;
        }

        string[] parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        int count = includeLast ? parts.Length : parts.Length - 1;
        string current = start;
        for (int i = 0; i < count; i++)
        {
            current = Path.Combine(current, parts[i]);
            steps.Add((parts[i], current));
        }

        return steps;
    }

    // The path of a file relative to a folder, when the file is inside the folder; otherwise null.
    private static string? Within(string folder, string full)
    {
        string prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        if (full.Length <= prefix.Length)
        {
            return null;
        }

        return PathComparison.Comparer.Equals(full[..prefix.Length], prefix) ? full[prefix.Length..] : null;
    }

    // The header's form of a folder: "~" for home, "~/..." under it, and the path with "/" separators otherwise.
    private static string ShortenHome(string path, string home)
    {
        if (PathComparison.Comparer.Equals(path, home))
        {
            return "~";
        }

        return Within(home, path) is { } rest ? "~/" + Slashes(rest) : Slashes(path);
    }

    // The name of a repository's folder, for its header. A root at the file system root has no name, so its path is used.
    private static string NameOf(string repository)
    {
        string name = Path.GetFileName(repository);
        return name.Length > 0 ? name : Slashes(repository);
    }

    private static bool Matches(string fileName, string filter) =>
        filter.Length == 0 || fileName.Contains(filter, StringComparison.OrdinalIgnoreCase);

    // The extension without its dot, in lower case, so that a view can colour files by it without a case rule of its own.
    private static string Extension(string fileName) => Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // The separator of the displayed paths is "/", as in the file path menu: a Windows path's backslashes become it.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');

    // A file waiting in a node: its index in the recent list (its recency) and its item.
    private sealed record Pending(int Index, RecentFileItem Item);

    // A trie node of one group: a folder, keyed by its full path among its siblings. Count is the number of files in its subtree, and FirstIndex
    // is the index of the most recent of them. Pinned marks a pinned folder, and HoldsPinned marks it or a pinned folder below it.
    private sealed class Trie
    {
        public Trie(string name, string fullPath)
        {
            Name = name;
            FullPath = fullPath;
        }

        public string Name { get; }

        public string FullPath { get; }

        public Dictionary<string, Trie> Children { get; } = new(PathComparison.Comparer);

        public List<Pending> Files { get; } = [];

        public int Count { get; set; }

        public int FirstIndex { get; set; } = int.MaxValue;

        public bool Pinned { get; set; }

        public bool HoldsPinned { get; set; }
    }
}
