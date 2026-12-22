namespace Mdedit.Core.Render;

/// <summary>
/// The source offsets of the mapped cells of one run, to ask whether one lies inside a stretch of the source. The first
/// question reads the cells; a second one sorts the offsets once, so that any number of questions stays near linear.
/// </summary>
/// <param name="run">The run.</param>
internal sealed class MappedOffsets(Run run)
{
    private bool _asked;
    private int[]? _sorted;

    /// <summary>Whether a mapped cell has an offset after <paramref name="offset"/> and before <c>offset + length</c>.</summary>
    public bool AnyInside(int offset, int length)
    {
        if (!_asked)
        {
            _asked = true;
            return run.Cells.Any(other => other.IsMapped && other.Offset > offset && other.Offset < offset + length);
        }

        if (_sorted is null)
        {
            _sorted = run.Cells.Where(cell => cell.IsMapped).Select(cell => cell.Offset).ToArray();
            Array.Sort(_sorted);
        }

        // The first offset after the one asked about.
        int found = Array.BinarySearch(_sorted, offset + 1);
        if (found < 0)
        {
            found = ~found;
        }

        return found < _sorted.Length && _sorted[found] < offset + length;
    }
}
