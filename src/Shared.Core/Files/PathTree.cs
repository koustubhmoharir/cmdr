namespace Shared.Core;

/// <summary>
/// One folder on the way from a base to an item or a pinned folder: the name it is shown with, and its full path, which tells it apart from its
/// siblings. The caller gives the steps, so the caller chooses the base and how its folders are named (see <see cref="PathTree"/>).
/// </summary>
/// <param name="Name">The name the folder is shown with. An empty name is joined to the next name with <c>/</c>, so it can stand for a root.</param>
/// <param name="FullPath">The folder's full path. Two steps with the same path are the same folder.</param>
public readonly record struct PathStep(string Name, string FullPath);

/// <summary>One item to place in a <see cref="PathTree"/>: a file, or a search result.</summary>
/// <param name="Value">What the caller shows for the item. The tree does not look inside it.</param>
/// <param name="Steps">The folders from the base down to the item's folder, the base excluded. An empty list places the item in the base's own list.</param>
/// <param name="Order">The order key: a lower key comes first. A caller that lists by recency passes the recency index, and one that lists by score passes a rank.</param>
/// <param name="Pinned">Whether the item is pinned. Pinned items come first in their node, and they keep their own order key among themselves.</param>
public sealed record PathItem<T>(T Value, IReadOnlyList<PathStep> Steps, int Order, bool Pinned);

/// <summary>An item of a <see cref="PathTree"/> node, with the directory its path is shown with, relative to the node.</summary>
/// <param name="Value">The item's value, as it was given.</param>
/// <param name="Directory">The directory part relative to the node, ending in <c>/</c>, or empty when the item is in the node's own folder. An item
/// from a dissolved folder carries the path of that folder below the node (for example <c>sub/</c>).</param>
public sealed record PathFile<T>(T Value, string Directory);

/// <summary>
/// A node of a <see cref="PathTree"/>: a folder that holds items, or a folder that was pinned, or the base itself.
/// </summary>
/// <param name="FullPath">The full path of the node's folder. The base's node has the empty path, which is the caller's to name.</param>
/// <param name="Name">The name relative to the parent node, with <c>/</c> as the separator. A merged node joins the names it stands for. The base's node
/// has an empty name.</param>
/// <param name="Files">The items whose folder is this node, pinned first, then the others, each part in order-key order.</param>
/// <param name="Folders">The child nodes: pinned first, then the others by the lowest order key of the items under them. A pinned folder with no
/// item under it comes after the pinned folders that have items, by its path.</param>
/// <param name="Pinned">Whether this node is a pinned folder. The base's node is pinned only when the base itself was pinned.</param>
public sealed record PathNode<T>(string FullPath, string Name, IReadOnlyList<PathFile<T>> Files, IReadOnlyList<PathNode<T>> Folders, bool Pinned);

/// <summary>
/// Places items under their folders, and flattens the folder tree so that it stays short. The caller gives each item its folder steps, so the
/// base, and the naming of special roots such as a home folder, stay with the caller, and the rules here apply to any base. It is pure: it
/// reads no file system, and the caller checks what exists. Recent files and the browser's search results both use it.
/// <para>
/// Placement. An item goes into the node of the last folder of its steps. Every node on the way counts the items below it, and keeps the lowest
/// order key among them, so a node's position among its siblings is decided by its most important item. Equal order keys keep the order the
/// items were given in.
/// </para>
/// <para>
/// Pins. A pinned folder is given as its steps, the last of which is the folder itself. It always gets a node, even with no item under it, and
/// its node is marked <see cref="PathNode{T}.Pinned"/>. Steps that are empty mark the base itself as pinned, and add no node. A pinned folder
/// also marks every folder above it as holding a pinned folder (see the flattening below).
/// </para>
/// <para>
/// Ordering. Among the files of a node, pinned items come first, then the others, each part by order key. Among the child nodes, pinned
/// folders come first, then the others, each part by the lowest order key of the items under it; a pinned folder with no item under it has no
/// key, so it comes after the others of its part, by its full path.
/// </para>
/// <para>
/// Flattening keeps the tree short, and is applied bottom-up, so each rule sees the result of the rules below it. (1) A folder whose subtree
/// holds fewer than three items gets no node: its items move up into the nearest kept ancestor's own list, with their directory made relative to
/// that ancestor (for example <c>sub/b.md</c>), and they keep their order among the ancestor's own items. A folder that is pinned, or that holds
/// a pinned folder, is kept whatever its item count, so the pinned folder has its node. (2) A node that then has no own items and exactly one
/// child node is merged with that child into one node, named by joining the two names with <c>/</c> (<c>src/Termex</c>); the merged node takes
/// the child's full path, items and children, so a chain of such nodes merges into one. A pinned node is never merged, neither with its child
/// nor into its parent, so its own name stays. A child that is pinned is not merged into its parent either: an unpinned parent above a pinned
/// folder merges only down to the pinned folder's parent. The base's node is never merged, because the caller names it.
/// </para>
/// <para>
/// An empty name, such as the file system root's, is one step like any other: it is joined to the next name, so the root's name yields a leading
/// <c>/</c> on the path it starts.
/// </para>
/// </summary>
public static class PathTree
{
    // A folder whose subtree holds fewer items than this gets no node of its own; its items move up (see Flatten). PathRuns groups by the same minimum.
    internal const int MinItemsForNode = 3;

    /// <summary>Places the items under their folders, adds the pinned folders, and flattens the tree (see <see cref="PathTree"/>).</summary>
    /// <typeparam name="T">The type of the caller's item value.</typeparam>
    /// <param name="items">The items to place, in any order. Their steps are read, and their values are kept as given.</param>
    /// <param name="pinnedFolders">The pinned folders, each as its steps from the base, the last being the folder itself. Empty steps pin the base.
    /// The caller leaves out the pins it does not want as nodes, such as pins with nothing under them while filtering.</param>
    /// <returns>The base's node. It has an empty path and name, and it is never merged. It is returned even when it holds nothing; the caller decides
    /// whether an empty base is shown.</returns>
    public static PathNode<T> Build<T>(IEnumerable<PathItem<T>> items, IEnumerable<IReadOnlyList<PathStep>> pinnedFolders)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(pinnedFolders);

        var root = new Trie<T>(string.Empty, string.Empty);
        foreach (PathItem<T> item in items)
        {
            Insert(root, item);
        }

        foreach (IReadOnlyList<PathStep> folder in pinnedFolders)
        {
            MarkPinned(root, folder);
        }

        return Flatten(root, string.Empty, isBase: true);
    }

    // The node of a trie node, flattened: its children are flattened first (bottom-up), then the merge with a single child is decided.
    private static PathNode<T> Flatten<T>(Trie<T> node, string name, bool isBase)
    {
        var own = new List<Pending<T>>(node.Items);
        var folders = new List<PathNode<T>>();
        IOrderedEnumerable<Trie<T>> children = node.Children.Values
            .OrderBy(child => child.Pinned ? 0 : 1)
            .ThenBy(child => child.FirstOrder)
            .ThenBy(child => child.FullPath, StringComparer.Ordinal);
        foreach (Trie<T> child in children)
        {
            // A folder with fewer than three items is dissolved, except a pinned folder, or one holding a pinned folder, which needs its node.
            if (child.Count < MinItemsForNode && !child.HoldsPinned)
            {
                own.AddRange(Collect(child, child.Name + "/"));
            }
            else
            {
                folders.Add(Flatten(child, child.Name, isBase: false));
            }
        }

        IReadOnlyList<PathFile<T>> files = own
            .OrderBy(pending => pending.Pinned ? 0 : 1)
            .ThenBy(pending => pending.Order)
            .Select(pending => new PathFile<T>(pending.Value, pending.Directory))
            .ToList();

        // A pinned folder keeps its own name: it is not merged with its child, and an unpinned parent is not merged with a pinned child.
        bool pinned = node.Pinned;
        if (!isBase && !pinned && files.Count == 0 && folders.Count == 1 && !folders[0].Pinned)
        {
            PathNode<T> only = folders[0];
            return new PathNode<T>(only.FullPath, name + "/" + only.Name, only.Files, only.Folders, only.Pinned);
        }

        return new PathNode<T>(node.FullPath, name, files, folders, pinned);
    }

    // The items under a dissolved folder, with their directory made relative to the kept ancestor by the given prefix.
    private static IEnumerable<Pending<T>> Collect<T>(Trie<T> node, string prefix)
    {
        foreach (Pending<T> pending in node.Items)
        {
            yield return pending with { Directory = prefix };
        }

        foreach (Trie<T> child in node.Children.Values)
        {
            foreach (Pending<T> pending in Collect(child, prefix + child.Name + "/"))
            {
                yield return pending;
            }
        }
    }

    // Adds an item under its folder steps. Every node on the way counts the item, and keeps the lowest order key seen.
    private static void Insert<T>(Trie<T> root, PathItem<T> item)
    {
        Trie<T> node = root;
        foreach (PathStep step in item.Steps)
        {
            node = Child(node, step);
            node.Count++;
            node.FirstOrder = Math.Min(node.FirstOrder, item.Order);
        }

        node.Items.Add(new Pending<T>(item.Order, item.Pinned, item.Value, string.Empty));
    }

    // Marks the node of a pinned folder, and every node on the way as holding a pinned folder. Steps that are empty mark the base.
    private static void MarkPinned<T>(Trie<T> root, IReadOnlyList<PathStep> steps)
    {
        Trie<T> node = root;
        foreach (PathStep step in steps)
        {
            node = Child(node, step);
            node.HoldsPinned = true;
        }

        node.Pinned = true;
        node.HoldsPinned = true;
    }

    // The child of a trie node for a step, made when it is not there yet.
    private static Trie<T> Child<T>(Trie<T> node, PathStep step)
    {
        if (!node.Children.TryGetValue(step.FullPath, out Trie<T>? child))
        {
            child = new Trie<T>(step.Name, step.FullPath);
            node.Children.Add(step.FullPath, child);
        }

        return child;
    }

    // An item waiting in a node: its order key, its pinned flag, its value, and the directory it is shown with.
    private sealed record Pending<T>(int Order, bool Pinned, T Value, string Directory);

    // A folder of the tree, keyed by its full path among its siblings. Count is the number of items in its subtree, and FirstOrder is the lowest
    // order key of them. Pinned marks a pinned folder, and HoldsPinned marks it or a pinned folder below it.
    private sealed class Trie<T>
    {
        public Trie(string name, string fullPath)
        {
            Name = name;
            FullPath = fullPath;
        }

        public string Name { get; }

        public string FullPath { get; }

        public Dictionary<string, Trie<T>> Children { get; } = new(PathComparison.Comparer);

        public List<Pending<T>> Items { get; } = [];

        public int Count { get; set; }

        public int FirstOrder { get; set; } = int.MaxValue;

        public bool Pinned { get; set; }

        public bool HoldsPinned { get; set; }
    }
}
