using Shared.Core;

namespace Termex;

/// <summary>
/// Builds the Recent files list as groups of folder trees: the files under the folder the list is relative to, the files of the repository
/// that holds that folder, and all other files (see <see cref="Build"/>). A pure model: the caller passes the recent paths, the pinned paths and
/// the file system's checks in, so the grouping, the flattening and the filter are tested without a file system. The folder trees are made by
/// <see cref="PathTree"/>; this class decides the groups, their bases and their headers, and the pins. The view that draws the groups is a later step.
/// </summary>
internal static class RecentTree
{
    /// <summary>
    /// The groups of the list, in the order Folder, Repository, Elsewhere. A group with nothing to show is left out.
    /// <para>
    /// Grouping. Every file is in exactly one group. A file under <paramref name="context"/> is in the Folder group, headed <c>Recent in</c> and the
    /// folder, with the home folder shown as <c>~</c>. Otherwise a file under the nearest repository root of the context is in the Repository
    /// group, headed <c>Recent in</c> and the root's path. When the context is that root, the Folder group already holds all of its files, so no
    /// Repository group is made. Every other file is in the Elsewhere group, headed <c>Recent elsewhere</c>, which has no path. Without a repository
    /// there is no Repository group.
    /// </para>
    /// <para>
    /// Trees. Inside a group the files are placed by their folders relative to the group's base: the context, the repository root, or the file
    /// system root for Elsewhere. In Elsewhere the home folder is one step named <c>~</c>, so a file under home keeps its home-relative path, and
    /// a file elsewhere keeps its path from the file system root (on Windows the drive is the first node). The tree of each group is made and
    /// flattened by <see cref="PathTree"/>: each folder that holds enough files is a node, a folder with too few is flattened into its parent, and
    /// a chain of nodes with nothing else merges into one. Among the own files, pinned files come first, then the others, each part in recency
    /// order. The child folder nodes are ordered by pinned first, then by the recency of their most recent file.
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
    /// The filter. When <paramref name="filter"/> has words, only files whose file name matches them fuzzily are kept, as <see cref="FolderSearchRun"/>
    /// matches a name, and a group is made of the files that match. The positions of the match are kept with each file, for its highlight. Its files are
    /// not a tree then: they are ordered by their score, with the pinned ones first among equal scores and then the more recent, and grouped into runs by
    /// <see cref="PathRuns"/>, so that the rows keep the order of the scores. The pinned folders are not shown as folders then, and a group is shown only
    /// for its matching files.
    /// </para>
    /// <para>
    /// The keep check. <paramref name="keep"/> decides which files and pinned folders are shown at all, such as the files under a hidden folder or
    /// outside the folder a find is narrowed to. A pinned file that it refuses is not a pinned folder either: it is left out.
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
    /// <param name="filter">The words the file names must match, as <see cref="FuzzyQuery.Parse"/> reads them, or blank for none.</param>
    /// <param name="keep">Whether a path is shown, given the path and whether it is a folder. Asked for each file and each pinned folder.</param>
    public static IReadOnlyList<RecentGroup> Build(
        IReadOnlyList<string> files,
        string context,
        Func<string, string?> repoRootOf,
        Func<string, bool> exists,
        Func<string, bool> folderExists,
        IReadOnlySet<string> pinned,
        string home,
        string filter,
        Func<string, bool, bool> keep)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(repoRootOf);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(folderExists);
        ArgumentNullException.ThrowIfNull(pinned);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(keep);
        ArgumentException.ThrowIfNullOrEmpty(context);
        ArgumentException.ThrowIfNullOrEmpty(home);

        string folder = Normalize(context);
        string homeFolder = Normalize(home);
        string? repository = repoRootOf(folder) is { Length: > 0 } root ? Normalize(root) : null;
        FuzzyQuery query = FuzzyQuery.Parse(filter);
        bool filtering = !query.IsEmpty;

        var members = new Dictionary<RecentGroupKind, Members>
        {
            [RecentGroupKind.Folder] = new(),
            [RecentGroupKind.Repository] = new(),
            [RecentGroupKind.Elsewhere] = new(),
        };

        // The group of a path and the steps to its node in that group. A file's steps end at its folder, and a folder's include the folder itself.
        (RecentGroupKind Kind, List<PathStep> Steps) Locate(string path, bool isFolder)
        {
            if (PathComparison.Comparer.Equals(path, folder))
            {
                return (RecentGroupKind.Folder, []);
            }

            if (Within(folder, path) is { } inFolder)
            {
                return (RecentGroupKind.Folder, Steps(folder, inFolder, isFolder));
            }

            if (repository is not null && PathComparison.Comparer.Equals(path, repository))
            {
                return (RecentGroupKind.Repository, []);
            }

            // A folder that holds the context is an ancestor of it, and goes to Elsewhere even when it is under the repository.
            if (Within(path, folder) is null && repository is not null && Within(repository, path) is { } inRepository)
            {
                return (RecentGroupKind.Repository, Steps(repository, inRepository, isFolder));
            }

            return (RecentGroupKind.Elsewhere, ElsewhereSteps(path, homeFolder, isFolder));
        }

        // The files of the list. A path that is also a pinned path is marked pinned.
        var listed = new HashSet<string>(files, PathComparison.Comparer);
        for (int index = 0; index < files.Count; index++)
        {
            string full = files[index];
            string fileName = Path.GetFileName(full);
            if (!keep(full, false))
            {
                continue;
            }

            // The name is matched once here, and its positions and score are kept for the rows' highlight and order.
            IReadOnlyList<int> matched = [];
            int score = 0;
            if (filtering)
            {
                if (!FuzzyMatch.TryMatch(query, fileName, 0, out FuzzyResult? match))
                {
                    continue;
                }

                matched = match.Positions;
                score = match.Score;
            }

            var item = new RecentFileItem(full, string.Empty, fileName, Extension(fileName), !exists(full), pinned.Contains(full), matched);
            (RecentGroupKind kind, List<PathStep> steps) = Locate(full, isFolder: false);
            members[kind].Items.Add(new PathItem<RecentFileItem>(item, steps, index, item.Pinned));
            members[kind].Scores[full] = score;
        }

        // The pinned folders. Each one is given to its group as a pin, when the check keeps it; while filtering, the pins without a matching file are left out
        // there. A pinned file that is listed is not a folder, even when the check refused it.
        foreach (string pin in pinned)
        {
            string path = Normalize(pin);
            if (listed.Contains(path) || !keep(path, true))
            {
                continue;
            }

            (RecentGroupKind kind, List<PathStep> steps) = Locate(path, isFolder: true);
            members[kind].Pins.Add(steps);
        }

        var groups = new List<RecentGroup>();
        AddGroup(groups, RecentGroupKind.Folder, "Recent in ", ShortenHome(folder, homeFolder), members[RecentGroupKind.Folder], folder, filtering, folderExists);
        if (repository is not null)
        {
            AddGroup(groups, RecentGroupKind.Repository, "Recent in ", ShortenHome(repository, homeFolder), members[RecentGroupKind.Repository], repository, filtering, folderExists);
        }

        AddGroup(groups, RecentGroupKind.Elsewhere, "Recent elsewhere", string.Empty, members[RecentGroupKind.Elsewhere], null, filtering, folderExists);
        return groups;
    }

    // The items, pins and scores of one group, before its tree or runs are built. A score is kept for each item, by its path, and is zero without words.
    private sealed class Members
    {
        public List<PathItem<RecentFileItem>> Items { get; } = [];

        public List<IReadOnlyList<PathStep>> Pins { get; } = [];

        public Dictionary<string, int> Scores { get; } = [];
    }

    // Builds a group and adds it, unless it has nothing to show. Without words the group is a tree, with its pinned folders. With words its files are runs
    // in the order of their score, which pinned folders do not take part in (see Ranked).
    private static void AddGroup(
        List<RecentGroup> groups,
        RecentGroupKind kind,
        string label,
        string text,
        Members members,
        string? baseFolder,
        bool filtering,
        Func<string, bool> folderExists)
    {
        if (filtering)
        {
            IReadOnlyList<PathRunEntry<RecentFileItem>> runs = PathRuns.Build(Ranked(members));
            if (runs.Count > 0)
            {
                groups.Add(new RecentGroup(kind, label, text, null, baseFolder, runs));
            }

            return;
        }

        PathNode<RecentFileItem> tree = PathTree.Build(members.Items, members.Pins);
        if (tree.Files.Count == 0 && tree.Folders.Count == 0 && !tree.Pinned)
        {
            return;
        }

        groups.Add(new RecentGroup(kind, label, text, Map(tree, kind.ToString(), label + text, isGroupRoot: true, folderExists), baseFolder, []));
    }

    // The files of a group in the order of their score, best first. Among equal scores the pinned files come first, then the more recent, which is the order
    // they were given in. The order keys are then the positions in that order, so that PathRuns keeps it.
    private static List<PathItem<RecentFileItem>> Ranked(Members members) =>
        members.Items
            .OrderByDescending(item => members.Scores[item.Value.FullPath])
            .ThenBy(item => item.Pinned ? 0 : 1)
            .ThenBy(item => item.Order)
            .Select((item, rank) => item with { Order = rank })
            .ToList();

    // The view's node of a built node. A group's root is never pinned: its pin shows as the group's root, with nothing extra. The file's directory
    // comes from the tree, and a pinned folder that does not exist is marked missing.
    private static RecentTreeNode Map(PathNode<RecentFileItem> node, string key, string name, bool isGroupRoot, Func<string, bool> folderExists)
    {
        IReadOnlyList<RecentFileItem> files = node.Files.Select(file => file.Value with { Directory = file.Directory }).ToList();
        IReadOnlyList<RecentTreeNode> folders = node.Folders
            .Select(folder => Map(folder, folder.FullPath, folder.Name, isGroupRoot: false, folderExists))
            .ToList();
        bool pinned = !isGroupRoot && node.Pinned;
        return new RecentTreeNode(key, name, files, folders, pinned, pinned && !folderExists(node.FullPath));
    }

    // The folder steps of a path in the Elsewhere group. Under home, the first step is the home node named "~". Elsewhere, the first step is
    // the drive on Windows (named "C:"); on Linux the first step is the first folder under "/".
    private static List<PathStep> ElsewhereSteps(string full, string home, bool includeLast)
    {
        string? underHome = PathComparison.Comparer.Equals(full, home) ? string.Empty : Within(home, full);
        if (underHome is not null)
        {
            var homeSteps = new List<PathStep> { new("~", home) };
            homeSteps.AddRange(Steps(home, underHome, includeLast));
            return homeSteps;
        }

        string root = Path.GetPathRoot(full) ?? string.Empty;
        var steps = new List<PathStep>();
        // The root is the first step, so that the path shown starts at it: the drive on Windows ("C:"), and on Unix a step with an empty name, which
        // the "/" that joins it to the next name turns into the leading "/" (/tmp/x.txt).
        string drive = Slashes(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        steps.Add(new PathStep(drive, root));

        steps.AddRange(Steps(root, full[root.Length..], includeLast));
        return steps;
    }

    // The folders from start down to a path, given the path relative to start. The last part is the file's name for a file, so it is left out
    // unless includeLast is set, which is for a folder.
    private static List<PathStep> Steps(string start, string relative, bool includeLast)
    {
        var steps = new List<PathStep>();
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
            steps.Add(new PathStep(parts[i], current));
        }

        return steps;
    }

    /// <summary>Whether a path is the folder, or is below it.</summary>
    /// <param name="path">The path, as a full path.</param>
    /// <param name="folder">The folder, as a full path.</param>
    internal static bool IsUnder(string path, string folder) => PathComparison.Comparer.Equals(path, folder) || Within(folder, path) is not null;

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

    /// <summary>
    /// The form of a folder that headers show: <c>~</c> for the home folder, <c>~/...</c> under it, and the path with <c>/</c> separators otherwise.
    /// The browser's headers, and its found-in header, are all written with it.
    /// </summary>
    /// <param name="path">The folder, as a full path.</param>
    /// <param name="home">The home folder, as a full path.</param>
    internal static string ShortenHome(string path, string home)
    {
        if (PathComparison.Comparer.Equals(path, home))
        {
            return "~";
        }

        return Within(home, path) is { } rest ? "~/" + Slashes(rest) : Slashes(path);
    }

    // The extension without its dot, in lower case, so that a view can colour files by it without a case rule of its own.
    private static string Extension(string fileName) => Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    // The separator of the displayed paths is "/", as in the file path menu: a Windows path's backslashes become it.
    private static string Slashes(string path) => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');
}
