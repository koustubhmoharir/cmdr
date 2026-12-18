namespace Shared.Core;

/// <summary>One entry of a <see cref="PathRuns"/> result: an item, or a group of items under a folder.</summary>
public abstract record PathRunEntry<T>;

/// <summary>An item of a <see cref="PathRuns"/> result, in the place it was given.</summary>
/// <param name="Value">The item's value, as it was given.</param>
/// <param name="Directory">The directory part relative to the enclosing group's folder, or to the base when the item is not in a group, ending in <c>/</c>. Empty
/// when the item is in the folder of its enclosing group. An item of a folder that was too small for a group carries that folder's path, such as <c>sub/</c>.</param>
public sealed record PathRunItem<T>(T Value, string Directory) : PathRunEntry<T>;

/// <summary>A group of items under one folder, which is shown as a folder's row with its items below it (see <see cref="PathRuns"/>).</summary>
/// <param name="FullPath">The full path of the group's folder.</param>
/// <param name="Name">The name of the folder relative to the enclosing group, with <c>/</c> as the separator. A group that merged with the group below it joins
/// their names, such as <c>src/Termex</c>.</param>
/// <param name="Ordinal">The position of the group among the groups of the same folder in the result, in order: zero for the first.</param>
/// <param name="Entries">The items and the groups of this group, in the order they were given.</param>
public sealed record PathRunGroup<T>(string FullPath, string Name, int Ordinal, IReadOnlyList<PathRunEntry<T>> Entries) : PathRunEntry<T>;

/// <summary>
/// Groups items, given in the order they are to be shown, into runs under their folders, without changing their order. A run of items under one folder
/// becomes a group when there are at least <see cref="PathTree"/>'s minimum of three of them, counting those in the folders below it; otherwise its items are
/// shown in the enclosing group, with their directory part. It is the grouping of the find's rows, where a folder's group is shown where its first item
/// is, so the rows keep the order of their score.
/// </summary>
/// <remarks>
/// <para>
/// The grouping is one pass over the items with a stack of the open folders. An item closes the open folders that do not hold it, opens the folders of its
/// steps that are not open yet, and joins the innermost one. So a folder whose items are interrupted by an item of another folder is two runs, and each run
/// is a group of its own, or is shown in its parent when it is small. The base is never a group: its items are the result's own.
/// </para>
/// <para>
/// A group with only one entry, which is another group, is merged with it into one group named by joining the two names (<c>src/Termex</c>). The base's
/// items and groups are the result. An item keeps its order, and a group is placed where its first item was.
/// </para>
/// <para>
/// The cost is proportional to the steps of the items: a small folder's items are copied once for each folder they are moved up through.
/// </para>
/// </remarks>
public static class PathRuns
{
    /// <summary>Groups the items into runs under their folders, as described in <see cref="PathRuns"/>.</summary>
    /// <typeparam name="T">The type of the caller's item value.</typeparam>
    /// <param name="items">The items, in the order they are to be shown. Their order keys and pins are not read: the caller orders them already.</param>
    /// <returns>The base's items and groups, in the order of the items.</returns>
    public static IReadOnlyList<PathRunEntry<T>> Build<T>(IEnumerable<PathItem<T>> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        // The stack holds the base at its bottom, then the open folders from the outermost to the innermost.
        var stack = new List<Frame<T>> { new(string.Empty, string.Empty) };
        foreach (PathItem<T> item in items)
        {
            int shared = 0;
            while (shared < item.Steps.Count
                && shared + 1 < stack.Count
                && PathComparison.Comparer.Equals(stack[shared + 1].FullPath, item.Steps[shared].FullPath))
            {
                shared++;
            }

            while (stack.Count > shared + 1)
            {
                Close(stack);
            }

            for (int step = shared; step < item.Steps.Count; step++)
            {
                stack.Add(new Frame<T>(item.Steps[step].FullPath, item.Steps[step].Name));
            }

            // Every open folder counts the item, so that a folder closed later knows how many items are below it.
            for (int open = 1; open < stack.Count; open++)
            {
                stack[open].Count++;
            }

            stack[^1].Entries.Add(new PathRunItem<T>(item.Value, string.Empty));
        }

        while (stack.Count > 1)
        {
            Close(stack);
        }

        return Number(stack[0].Entries, new Dictionary<string, int>(PathComparison.Comparer));
    }

    // Closes the innermost open folder and adds what it holds to the folder that encloses it. A folder with fewer than the minimum items is dissolved: its
    // items move up with its name before their directory part. Any other folder becomes a group, which merges with the only group it holds.
    private static void Close<T>(List<Frame<T>> stack)
    {
        Frame<T> frame = stack[^1];
        stack.RemoveAt(stack.Count - 1);
        List<PathRunEntry<T>> enclosing = stack[^1].Entries;
        if (frame.Count < PathTree.MinItemsForNode)
        {
            // A folder this small holds no group, since a group holds the minimum of items itself, so every entry is an item.
            string prefix = frame.Name + "/";
            foreach (PathRunItem<T> item in frame.Entries.Cast<PathRunItem<T>>())
            {
                enclosing.Add(item with { Directory = prefix + item.Directory });
            }

            return;
        }

        if (frame.Entries is [PathRunGroup<T> only])
        {
            enclosing.Add(new PathRunGroup<T>(only.FullPath, frame.Name + "/" + only.Name, -1, only.Entries));
            return;
        }

        enclosing.Add(new PathRunGroup<T>(frame.FullPath, frame.Name, -1, frame.Entries));
    }

    // Numbers the groups of each folder in the order they are shown, which is the order of the result. A group's ordinal is set here, once the merges are done.
    private static List<PathRunEntry<T>> Number<T>(IEnumerable<PathRunEntry<T>> entries, Dictionary<string, int> ordinals)
    {
        var numbered = new List<PathRunEntry<T>>();
        foreach (PathRunEntry<T> entry in entries)
        {
            if (entry is PathRunGroup<T> group)
            {
                int ordinal = ordinals.GetValueOrDefault(group.FullPath);
                ordinals[group.FullPath] = ordinal + 1;
                numbered.Add(new PathRunGroup<T>(group.FullPath, group.Name, ordinal, Number(group.Entries, ordinals)));
            }
            else
            {
                numbered.Add(entry);
            }
        }

        return numbered;
    }

    // An open folder of the stack: its folder, its name relative to the folder that encloses it, the entries it holds so far, and the number of items in it
    // and below it.
    private sealed class Frame<T>
    {
        public Frame(string fullPath, string name)
        {
            FullPath = fullPath;
            Name = name;
        }

        public string FullPath { get; }

        public string Name { get; }

        public List<PathRunEntry<T>> Entries { get; } = [];

        public int Count { get; set; }
    }
}
