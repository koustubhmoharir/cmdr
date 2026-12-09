namespace Dbx.Core.Catalog;

/// <summary>
/// The order of a listing: by schema, then by name, each compared ordinal ignoring case, then ordinal (so names that differ only by case
/// keep a fixed order). A null schema sorts first. Every catalog sorts its listing with it, so that the listings agree.
/// </summary>
internal static class CatalogOrder
{
    /// <summary>The comparer of object references in listing order.</summary>
    public static IComparer<CatalogObjectRef> Refs { get; } = Comparer<CatalogObjectRef>.Create(Compare);

    /// <summary>Compares two references: schema, then name.</summary>
    /// <param name="left">The first reference.</param>
    /// <param name="right">The second reference.</param>
    public static int Compare(CatalogObjectRef left, CatalogObjectRef right)
    {
        int bySchema = CompareText(left.Schema, right.Schema);
        return bySchema != 0 ? bySchema : CompareText(left.Name, right.Name);
    }

    // Ordinal ignoring case, then ordinal; null first.
    private static int CompareText(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : -1) : 1;
        }

        int ignoringCase = string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
        return ignoringCase != 0 ? ignoringCase : string.CompareOrdinal(left, right);
    }
}
