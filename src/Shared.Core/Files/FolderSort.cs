namespace Shared.Core;

/// <summary>
/// The order in which a file browser lists entries. Folders come before files in both directions, so that a descending sort
/// still shows folders first. Ties are broken by name in ascending order in both directions, and then by the full path, because
/// search results can repeat a name.
/// </summary>
public static class FolderSort
{
    /// <summary>Orders the entries by <paramref name="column"/>, folders first.</summary>
    /// <param name="entries">The entries to order. They are not changed.</param>
    /// <param name="column">The column to order by.</param>
    /// <param name="ascending">False to reverse the column's order. Folders still come first, and ties stay in name order.</param>
    /// <returns>A new array with the entries in order.</returns>
    public static FolderEntry[] Sort(IEnumerable<FolderEntry> entries, FolderSortColumn column, bool ascending)
    {
        ArgumentNullException.ThrowIfNull(entries);

        FolderEntry[] sorted = entries.ToArray();
        Array.Sort(sorted, (a, b) => Compare(a, b, column, ascending));
        return sorted;
    }

    private static int Compare(FolderEntry a, FolderEntry b, FolderSortColumn column, bool ascending)
    {
        if (a.IsFolder != b.IsFolder)
        {
            return a.IsFolder ? -1 : 1;
        }

        int order = column switch
        {
            FolderSortColumn.Name => StringComparer.CurrentCulture.Compare(a.Name, b.Name),
            FolderSortColumn.Type => StringComparer.CurrentCulture.Compare(a.Extension, b.Extension),
            FolderSortColumn.Size => Nullable.Compare(a.Size, b.Size),
            FolderSortColumn.Modified => Nullable.Compare(a.Modified, b.Modified),
            _ => throw new ArgumentOutOfRangeException(nameof(column), column, null),
        };

        if (order != 0)
        {
            return ascending ? Math.Sign(order) : -Math.Sign(order);
        }

        return TieBreak(a, b);
    }

    private static int TieBreak(FolderEntry a, FolderEntry b)
    {
        int byName = StringComparer.CurrentCulture.Compare(a.Name, b.Name);
        if (byName != 0)
        {
            return byName;
        }

        int byOrdinalName = StringComparer.Ordinal.Compare(a.Name, b.Name);
        return byOrdinalName != 0 ? byOrdinalName : StringComparer.Ordinal.Compare(a.FullPath, b.FullPath);
    }
}
