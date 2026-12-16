namespace Termex;

/// <summary>The three groups of the Recent files list, in the order they are shown (see <see cref="RecentTree"/>).</summary>
internal enum RecentGroupKind
{
    /// <summary>The files under the folder the groups are relative to.</summary>
    Folder,

    /// <summary>The files of the repository that holds that folder, outside the folder.</summary>
    Repository,

    /// <summary>All other files, relative to the file system root.</summary>
    Elsewhere,
}

/// <summary>One group of the Recent files list: its header and the tree of files under it.</summary>
/// <param name="Kind">Which group this is.</param>
/// <param name="Header">The header text, for example <c>In ~/src</c>, <c>In repository cmdr</c> or <c>Elsewhere</c>.</param>
/// <param name="Root">The group's node. Its key is the group kind's name, and its name is the header.</param>
internal sealed record RecentGroup(RecentGroupKind Kind, string Header, RecentTreeNode Root);

/// <summary>
/// A folder node of the Recent files list, or the node of a group. It holds the files whose folder is this node, in recency order, and its
/// child folder nodes, ordered by the recency of their most recent file.
/// </summary>
/// <param name="Key">A stable key for the node: the full path of its folder, or the group kind's name for a group. A later view keeps a node's
/// collapsed state under it.</param>
/// <param name="Name">The display name, relative to the parent node, with <c>/</c> as the separator. A merged node joins the names of the folders it
/// stands for (<c>src/Termex</c>). In the Elsewhere group the home folder is <c>~</c>.</param>
/// <param name="Files">The files whose folder is this node, most recent first.</param>
/// <param name="Folders">The child folder nodes.</param>
internal sealed record RecentTreeNode(
    string Key,
    string Name,
    IReadOnlyList<RecentFileItem> Files,
    IReadOnlyList<RecentTreeNode> Folders);

/// <summary>One file of the Recent files list.</summary>
/// <param name="FullPath">The file's full path.</param>
/// <param name="Directory">The directory part of the path shown relative to the node, ending in <c>/</c>, or empty when the file is in the node's folder.</param>
/// <param name="FileName">The file's name.</param>
/// <param name="Extension">The extension without the dot, in lower case; empty when there is none. A view colours files by it.</param>
/// <param name="Missing">Whether the file does not exist (see the <c>exists</c> check of <see cref="RecentTree.Build"/>).</param>
internal sealed record RecentFileItem(string FullPath, string Directory, string FileName, string Extension, bool Missing);
