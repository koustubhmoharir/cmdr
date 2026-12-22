using System.Collections.Immutable;

namespace Mdedit.Core.Render;

/// <summary>
/// The containers that are open while a lowering walks a document, and the count of the leaf blocks it has made, from which each
/// leaf gets its chain of containers.
/// </summary>
internal sealed class ContainerStack
{
    private readonly List<Frame> _frames = [];

    /// <summary>One open container: its entry, how many leaves had been made when it opened, and for a list item whether its list is loose.</summary>
    private readonly record struct Frame(Container Entry, int LeavesAtEntry, bool ListIsLoose);

    /// <summary>The number of leaves made.</summary>
    public int LeafCount { get; private set; }

    /// <summary>The number of open bullet items.</summary>
    public int BulletDepth
    {
        get
        {
            int depth = 0;
            foreach (Frame frame in _frames)
            {
                if (frame.Entry.Kind == ContainerKind.BulletItem)
                {
                    depth++;
                }
            }

            return depth;
        }
    }

    public void Open(Container entry, bool listIsLoose) => _frames.Add(new Frame(entry, LeafCount, listIsLoose));

    public void Close() => _frames.RemoveAt(_frames.Count - 1);

    /// <summary>
    /// The containers of the next leaf, outermost first, which is counted: whether it is the first leaf of each, and the offset of
    /// a written marker made relative to the leaf. Also whether it sits in a tight list item and is the first leaf of its
    /// innermost item.
    /// </summary>
    /// <param name="start">The absolute offset of the leaf.</param>
    public (ImmutableArray<Container> Chain, bool Tight, bool FirstInItem) Leaf(int start)
    {
        var chain = ImmutableArray.CreateBuilder<Container>(_frames.Count);
        bool tight = false;
        bool firstInItem = false;
        foreach (Frame frame in _frames)
        {
            Container entry = frame.Entry with { IsFirstLeaf = frame.LeavesAtEntry == LeafCount };
            if (entry.Kind is ContainerKind.BulletItem or ContainerKind.OrderedItem)
            {
                tight = !frame.ListIsLoose;
                firstInItem = entry.IsFirstLeaf;
                if (entry.Kind == ContainerKind.OrderedItem && !entry.IsGenerated)
                {
                    entry = entry with { MarkerOffset = entry.MarkerOffset - start };
                }
            }

            chain.Add(entry);
        }

        LeafCount++;
        return (chain.MoveToImmutable(), tight, firstInItem);
    }
}
