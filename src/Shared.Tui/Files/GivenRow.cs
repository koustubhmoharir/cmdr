using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>
/// A row a <see cref="FileListView"/> shows in the <see cref="FindMode.Given"/> mode, as the owner gives it (see <see cref="FileListView.ShowGiven"/>).
/// The fields are those of a find's row: the entry, the depth below the directory rows above it, whether it is a directory row (which can be
/// collapsed), the directory part and the name shown, and the positions that matched in them.
/// </summary>
/// <param name="Entry">The entry the row stands for. A directory row's entry is its folder. The list reads its details, as for any entry.</param>
/// <param name="Depth">The number of directory rows the row is below. The rows are in the order given, which is depth first.</param>
/// <param name="IsDirectory">Whether the row is a directory row, which can be expanded or collapsed.</param>
/// <param name="Directory">The directory part shown before the name, ending in <c>/</c>. Empty for a directory row.</param>
/// <param name="Name">The name shown after the directory part.</param>
/// <param name="Matched">The indexes into <see cref="Directory"/> followed by <see cref="Name"/> of the characters to highlight, in order.</param>
/// <param name="Pinned">Whether the row is pinned: it has a bullet before its name.</param>
/// <param name="Faint">Whether the row is drawn faint, such as a file that is missing.</param>
public sealed record GivenRow(
    FolderEntry Entry,
    int Depth,
    bool IsDirectory,
    string Directory,
    string Name,
    IReadOnlyList<int> Matched,
    bool Pinned = false,
    bool Faint = false);
