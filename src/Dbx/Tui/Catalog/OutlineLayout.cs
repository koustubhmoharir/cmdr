using Dbx.Core.Catalog;

namespace Dbx.Tui;

/// <summary>
/// The shape of the outline's lines for one state version: how many lines there are, where each object's line lies, and the detail
/// lines of each open object. It is built from the visible objects' index and the open objects only, so building it costs the open
/// objects and their detail lines, not the visible objects. Object lines themselves are not built here: <see cref="OutlineLineList"/>
/// builds them on access. The layout does not depend on the width, since no line's count does.
/// </summary>
internal sealed class OutlineLayout
{
    private readonly int[] _open;
    private readonly int[] _starts;
    private readonly int[] _cumulative;
    private readonly IReadOnlyList<IReadOnlyList<OutlineLine>> _details;

    /// <summary>A layout of a listing that shows objects.</summary>
    /// <param name="objects">The visible objects, in listing order.</param>
    /// <param name="indexOf">The index of each visible object in <paramref name="objects"/>.</param>
    /// <param name="open">The open visible objects: their index in <paramref name="objects"/> and their detail lines, in index order.</param>
    public OutlineLayout(
        IReadOnlyList<CatalogObject> objects,
        IReadOnlyDictionary<CatalogObjectRef, int> indexOf,
        IReadOnlyList<(int Index, IReadOnlyList<OutlineLine> Lines)> open)
    {
        Objects = objects;
        IndexOf = indexOf;
        Single = null;

        _open = new int[open.Count];
        _starts = new int[open.Count];
        _cumulative = new int[open.Count];
        var details = new IReadOnlyList<OutlineLine>[open.Count];
        int total = 0;
        for (int k = 0; k < open.Count; k++)
        {
            (int index, IReadOnlyList<OutlineLine> lines) = open[k];
            _open[k] = index;
            _starts[k] = index + total;
            total += lines.Count;
            _cumulative[k] = total;
            details[k] = lines;
        }

        _details = details;
        Count = objects.Count + total;
    }

    /// <summary>A layout of a listing that shows one status line in place of the objects: loading, a failure, or an empty state.</summary>
    /// <param name="single">The line.</param>
    public OutlineLayout(OutlineLine single)
    {
        ArgumentNullException.ThrowIfNull(single);

        Objects = [];
        IndexOf = new Dictionary<CatalogObjectRef, int>();
        Single = single;
        _open = [];
        _starts = [];
        _cumulative = [];
        _details = [];
        Count = 1;
    }

    /// <summary>The line of a status layout; null when the layout shows objects.</summary>
    public OutlineLine? Single { get; }

    /// <summary>The visible objects, in listing order.</summary>
    public IReadOnlyList<CatalogObject> Objects { get; }

    /// <summary>The index of each visible object in <see cref="Objects"/>.</summary>
    public IReadOnlyDictionary<CatalogObjectRef, int> IndexOf { get; }

    /// <summary>The number of lines.</summary>
    public int Count { get; }

    /// <summary>The line index of a visible object's line. It takes O(log open) time.</summary>
    /// <param name="index">The index of the object in <see cref="Objects"/>.</param>
    public int LineOfObject(int index)
    {
        // The open objects before the object each add their detail lines.
        int before = LowerBound(_open, index);
        return index + (before > 0 ? _cumulative[before - 1] : 0);
    }

    /// <summary>
    /// The line at <paramref name="line"/> when it is a detail line of an open object. Returns false for an object's line.
    /// </summary>
    /// <param name="line">The line index.</param>
    /// <param name="detail">The detail line, when the result is true.</param>
    public bool TryDetail(int line, out OutlineLine? detail)
    {
        int block = LastBlockStartingBefore(line);
        if (block >= 0)
        {
            int offset = line - _starts[block] - 1;
            if (offset < _details[block].Count)
            {
                detail = _details[block][offset];
                return true;
            }
        }

        detail = null;
        return false;
    }

    /// <summary>The index of the visible object whose line is at <paramref name="line"/>. Valid only for an object's line.</summary>
    /// <param name="line">The line index.</param>
    public int ObjectAt(int line)
    {
        int block = LastBlockStartingBefore(line);
        return line - (block >= 0 ? _cumulative[block] : 0);
    }

    // The last open object whose object line is before the line; its detail lines are the ones that can hold the line.
    private int LastBlockStartingBefore(int line)
    {
        int low = 0;
        int high = _starts.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_starts[middle] < line)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    // The number of entries of a sorted array that are below the value.
    private static int LowerBound(int[] sorted, int value)
    {
        int low = 0;
        int high = sorted.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (sorted[middle] < value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
