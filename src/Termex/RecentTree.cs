using Shared.Core;

namespace Termex;

/// <summary>
/// Builds the Recent files list as groups of folder trees: the files under the folder the list is relative to, the files of the repository
/// that holds that folder, and all other files (see <see cref="Build"/>). A pure model: the caller passes the recent paths and the file system's
/// checks in, so the grouping, the flattening and the filter are tested without a file system. The view that draws the groups is a later step.
/// </summary>
internal static class RecentTree
{
    // A folder whose subtree holds fewer files than this gets no node of its own; its files move up (see Build).
    private const int MinFilesForNode = 3;

    /// <summary>
    /// The groups of the list, in the order Folder, Repository, Elsewhere. A group with no files is left out.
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
    /// node. A node holds its own files, in recency order, and its child folder nodes, ordered by the recency of their most recent file.
    /// </para>
    /// <para>
    /// Flattening keeps the trees short, and is applied bottom-up to the filtered files, so each rule sees the result of the rules below it. (1) A
    /// folder whose subtree holds fewer than three files gets no node: its files move up into the nearest kept ancestor's own files, with the
    /// path relative to that ancestor (for example <c>sub/b.md</c>), and they keep recency order among the ancestor's own files. (2) A node that
    /// then has no own files and exactly one child node is merged with that child into one node, named by joining the two names with <c>/</c>
    /// (<c>src/Termex</c>); the merged node takes the child's key, files and children, so a chain of such nodes merges into one. A group's root is
    /// never merged, because its name is the header.
    /// </para>
    /// <para>
    /// The filter. When <paramref name="filter"/> is not empty, only files whose file name contains it (ignoring case) are kept, before the groups
    /// are made, so the flattening applies to the filtered set and the tree stays compact.
    /// </para>
    /// </summary>
    /// <param name="files">The recent paths, most recent first. They are absolute and normalized (see <see cref="RecentFiles"/>).</param>
    /// <param name="context">The folder the groups are relative to: the active document's folder, or the browser's folder. Not empty.</param>
    /// <param name="repoRootOf">The nearest repository root at or above a folder, or null when there is none (see <see cref="Shared.Tui.RepoRoot.Nearest"/>).</param>
    /// <param name="exists">Whether a file exists. A file that does not is marked missing, not dropped.</param>
    /// <param name="home">The home folder, shown as <c>~</c>. Not empty.</param>
    /// <param name="filter">The text the file names must contain, or empty for none.</param>
    public static IReadOnlyList<RecentGroup> Build(
        IReadOnlyList<string> files,
        string context,
        Func<string, string?> repoRootOf,
        Func<string, bool> exists,
        string home,
        string filter)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(repoRootOf);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentException.ThrowIfNullOrEmpty(context);
        ArgumentException.ThrowIfNullOrEmpty(home);

        string folder = Normalize(context);
        string homeFolder = Normalize(home);
        string? repository = repoRootOf(folder) is { Length: > 0 } root ? Normalize(root) : null;

        Trie folderGroup = NewGroup(RecentGroupKind.Folder);
        Trie repositoryGroup = NewGroup(RecentGroupKind.Repository);
        Trie elsewhereGroup = NewGroup(RecentGroupKind.Elsewhere);

        for (int index = 0; index < files.Count; index++)
        {
            string full = files[index];
            string fileName = Path.GetFileName(full);
            if (!Matches(fileName, filter))
            {
                continue;
            }

            var item = new RecentFileItem(full, string.Empty, fileName, Extension(fileName), !exists(full));
            if (Within(folder, full) is { } inFolder)
            {
                Insert(folderGroup, DirectorySteps(folder, inFolder), index, item);
            }
            else if (repository is not null && Within(repository, full) is { } inRepository)
            {
                Insert(repositoryGroup, DirectorySteps(repository, inRepository), index, item);
            }
            else
            {
                Insert(elsewhereGroup, ElsewhereSteps(full, homeFolder), index, item);
            }
        }

        var groups = new List<RecentGroup>();
        AddGroup(groups, RecentGroupKind.Folder, "In " + ShortenHome(folder, homeFolder), folderGroup);
        if (repository is not null)
        {
            AddGroup(groups, RecentGroupKind.Repository, "In repository " + NameOf(repository), repositoryGroup);
        }

        AddGroup(groups, RecentGroupKind.Elsewhere, "Elsewhere", elsewhereGroup);
        return groups;
    }

    // A group's trie. Its key is the kind's name, which is also the key of the group's node.
    private static Trie NewGroup(RecentGroupKind kind) => new(kind.ToString(), kind.ToString());

    private static void AddGroup(List<RecentGroup> groups, RecentGroupKind kind, string header, Trie group)
    {
        if (group.Files.Count == 0 && group.Children.Count == 0)
        {
            return;
        }

        groups.Add(new RecentGroup(kind, header, Flatten(group, header, groupRoot: true)));
    }

    // The node of a trie node, flattened: its children are built first (bottom-up), then the merge with a single child is decided.
    private static RecentTreeNode Flatten(Trie node, string name, bool groupRoot)
    {
        var own = new List<Pending>(node.Files);
        var folders = new List<RecentTreeNode>();
        foreach (Trie child in node.Children.Values.OrderBy(child => child.FirstIndex))
        {
            if (child.Count < MinFilesForNode)
            {
                own.AddRange(Collect(child, child.Name + "/"));
            }
            else
            {
                folders.Add(Flatten(child, child.Name, groupRoot: false));
            }
        }

        IReadOnlyList<RecentFileItem> items = own.OrderBy(pending => pending.Index).Select(pending => pending.Item).ToList();
        if (!groupRoot && items.Count == 0 && folders.Count == 1)
        {
            RecentTreeNode only = folders[0];
            return new RecentTreeNode(only.Key, name + "/" + only.Name, only.Files, only.Folders);
        }

        return new RecentTreeNode(node.FullPath, name, items, folders);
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

    // The folder steps of a file in the Elsewhere group. Under home, the first step is the home node named "~". Elsewhere, the first step is
    // the drive on Windows (named "C:"); on Linux the first step is the first folder under "/".
    private static List<(string Name, string FullPath)> ElsewhereSteps(string full, string home)
    {
        if (Within(home, full) is { } underHome)
        {
            var homeSteps = new List<(string Name, string FullPath)> { ("~", home) };
            homeSteps.AddRange(DirectorySteps(home, underHome));
            return homeSteps;
        }

        string root = Path.GetPathRoot(full) ?? string.Empty;
        var steps = new List<(string Name, string FullPath)>();
        // The root is the first step, so that the path shown starts at it: the drive on Windows ("C:"), and on Unix a step with an empty name, which
        // the "/" that joins it to the next name turns into the leading "/" (/tmp/x.txt).
        string drive = Slashes(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        steps.Add((drive, root));

        steps.AddRange(DirectorySteps(root, full[root.Length..]));
        return steps;
    }

    // The folders from start down to the folder of a file, given the file's path relative to start. The last part is the file's name.
    private static List<(string Name, string FullPath)> DirectorySteps(string start, string relative)
    {
        string[] parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var steps = new List<(string Name, string FullPath)>();
        string current = start;
        for (int i = 0; i < parts.Length - 1; i++)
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
    // is the index of the most recent of them.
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
    }
}
