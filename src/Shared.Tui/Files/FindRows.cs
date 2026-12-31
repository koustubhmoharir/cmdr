using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// One row of a <see cref="FileListView"/>: an entry of a folder listing, or a row of search results grouped by folder (see <see cref="FindRows"/>).
/// </summary>
/// <param name="Entry">The entry the row stands for: a file or folder, or the folder of a directory row. The marks, the file operations and Enter act on it. It is
/// null only for a header with no folder, such as the recent files outside the folders the find knows (see <see cref="GivenRow"/>).</param>
/// <param name="Depth">The number of directory rows the row is below. A plain listing is all at depth zero.</param>
/// <param name="IsDirectory">Whether the row is a directory row: a folder of the tree of results, which can be expanded or collapsed.</param>
/// <param name="Directory">The directory part shown before the name, ending in <c>/</c>, relative to the directory row above it. Empty for a directory row.</param>
/// <param name="Name">The name shown after the directory part. A directory row's name may join several folders, such as <c>src/Termex</c>.</param>
/// <param name="Matched">The indexes into <see cref="Directory"/> followed by <see cref="Name"/> of the characters that matched the search, in order.</param>
/// <param name="Line">
/// The matching line a row shows in a content search, or null for every other row. A line row's <see cref="Entry"/> is its file's.
/// </param>
/// <param name="LineCount">
/// The number of matching lines of a file row in a content search, which is collapsed like a directory row. Zero for every other row.
/// </param>
/// <param name="Pinned">Whether the owner gives the row as pinned (see <see cref="GivenRow"/>). It is false for every other row, which is drawn as pinned
/// when <see cref="FileListView.IsPinned"/> says so of its entry.</param>
/// <param name="Faint">Whether the row is drawn faint. Only the rows the owner gives are faint.</param>
/// <param name="IsGiven">Whether the row is one the owner gives to a name find (see <see cref="GivenRow"/>), rather than a result of the search.</param>
/// <param name="IsHeader">
/// Whether the row is a header. A header is never marked, selected or given to a file operation, whatever its entry is.
/// </param>
/// <param name="Label">
/// The text drawn before the name, such as <c>Found in </c> in a header. It is drawn in the label colour, and it is not part of <see cref="Name"/>, so the
/// matched indexes do not count it. Empty for a row with no label.
/// </param>
/// <param name="Ordinal">
/// The position of a group row among the groups of its folder in its part of the rows, from zero, so that two groups of one folder are two rows. Negative
/// for every row that is not a group: an item, or a header.
/// </param>
internal sealed record FindRow(
    FolderEntry? Entry,
    int Depth,
    bool IsDirectory,
    string Directory,
    string Name,
    IReadOnlyList<int> Matched,
    ContentLine? Line = null,
    int LineCount = 0,
    bool Pinned = false,
    bool Faint = false,
    bool IsGiven = false,
    bool IsHeader = false,
    string Label = "",
    int Ordinal = -1);

/// <summary>
/// The rows of a list. A plain listing has one row per entry. Search results are grouped by folder below the searched folder (see <see cref="Runs"/>
/// for the name search and <see cref="Group"/> for the files of a content search), each group being a directory row, with the rows in it one level deeper.
/// </summary>
/// <remarks>
/// <para>
/// The rows are depth first, in the order of the results. A name search's results are grouped by <see cref="PathRuns"/>, which keeps their order: a folder is
/// a group where its results are, and the rows of a folder that matched by its own name are the folder's own row, which is not the group's. A content
/// search's files are grouped by <see cref="PathTree"/>, merging its folders and files by their best rank, so that the groups come in the order of their best
/// result.
/// </para>
/// <para>
/// Matched characters are positions in the relative path of a result, which runs from the searched folder. A row shows the end of that path:
/// the directory part and the name of a result, or the name of a directory row, which is the end of the folder's own relative path. So a
/// position maps onto the shown text by moving it back by the difference of the two lengths, and a position in the part that is not shown is
/// dropped.
/// </para>
/// </remarks>
internal static class FindRows
{
    /// <summary>
    /// The key of the header with no folder (see <see cref="FindRow.Entry"/>). A full path is rooted, so no folder has this key.
    /// </summary>
    internal const string NoFolderKey = "no folder";

    /// <summary>The rows of a plain listing, one per entry, at depth zero.</summary>
    public static List<FindRow> Plain(IEnumerable<FolderEntry> entries) =>
        entries.Select(entry => new FindRow(entry, 0, false, string.Empty, entry.Name, [])).ToList();

    /// <summary>
    /// Groups the results of a name search (best first) into runs under their folders, with <see cref="PathRuns"/>: a folder whose results come together
    /// is a directory row with its results one level deeper, and the results keep their order. A folder that matched by its own name is a row of its own,
    /// as a file is, whether or not a group of its folder shows.
    /// </summary>
    /// <param name="results">The results, best first, each with the path it was matched by.</param>
    public static List<FindRow> Runs(IReadOnlyList<FolderSearchResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        var items = new List<PathItem<FolderSearchResult>>(results.Count);
        for (int rank = 0; rank < results.Count; rank++)
        {
            items.Add(new PathItem<FolderSearchResult>(results[rank], StepsOf(results[rank]), rank, Pinned: false));
        }

        var rows = new List<FindRow>(results.Count);
        AddRuns(PathRuns.Build(items), 0, rows);
        return rows;
    }

    /// <summary>
    /// Groups the files of a content search as the results of a search are grouped by folder with <see cref="PathTree"/>: each file is a result with a score
    /// of zero and no matched positions, so the files keep the order of the search. A file row has its line count, and below it come its line rows, one per
    /// matching line in file order, at the file's depth plus one.
    /// </summary>
    /// <param name="files">The files with matching lines, in the order of the search.</param>
    public static List<FindRow> GroupContent(IReadOnlyList<ContentFileMatch> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var results = new List<FolderSearchResult>(files.Count);
        var byPath = new Dictionary<string, ContentFileMatch>(PathComparison.Comparer);
        foreach (ContentFileMatch file in files)
        {
            results.Add(new FolderSearchResult(file.Entry, file.RelativePath, 0, []));
            byPath.TryAdd(file.Entry.FullPath, file);
        }

        List<FindRow> grouped = Group(results);
        var rows = new List<FindRow>(grouped.Count);
        foreach (FindRow row in grouped)
        {
            if (row.IsDirectory || row.Entry is not { } entry || !byPath.TryGetValue(entry.FullPath, out ContentFileMatch? file))
            {
                rows.Add(row);
                continue;
            }

            rows.Add(row with { LineCount = file.Lines.Count });
            foreach (ContentLine line in file.Lines)
            {
                rows.Add(new FindRow(entry, row.Depth + 1, false, string.Empty, string.Empty, [], line));
            }
        }

        return rows;
    }

    /// <summary>
    /// The rows that are shown: those not below a collapsed row. A directory row or a file row with lines can be collapsed (see
    /// <see cref="CanCollapse"/>). The rows are in depth-first order, so the rows below a collapsed row follow it directly, and end at the
    /// first row that is not deeper.
    /// </summary>
    /// <param name="rows">The rows, as <see cref="Runs"/>, <see cref="GroupContent"/> or <see cref="Plain"/> gives them.</param>
    /// <param name="collapsed">The keys of the rows that are collapsed (see <see cref="CollapseKey"/>).</param>
    public static List<FindRow> Visible(IReadOnlyList<FindRow> rows, IReadOnlySet<string> collapsed)
    {
        var shown = new List<FindRow>(rows.Count);
        int hiddenBelow = -1;
        foreach (FindRow row in rows)
        {
            if (hiddenBelow >= 0)
            {
                if (row.Depth > hiddenBelow)
                {
                    continue;
                }

                hiddenBelow = -1;
            }

            shown.Add(row);
            if (CanCollapse(row) && collapsed.Contains(CollapseKey(row)))
            {
                hiddenBelow = row.Depth;
            }
        }

        return shown;
    }

    /// <summary>Whether a row can be collapsed and expanded: a directory row, or a file row of a content search that has lines.</summary>
    internal static bool CanCollapse(FindRow row) => row.IsDirectory || row.LineCount > 0;

    /// <summary>
    /// The key a row is collapsed by: its folder's full path. A group that is not the folder's first group has its ordinal after the path, so that two groups
    /// of one folder collapse on their own. A header with no folder has <see cref="NoFolderKey"/>.
    /// </summary>
    internal static string CollapseKey(FindRow row) => row.Entry is not { } entry
        ? NoFolderKey
        : row.Ordinal > 0 ? entry.FullPath + "#" + row.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture) : entry.FullPath;

    /// <summary>
    /// Maps the matched positions of a relative path onto the text shown at its end. The shown text is the last <paramref name="shownLength"/>
    /// characters of the path. A position in the part of the path that is not shown is dropped.
    /// </summary>
    /// <param name="positions">The matched positions in the relative path, sorted.</param>
    /// <param name="relativeLength">The length of the relative path.</param>
    /// <param name="shownLength">The length of the text shown.</param>
    internal static IReadOnlyList<int> MapPositions(IReadOnlyList<int> positions, int relativeLength, int shownLength)
    {
        var mapped = new List<int>();
        int offset = relativeLength - shownLength;
        if (offset < 0)
        {
            return mapped;
        }

        foreach (int position in positions)
        {
            if (position >= offset && position < relativeLength)
            {
                mapped.Add(position - offset);
            }
        }

        return mapped;
    }

    /// <summary>Whether a full path is a folder, or is below it.</summary>
    internal static bool IsUnder(string path, string folder)
    {
        if (PathComparison.Comparer.Equals(path, folder))
        {
            return true;
        }

        string prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && PathComparison.Comparer.Equals(path[..prefix.Length], prefix);
    }

    // Adds the rows of runs: a group is a directory row, with its entries one level deeper, and an item is a file row at the depth it is given.
    private static void AddRuns(IEnumerable<PathRunEntry<FolderSearchResult>> entries, int depth, List<FindRow> rows)
    {
        foreach (PathRunEntry<FolderSearchResult> entry in entries)
        {
            if (entry is PathRunGroup<FolderSearchResult> group)
            {
                rows.Add(DirectoryRow(group.FullPath, group.Name, depth, group.Ordinal));
                AddRuns(group.Entries, depth + 1, rows);
            }
            else if (entry is PathRunItem<FolderSearchResult> item)
            {
                rows.Add(FileRow(item.Value, item.Directory, depth));
            }
        }
    }

    /// <summary>
    /// Groups the results of a content search by folder with <see cref="PathTree"/> (see <see cref="GroupContent"/>): the results, best first, are placed under
    /// their folders, and the folders and results of each folder come in the order of their best rank.
    /// </summary>
    private static List<FindRow> Group(IReadOnlyList<FolderSearchResult> results)
    {
        var items = new List<PathItem<Ranked>>(results.Count);
        for (int rank = 0; rank < results.Count; rank++)
        {
            FolderSearchResult result = results[rank];
            items.Add(new PathItem<Ranked>(new Ranked(rank, result), StepsOf(result), rank, Pinned: false));
        }

        PathNode<Ranked> tree = PathTree.Build(items, []);
        var rows = new List<FindRow>();
        Emit(tree, isBase: true, depth: 0, rows);
        return rows;
    }

    // The folders of a result's relative path, from the search folder down. Each folder's full path is taken from the result's own path, so the
    // folders of the tree and the entries share their paths. The result's own name is not a step.
    private static List<PathStep> StepsOf(FolderSearchResult result)
    {
        string[] parts = result.RelativePath.Split('/');
        var steps = new PathStep[parts.Length - 1];
        string path = result.Entry.FullPath;
        for (int step = parts.Length - 2; step >= 0; step--)
        {
            path = Path.GetDirectoryName(path) ?? path;
            steps[step] = new PathStep(parts[step], path);
        }

        return [.. steps];
    }

    // The rows of a node: its directory row (none for the base), then its results and its folders, merged by rank.
    private static void Emit(PathNode<Ranked> node, bool isBase, int depth, List<FindRow> rows)
    {
        int childDepth = depth;
        if (!isBase)
        {
            rows.Add(DirectoryRow(node.FullPath, node.Name, depth, 0));
            childDepth = depth + 1;
        }

        int nextFile = 0;
        int nextFolder = 0;
        while (nextFile < node.Files.Count || nextFolder < node.Folders.Count)
        {
            bool fileFirst = nextFolder >= node.Folders.Count
                || (nextFile < node.Files.Count && node.Files[nextFile].Value.Rank <= BestRank(node.Folders[nextFolder]));
            if (fileFirst)
            {
                PathFile<Ranked> file = node.Files[nextFile];
                rows.Add(FileRow(file.Value.Result, file.Directory, childDepth));
                nextFile++;
            }
            else
            {
                Emit(node.Folders[nextFolder], isBase: false, childDepth, rows);
                nextFolder++;
            }
        }
    }

    // The directory row of a folder, with the folder's own entry: its name is the last part of its path, and it has no match.
    private static FindRow DirectoryRow(string fullPath, string name, int depth, int ordinal)
    {
        string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(fullPath));
        return new FindRow(new FolderEntry(folderName, fullPath, true, false, null, null), depth, true, string.Empty, name, [], Ordinal: ordinal);
    }

    // The row of a result in a folder: its directory part and its name, with the matches that are shown.
    private static FindRow FileRow(FolderSearchResult result, string directory, int depth)
    {
        string name = result.Entry.Name;
        int shown = directory.Length + name.Length;
        return new FindRow(result.Entry, depth, false, directory, name, MapPositions(result.Positions, result.RelativePath.Length, shown));
    }

    // The best rank of a node: its own folder's when that matched, and the best of its results and folders below. It decides where the node goes.
    private static int BestRank(PathNode<Ranked> node)
    {
        int best = int.MaxValue;
        foreach (PathFile<Ranked> file in node.Files)
        {
            best = Math.Min(best, file.Value.Rank);
        }

        foreach (PathNode<Ranked> child in node.Folders)
        {
            best = Math.Min(best, BestRank(child));
        }

        return best;
    }

    // A result with its rank: its place in the order of the results, the best being 0.
    private sealed record Ranked(int Rank, FolderSearchResult Result);
}
