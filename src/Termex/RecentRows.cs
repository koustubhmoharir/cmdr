using Shared.Core;
using Shared.Tui.Files;

namespace Termex;

/// <summary>
/// Turns the groups of the recent files (see <see cref="RecentTree"/>) into the rows the browser's find lists above its results (see
/// <see cref="FileListView.GivenSource"/>). Pure: the entry of a path is given by a function, so the rows are tested without a file system.
/// </summary>
/// <remarks>
/// The rows are depth first, as the groups' trees are. An In or In repository group starts with a header row for its folder, whose label and path are
/// the group's, and its files and child folders are one level deeper. The Elsewhere group has no row of its own, so its files and folders are at
/// depth 0. A folder node is a directory row whose key is its full path, and its files and child folders are one level deeper than it. A file row
/// shows its directory part relative to its node and its name, and the characters of the name that the find matched.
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
            if (group.Base is { } folder)
            {
                rows.Add(new GivenRow(entryOf(folder, true), 0, true, string.Empty, group.Text, [], IsHeader: true, Label: group.Label));
                AddChildren(group.Root, 1, entryOf, rows);
            }
            else
            {
                AddChildren(group.Root, 0, entryOf, rows);
            }
        }

        return rows;
    }

    // The files of a node, then its child folders, each folder's own rows before the next one. The files and folders are at the given depth.
    private static void AddChildren(RecentTreeNode node, int depth, Func<string, bool, FolderEntry> entryOf, List<GivenRow> rows)
    {
        foreach (RecentFileItem file in node.Files)
        {
            // The positions are into the name, and the directory part is shown before it.
            IReadOnlyList<int> matched = file.Matched.Select(position => position + file.Directory.Length).ToArray();
            rows.Add(new GivenRow(entryOf(file.FullPath, false), depth, false, file.Directory, file.FileName, matched, Pinned: file.Pinned, Faint: file.Missing));
        }

        foreach (RecentTreeNode child in node.Folders)
        {
            rows.Add(new GivenRow(entryOf(child.Key, true), depth, true, string.Empty, child.Name, [], Pinned: child.Pinned, Faint: child.Missing));
            AddChildren(child, depth + 1, entryOf, rows);
        }
    }
}
