using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// Turns the groups of the recent files (see <see cref="RecentTree"/>) into the rows the browser's find lists above its results (see
/// <see cref="FileListView.GivenSource"/>). Pure: the entry of a path is given by a function, so the rows are tested without a file system.
/// </summary>
/// <remarks>
/// The rows are depth first, as the groups are. Every group starts with a header row, whose label and path are the group's, and its files and folders are one
/// level deeper. The header of Elsewhere has no folder, so it has no entry. A folder is a directory row whose key is its full path, and a group of runs is one
/// too, with its ordinal, so that two groups of one folder collapse on their own. A file row shows its directory part relative to its node or run, and the
/// characters of the name that the find matched.
/// </remarks>
internal static class RecentRows
{
    /// <summary>
    /// The rows of the groups, in the order they are shown.
    /// </summary>
    /// <param name="groups">The groups of the list, in order (see <see cref="RecentTree.Build"/>).</param>
    /// <param name="entryOf">The entry of a path, and whether it is a folder. The list reads the details of an entry for its columns. A path that does
    /// not exist has an entry too, with no size or time.</param>
    public static IReadOnlyList<GivenRow> Build(IReadOnlyList<RecentGroup> groups, Func<string, bool, FolderEntry> entryOf)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(entryOf);

        var rows = new List<GivenRow>();
        foreach (RecentGroup group in groups)
        {
            FolderEntry? folder = group.Base is { } path ? entryOf(path, true) : null;
            rows.Add(new GivenRow(folder, 0, true, string.Empty, group.Text, [], IsHeader: true, Label: group.Label));
            if (group.Root is { } root)
            {
                AddChildren(root, 1, entryOf, rows);
            }
            else
            {
                AddRuns(group.Runs, 1, entryOf, rows);
            }
        }

        return rows;
    }

    // The files of a node, then its child folders, each folder's own rows before the next one. The files and folders are at the given depth.
    private static void AddChildren(RecentTreeNode node, int depth, Func<string, bool, FolderEntry> entryOf, List<GivenRow> rows)
    {
        foreach (RecentFileItem file in node.Files)
        {
            rows.Add(FileRow(file, depth, entryOf));
        }

        foreach (RecentTreeNode child in node.Folders)
        {
            rows.Add(new GivenRow(entryOf(child.Key, true), depth, true, string.Empty, FolderName(child.Name), [], Pinned: child.Pinned, Faint: child.Missing, Ordinal: 0));
            AddChildren(child, depth + 1, entryOf, rows);
        }
    }

    // The rows of runs, in their order: a run is a folder's directory row with its rows one level deeper, and an item is a file row.
    private static void AddRuns(IEnumerable<PathRunEntry<RecentFileItem>> entries, int depth, Func<string, bool, FolderEntry> entryOf, List<GivenRow> rows)
    {
        foreach (PathRunEntry<RecentFileItem> entry in entries)
        {
            if (entry is PathRunGroup<RecentFileItem> group)
            {
                rows.Add(new GivenRow(entryOf(group.FullPath, true), depth, true, string.Empty, FolderName(group.Name), [], Ordinal: group.Ordinal));
                AddRuns(group.Entries, depth + 1, entryOf, rows);
            }
            else if (entry is PathRunItem<RecentFileItem> item)
            {
                rows.Add(FileRow(item.Value with { Directory = item.Directory }, depth, entryOf));
            }
        }
    }

    // The name a folder's row shows. The root of a Unix file system is a step with an empty name, which the separator after it turns into the leading "/" of a
    // longer path, so a row for the root itself, which holds files of several folders, is named "/".
    private static string FolderName(string name) => name.Length == 0 ? "/" : name;

    // The row of a file: its directory part and name, with the matched characters of the name moved past the directory part.
    private static GivenRow FileRow(RecentFileItem file, int depth, Func<string, bool, FolderEntry> entryOf)
    {
        IReadOnlyList<int> matched = file.Matched.Select(position => position + file.Directory.Length).ToArray();
        return new GivenRow(entryOf(file.FullPath, false), depth, false, file.Directory, file.FileName, matched, Pinned: file.Pinned, Faint: file.Missing);
    }
}
