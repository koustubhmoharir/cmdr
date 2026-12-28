using System.Collections.Immutable;

namespace Shared.Core;

/// <summary>
/// The pending changes to an archive: the paths that are removed, and the items that are added, by their paths. It is immutable, so that
/// undo and redo keep whole states: every change makes a new value. The paths are the names in the archive and not positions in it, so the
/// changes still apply when the archive is read again.
/// </summary>
internal sealed class ArchiveEdits
{
    private ArchiveEdits(ImmutableHashSet<string> removed, ImmutableDictionary<string, ArchiveAddedItem> added)
    {
        Removed = removed;
        Added = added;
    }

    /// <summary>The state with nothing changed.</summary>
    internal static ArchiveEdits None { get; } = new(
        ImmutableHashSet.Create<string>(PathComparison.Comparer),
        ImmutableDictionary.Create<string, ArchiveAddedItem>(PathComparison.Comparer));

    /// <summary>The paths removed from the archive. Everything at or below them is removed too.</summary>
    internal ImmutableHashSet<string> Removed { get; }

    /// <summary>The items added, by their archive path. An item replaces the entry of its path, when there is one.</summary>
    internal ImmutableDictionary<string, ArchiveAddedItem> Added { get; }

    /// <summary>Whether nothing is changed.</summary>
    internal bool IsEmpty => Removed.IsEmpty && Added.IsEmpty;

    /// <summary>Whether the path, or a folder above it, is removed.</summary>
    internal bool IsRemoved(string path)
    {
        for (string current = path; ; current = ArchivePaths.Parent(current))
        {
            if (Removed.Contains(current))
            {
                return true;
            }

            if (current.Length == 0)
            {
                return false;
            }
        }
    }

    /// <summary>The state with the path marked as removed. It returns this state when the path already is.</summary>
    internal ArchiveEdits WithRemoved(string path) =>
        Removed.Contains(path) ? this : new ArchiveEdits(Removed.Add(path), Added);

    /// <summary>The state with the item at its path. The item replaces an earlier item of the same path.</summary>
    internal ArchiveEdits WithAdded(ArchiveAddedItem item) => new(Removed, Added.SetItem(item.Path, item));

    /// <summary>
    /// The state without the added items at or below any of the paths. It makes one pass over the items, and each item walks its own
    /// ancestors, so the cost does not grow with the number of paths. It returns this state when nothing is removed.
    /// </summary>
    internal ArchiveEdits WithoutAddedUnder(IReadOnlySet<string> roots)
    {
        if (roots.Count == 0 || Added.IsEmpty)
        {
            return this;
        }

        ImmutableDictionary<string, ArchiveAddedItem>.Builder builder = Added.ToBuilder();
        foreach (string key in Added.Keys)
        {
            if (IsAtOrBelowAny(key, roots))
            {
                builder.Remove(key);
            }
        }

        return builder.Count == Added.Count ? this : new ArchiveEdits(Removed, builder.ToImmutable());
    }

    /// <summary>
    /// The state made to fit a new base listing, after a refresh. An added item that conflicts with the new base is dropped, with the items
    /// below it: a folder of the base that now holds a file, a file of the base that now is a folder, or a folder above the item that is a file
    /// or a link. A conflict is not counted for an entry at or below a removed path of the base, since that entry is gone. A removed path that
    /// the base no longer has is dropped as well.
    /// </summary>
    /// <param name="baseListing">The new base listing.</param>
    /// <param name="lost">The paths of the added items that were dropped, in the order they were checked.</param>
    /// <returns>This state when nothing is dropped, otherwise the new state.</returns>
    internal ArchiveEdits Rebase(ArchiveListing baseListing, out IReadOnlyList<string> lost)
    {
        var lostPaths = new List<string>();
        ImmutableHashSet<string> removed = Removed.Where(path => baseListing.Find(path) is not null).ToImmutableHashSet(PathComparison.Comparer);
        ImmutableDictionary<string, ArchiveAddedItem>.Builder builder = Added.ToBuilder();
        var dropped = new HashSet<string>(PathComparison.Comparer);

        // Parents before their children: sorted by depth first, since a folder's name in a different case still sorts after its children.
        foreach (string path in Added.Keys.OrderBy(path => path.Count(c => c == '/')).ThenBy(path => path, StringComparer.Ordinal))
        {
            ArchiveAddedItem item = Added[path];
            if (AncestorIn(path, dropped) || ConflictsWith(baseListing, removed, path, item.Kind))
            {
                lostPaths.Add(path);
                dropped.Add(path);
                builder.Remove(path);
            }
        }

        lost = lostPaths;
        if (lostPaths.Count == 0 && removed.Count == Removed.Count)
        {
            return this;
        }

        return new ArchiveEdits(removed, builder.ToImmutable());
    }

    /// <summary>Whether an item of this kind at the path conflicts with the base, or with a folder above the path in the base.</summary>
    private static bool ConflictsWith(ArchiveListing baseListing, ImmutableHashSet<string> removed, string path, ArchiveNodeKind kind)
    {
        ArchiveNode? existing = baseListing.Find(path);
        if (existing is not null && !IsAtOrBelowAny(path, removed) && (existing.Kind == ArchiveNodeKind.Folder) != (kind == ArchiveNodeKind.Folder))
        {
            return true;
        }

        for (string above = ArchivePaths.Parent(path); above.Length > 0; above = ArchivePaths.Parent(above))
        {
            if (baseListing.Find(above) is { Kind: not ArchiveNodeKind.Folder } ancestor && !IsAtOrBelowAny(above, removed))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the path, or a folder above it, is in the set. The empty path is never a match.</summary>
    internal static bool AncestorIn(string path, HashSet<string> set)
    {
        for (string above = ArchivePaths.Parent(path); above.Length > 0; above = ArchivePaths.Parent(above))
        {
            if (set.Contains(above))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the path, or a folder above it, is in the set. The empty path, the root, is in the set only when it is given.</summary>
    internal static bool IsAtOrBelowAny(string path, IReadOnlySet<string> set)
    {
        for (string current = path; ; current = ArchivePaths.Parent(current))
        {
            if (set.Contains(current))
            {
                return true;
            }

            if (current.Length == 0)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The paths whose entries of the archive are dropped when it is saved: the removed paths, and the paths of added items that replace an
    /// entry of the base archive.
    /// </summary>
    internal IEnumerable<string> DroppedPaths(ArchiveListing baseListing)
    {
        foreach (string path in Removed)
        {
            yield return path;
        }

        foreach (string path in Added.Keys)
        {
            if (!Removed.Contains(path) && baseListing.Find(path) is not null)
            {
                yield return path;
            }
        }
    }
}

/// <summary>Path helpers for the archive tree, with '/' between the parts and the comparison of the file system.</summary>
internal static class ArchivePaths
{
    /// <summary>The folder above a path, or the empty path for a top-level entry.</summary>
    internal static string Parent(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    /// <summary>The last part of a path.</summary>
    internal static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>Whether the path is the ancestor itself or lies below it. The empty path is above everything.</summary>
    internal static bool IsAtOrBelow(string path, string ancestor)
    {
        if (ancestor.Length == 0)
        {
            return true;
        }

        return path.Length == ancestor.Length
            ? PathComparison.Comparer.Equals(path, ancestor)
            : path.Length > ancestor.Length && path[ancestor.Length] == '/' && PathComparison.Comparer.Equals(path[..ancestor.Length], ancestor);
    }
}
