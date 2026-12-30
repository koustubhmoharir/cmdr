using Shared.Core;

namespace Shared.Tui.Files;

/// <summary>The menus of choices that go with a <see cref="FileListView"/>: one of several, with a dot at the current one.</summary>
public static class FileListMenus
{
    // The columns the list can be sorted by, in the order of the sort menu. The name is the first, as the list's own header is.
    private static readonly (FolderSortColumn Column, string Name)[] SortChoices =
    [
        (FolderSortColumn.Name, "Name"),
        (FolderSortColumn.Type, "Type"),
        (FolderSortColumn.Size, "Size"),
        (FolderSortColumn.Modified, "Modified"),
    ];

    /// <summary>One item of a menu of choices: its name with a dot when it is the current choice, its key text, and what choosing it does.</summary>
    /// <param name="name">The name of the choice.</param>
    /// <param name="keyText">The text at the right of the item, or empty.</param>
    /// <param name="current">Whether it is the current choice.</param>
    /// <param name="choose">What choosing it does.</param>
    public static PaletteCommand Choice(string name, string keyText, bool current, Action choose) =>
        new(Marked(name, current), choose, keyText);

    /// <summary>The name of a choice, with the dot of the current one, or a blank in its place, so that the names line up.</summary>
    /// <param name="name">The name of the choice.</param>
    /// <param name="current">Whether it is the current choice.</param>
    public static string Marked(string name, bool current) => $"{(current ? "●" : " ")} {name}";

    /// <summary>
    /// The sort menu of a list: a dot at the column the list is sorted by, and the arrow of its direction as that column's key text. Choosing another
    /// column sorts by it ascending, and choosing the current one reverses it, as a click on its header does.
    /// </summary>
    /// <param name="list">The list to sort.</param>
    public static IReadOnlyList<PaletteCommand> Sort(FileListView list)
    {
        ArgumentNullException.ThrowIfNull(list);
        string arrow = list.SortAscending ? "▲" : "▼";
        return SortChoices.Select(choice =>
        {
            bool current = choice.Column == list.SortColumn;
            return Choice(choice.Name, current ? arrow : string.Empty, current, () => list.SortBy(choice.Column));
        }).ToArray();
    }
}
