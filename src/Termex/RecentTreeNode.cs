using Shared.Core;

namespace Termex;

/// <summary>The three groups of the Recent files list, in the order they are shown (see <see cref="RecentTree"/>).</summary>
internal enum RecentGroupKind
{
    /// <summary>The files under the folder the list is relative to.</summary>
    Folder,

    /// <summary>The files of the repository that holds that folder, outside the folder.</summary>
    Repository,

    /// <summary>All other files, relative to the file system root.</summary>
    Elsewhere,
}

/// <summary>One group of the Recent files list: its header and its files, as a tree when the find has no words and as runs when it has.</summary>
/// <param name="Kind">Which group this is.</param>
/// <param name="Label">The text before the header's path, which is drawn in the label colour: <c>Recent in </c>, or <c>Recent elsewhere</c>.</param>
/// <param name="Text">The path of the header, such as <c>~/src</c> or <c>~/src/cmdr</c>. Empty for Elsewhere, whose header has no path.</param>
/// <param name="Root">The group's node when the find has no words: its key is the group kind's name, and its name is the label and the text. Null when the
/// find has words.</param>
/// <param name="Base">The folder the group is relative to: the context for Folder, the repository root for Repository, and null for Elsewhere,
/// which has no single folder of its own.</param>
/// <param name="Runs">The group's files and runs when the find has words, in the order of their score (see <see cref="PathRuns"/>). Empty when the find has
/// no words.</param>
internal sealed record RecentGroup(
    RecentGroupKind Kind,
    string Label,
    string Text,
    RecentTreeNode? Root,
    string? Base,
    IReadOnlyList<PathRunEntry<RecentFileItem>> Runs);

/// <summary>
/// A folder node of the Recent files list, or the node of a group. It holds the files whose folder is this node, in recency order, and its
/// child folder nodes, ordered by the recency of their most recent file. A pinned folder node comes first among its siblings, and it may hold
/// no file at all (see <see cref="RecentTree"/>).
/// </summary>
/// <param name="Key">A stable key for the node: the full path of its folder, or the group kind's name for a group. A later view keeps a node's
/// collapsed state under it.</param>
/// <param name="Name">The display name, relative to the parent node, with <c>/</c> as the separator. A merged node joins the names of the folders it
/// stands for (<c>src/Termex</c>). In the Elsewhere group the home folder is <c>~</c>.</param>
/// <param name="Files">The files whose folder is this node. Pinned files come first, then the others, each part most recent first.</param>
/// <param name="Folders">The child folder nodes: pinned ones first, then the others, each part in recency order (an empty pinned folder after the
/// pinned folders that have files, by its path).</param>
/// <param name="Pinned">Whether this is a pinned folder. A group's node is never pinned: its pin shows as the group's root, with nothing extra.</param>
/// <param name="Missing">Whether this is a pinned folder that does not exist. Only pinned folders can be missing: a folder with files is shown
/// through its files, which are marked missing on their own.</param>
internal sealed record RecentTreeNode(
    string Key,
    string Name,
    IReadOnlyList<RecentFileItem> Files,
    IReadOnlyList<RecentTreeNode> Folders,
    bool Pinned,
    bool Missing);

/// <summary>One file of the Recent files list.</summary>
/// <param name="FullPath">The file's full path.</param>
/// <param name="Directory">The directory part of the path shown relative to the node, ending in <c>/</c>, or empty when the file is in the node's folder.</param>
/// <param name="FileName">The file's name.</param>
/// <param name="Extension">The extension without the dot, in lower case; empty when there is none. A view colours files by it.</param>
/// <param name="Missing">Whether the file does not exist (see the <c>exists</c> check of <see cref="RecentTree.Build"/>).</param>
/// <param name="Pinned">Whether the file is pinned. A pinned file stays in the list when it is truncated, and it is listed first in its node.</param>
/// <param name="Matched">The indexes into <paramref name="FileName"/> of the characters that matched the words of the find, or none when there is no find.</param>
internal sealed record RecentFileItem(
    string FullPath,
    string Directory,
    string FileName,
    string Extension,
    bool Missing,
    bool Pinned,
    IReadOnlyList<int> Matched);
