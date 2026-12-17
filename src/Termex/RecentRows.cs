using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// Turns the groups of the Recent list (see <see cref="RecentTree"/>) into the rows the browser's list shows in its Given mode (see
/// <see cref="FileListView.ShowGiven"/>). Pure: the entry of a path is given by a function, so the rows are tested without a file system.
/// </summary>
/// <remarks>
/// The rows are depth first, as the groups' trees are. An In or In repository group starts with a directory row for its folder, named by the
/// group's header, and its files and child folders are one level deeper. The Elsewhere group has no row of its own, so its files and folders are at
/// depth 0. A folder node is a directory row whose key is its full path, and its files and child folders are one level deeper than it. A file row
/// shows its directory part relative to its node and its name, and the characters of the name that the filter matched.
/// </remarks>
internal static class RecentRows
{
    /// <summary>
    /// The rows of the groups, in the order they are shown.
    /// </summary>
    /// <param name="groups">The groups of the list, in order (see <see cref="RecentTree.Build"/>).</param>
    /// <param name="filter">The text the file names were kept by, or empty. The characters of each file name that contain it are marked, the first
    /// occurrence only, ignoring case.</param>
    /// <param name="entryOf">The entry of a path, and whether it is a folder. The list reads the details of an entry for its columns. A path that does
    /// not exist has an entry too, with no size or time.</param>
    public static IReadOnlyList<GivenRow> Build(IReadOnlyList<RecentGroup> groups, string filter, Func<string, bool, FolderEntry> entryOf)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(entryOf);

        var rows = new List<GivenRow>();
        foreach (RecentGroup group in groups)
        {
            if (group.Base is { } folder)
            {
                rows.Add(new GivenRow(entryOf(folder, true), 0, true, string.Empty, group.Header, []));
                AddChildren(group.Root, 1, filter, entryOf, rows);
            }
            else
            {
                AddChildren(group.Root, 0, filter, entryOf, rows);
            }
        }

        return rows;
    }

    // The files of a node, then its child folders, each folder's own rows before the next one. The files and folders are at the given depth.
    private static void AddChildren(RecentTreeNode node, int depth, string filter, Func<string, bool, FolderEntry> entryOf, List<GivenRow> rows)
    {
        foreach (RecentFileItem file in node.Files)
        {
            rows.Add(new GivenRow(entryOf(file.FullPath, false), depth, false, file.Directory, file.FileName, Matched(file, filter), Pinned: file.Pinned, Faint: file.Missing));
        }

        foreach (RecentTreeNode child in node.Folders)
        {
            rows.Add(new GivenRow(entryOf(child.Key, true), depth, true, string.Empty, child.Name, [], Pinned: child.Pinned, Faint: child.Missing));
            AddChildren(child, depth + 1, filter, entryOf, rows);
        }
    }

    // The indexes into the directory part followed by the name, of the first occurrence of the filter in the name, ignoring case. The directory part
    // comes first, so the indexes of the name are offset by its length. A file that does not contain the filter, or no filter, matches nothing.
    private static IReadOnlyList<int> Matched(RecentFileItem file, string filter)
    {
        if (filter.Length == 0)
        {
            return [];
        }

        int at = file.FileName.IndexOf(filter, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? [] : Enumerable.Range(file.Directory.Length + at, filter.Length).ToArray();
    }
}
