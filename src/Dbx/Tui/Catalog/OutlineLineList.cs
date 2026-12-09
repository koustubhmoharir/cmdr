using System.Collections;
using Dbx.Core.Catalog;

namespace Dbx.Tui;

/// <summary>
/// The lines of the outline at one width, as a list whose lines are computed on access. Its count and its indexer come from an
/// <see cref="OutlineLayout"/>; an object's line is built the first time it is read and kept for this list, so a view that draws a
/// screen builds only the lines on it.
/// </summary>
internal sealed class OutlineLineList : IReadOnlyList<OutlineLine>
{
    private readonly OutlineLayout _layout;
    private readonly Func<CatalogObject, OutlineLine> _objectLine;
    private readonly Dictionary<int, OutlineLine> _built = new();

    /// <summary>Creates the list over a layout.</summary>
    /// <param name="layout">The layout of the lines.</param>
    /// <param name="objectLine">Builds the line of an object at the list's width.</param>
    public OutlineLineList(OutlineLayout layout, Func<CatalogObject, OutlineLine> objectLine)
    {
        _layout = layout;
        _objectLine = objectLine;
    }

    /// <inheritdoc/>
    public int Count => _layout.Count;

    /// <summary>The line at an index. An object's line is built on its first read.</summary>
    /// <param name="index">The index of the line, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not a line of the list.</exception>
    public OutlineLine this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

            if (_layout.Single is { } single)
            {
                return single;
            }

            if (_layout.TryDetail(index, out OutlineLine? detail))
            {
                return detail!;
            }

            int visible = _layout.ObjectAt(index);
            if (!_built.TryGetValue(visible, out OutlineLine? line))
            {
                line = _objectLine(_layout.Objects[visible]);
                _built[visible] = line;
            }

            return line;
        }
    }

    /// <inheritdoc/>
    public IEnumerator<OutlineLine> GetEnumerator()
    {
        for (int index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
