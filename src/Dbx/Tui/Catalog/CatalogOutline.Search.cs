using Dbx.Core.Catalog;
using Shared.Tui;

namespace Dbx.Tui;

/// <summary>What a search target is: a part of an object's text.</summary>
internal enum OutlinePart
{
    /// <summary>An object's qualified name.</summary>
    Name,

    /// <summary>One metadata entry of an object: its key, then its value.</summary>
    Metadata,

    /// <summary>One row of a section's table (Columns, Indexes or Keys): each cell's full value, in column order.</summary>
    TableRow,

    /// <summary>One line of a view's definition.</summary>
    DefinitionLine,
}

/// <summary>
/// A place the outline search can find: an object's name, a metadata entry, a row of a section's table, or a line of a definition. The
/// <paramref name="Texts"/> are the texts that are searched, in order, with the control characters cleaned as the outline draws them.
/// </summary>
/// <param name="Object">The object the target belongs to.</param>
/// <param name="Part">What the target is.</param>
/// <param name="Section">The section of a row or a definition line; null otherwise.</param>
/// <param name="Index">The metadata entry, the row or the definition line, from 0; 0 for a name.</param>
/// <param name="Texts">The texts searched.</param>
internal sealed record OutlineTarget(CatalogObjectRef Object, OutlinePart Part, CatalogSection? Section, int Index, IReadOnlyList<string> Texts);

/// <summary>
/// A position in the order of the search's targets: the index of the visible object, then the rank of the part (the name 0, the metadata 1, a
/// section 2 plus its <see cref="CatalogSection"/>), then the index of the entry, row or line. A line of the outline has a position too, so that a
/// move goes to the targets after it or before it.
/// </summary>
/// <param name="Visible">The index of the object among the visible objects; -1 before the first object.</param>
/// <param name="Rank">The rank of the part.</param>
/// <param name="Index">The index within the part; -1 for a line that is a section's own line, before its rows.</param>
internal readonly record struct OutlinePosition(int Visible, int Rank, int Index) : IComparable<OutlinePosition>
{
    /// <summary>Orders positions: by object, then by part, then by index.</summary>
    /// <param name="other">The position compared with.</param>
    public int CompareTo(OutlinePosition other)
    {
        int order = Visible.CompareTo(other.Visible);
        if (order != 0)
        {
            return order;
        }

        order = Rank.CompareTo(other.Rank);
        return order != 0 ? order : Index.CompareTo(other.Index);
    }
}

/// <summary>
/// The search of the Tables and views outline: its targets in the outline's order, the target after or before a position, and the opening of
/// what hides a target. The search reads the listing and the loaded details only (it never loads), and it is lazy: an object's targets are read
/// when the search reaches the object, so a search over fifty thousand collapsed objects builds no line.
/// </summary>
/// <remarks>
/// The targets are, for each visible object (the filter applies): its name; when its details are loaded, whether or not the object or a section
/// is open, each metadata entry (key, then value), the rows of its Columns, Indexes and Keys tables, and the lines of a view's definition. The
/// order of a search is the order of the outline: a move goes to the first target after the cursor's line, target by target. The cursor's own
/// target is skipped whole, so a match in a later cell of the cursor's row is not found by a move from that row; a move from the row before it
/// reaches the row's first matching cell.
/// </remarks>
internal sealed partial class CatalogOutline
{
    // The sections whose rows are searched, in the order of the outline.
    private static readonly CatalogSection[] TableSections = [CatalogSection.Columns, CatalogSection.Indexes, CatalogSection.Keys];

    // The positions before every target and after every target: the start and the end of a wrapped search.
    private static readonly OutlinePosition Start = new(int.MinValue, int.MinValue, int.MinValue);
    private static readonly OutlinePosition End = new(int.MaxValue, int.MaxValue, int.MaxValue);

    /// <summary>
    /// The targets of the search in the outline's order, over the visible objects. Lazy: an object's targets are read when the enumeration reaches
    /// it. An object whose details are not loaded contributes its name alone; nothing is loaded and no line is built.
    /// </summary>
    internal IEnumerable<OutlineTarget> Targets()
    {
        IReadOnlyList<CatalogObject> objects = Visible();
        foreach (CatalogObject obj in objects)
        {
            foreach (OutlineTarget target in TargetsOf(obj))
            {
                yield return target;
            }
        }
    }

    /// <summary>
    /// The first target after <paramref name="from"/> (or the last one before it, when <paramref name="next"/> is false) whose texts match. When
    /// there is none, the first target of the outline (or the last), and <paramref name="wrapped"/> is true. Null when no target matches.
    /// </summary>
    /// <param name="from">The position the search starts from: the cursor's line (see <see cref="PositionOfLine"/>).</param>
    /// <param name="next">True to search forward; false backward.</param>
    /// <param name="matches">Whether a target matches.</param>
    /// <param name="wrapped">Whether the result is past the end (or the start, going backward) of the outline.</param>
    internal OutlineTarget? FindTarget(OutlinePosition from, bool next, Func<OutlineTarget, bool> matches, out bool wrapped)
    {
        ArgumentNullException.ThrowIfNull(matches);

        IReadOnlyList<CatalogObject> objects = Visible();
        OutlineTarget? found = next ? After(objects, from, matches) : Before(objects, from, matches);
        wrapped = false;
        if (found is null)
        {
            found = next ? After(objects, Start, matches) : Before(objects, End, matches);
            wrapped = found is not null;
        }

        return found;
    }

    /// <summary>
    /// Opens what hides a target and returns its line in the lines of the width: the object of a metadata entry, a row or a definition line; and the
    /// section of a row or a definition line. An object's name opens nothing, since it is the match itself.
    /// </summary>
    /// <param name="target">The target, from <see cref="FindTarget"/>.</param>
    /// <param name="width">The width of the view in columns.</param>
    /// <returns>The index of the target's line after the opening.</returns>
    internal int Reveal(OutlineTarget target, int width)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (target.Part != OutlinePart.Name)
        {
            Expand(target.Object);
        }

        if (target.Part is OutlinePart.TableRow or OutlinePart.DefinitionLine)
        {
            Expand(target.Object, target.Section!.Value);
        }

        int objectLine = LineOf(target.Object);
        if (target.Part == OutlinePart.Name)
        {
            return objectLine;
        }

        if (target.Part == OutlinePart.Metadata)
        {
            return objectLine + 1 + target.Index;
        }

        // The object's lines follow its line: its metadata, then each section with its rows. The section's own line is found among them.
        IReadOnlyList<OutlineLine> lines = Lines(width);
        int sectionLine = objectLine + 1;
        while (sectionLine < lines.Count
            && !(lines[sectionLine].Object == target.Object && lines[sectionLine].Kind == OutlineLineKind.Section && lines[sectionLine].Section == target.Section))
        {
            sectionLine++;
        }

        // A table's rows come after its header line; a definition's lines come straight after its section line.
        return sectionLine + (target.Part == OutlinePart.TableRow ? 2 : 1) + target.Index;
    }

    /// <summary>
    /// The position of a line in the search's order. The cursor's line is a target's position when the line is one (an object's name, a
    /// metadata entry, a table's row, a definition's line). Any other line of an object is at its section's place, before the section's rows; a
    /// line that belongs to no object is before every target.
    /// </summary>
    /// <param name="line">The index of the line in the lines of the width.</param>
    /// <param name="width">The width of the view in columns.</param>
    internal OutlinePosition PositionOfLine(int line, int width)
    {
        IReadOnlyList<OutlineLine> lines = Lines(width);
        if (line < 0 || line >= lines.Count || lines[line].Object is not { } obj || !_visibleIndex.TryGetValue(obj, out int visible))
        {
            return Start;
        }

        OutlineLine current = lines[line];
        switch (current.Kind)
        {
            case OutlineLineKind.Object:
                return new OutlinePosition(visible, 0, 0);
            case OutlineLineKind.Metadata:
                return new OutlinePosition(visible, 1, CountBefore(lines, line, OutlineLineKind.Metadata, obj, null));
            case OutlineLineKind.TableRow when current.Section is { } rowSection:
                return new OutlinePosition(visible, SectionRank(rowSection), CountBefore(lines, line, OutlineLineKind.TableRow, obj, rowSection));
            case OutlineLineKind.Text when current.Section is { } textSection:
                return new OutlinePosition(visible, SectionRank(textSection), CountBefore(lines, line, OutlineLineKind.Text, obj, textSection));
            default:
                return new OutlinePosition(visible, current.Section is { } section ? SectionRank(section) : 1, -1);
        }
    }

    // The targets of one visible object, in order: its name, its metadata, its tables' rows, and its definition's lines. Only the loaded details are
    // read; the texts are cleaned as the outline draws them.
    private IEnumerable<OutlineTarget> TargetsOf(CatalogObject obj)
    {
        CatalogObjectRef self = obj.Ref;
        yield return new OutlineTarget(self, OutlinePart.Name, null, 0, [TextWidth.Clean(OutlineFilter.Qualified(self))]);

        if (DetailsOf(self) is not { State: DetailsState.Loaded, Details: { } details })
        {
            yield break;
        }

        for (int i = 0; i < details.Metadata.Count; i++)
        {
            MetadataEntry entry = details.Metadata[i];
            yield return new OutlineTarget(self, OutlinePart.Metadata, null, i, [TextWidth.Clean(entry.Key), TextWidth.Clean(entry.Value)]);
        }

        foreach (CatalogSection section in TableSections)
        {
            IReadOnlyList<string[]> rows = OutlineLines.SectionRows(details, section);
            for (int r = 0; r < rows.Count; r++)
            {
                IReadOnlyList<string> cells = rows[r].Select(cell => TextWidth.Clean(cell)).ToList();
                yield return new OutlineTarget(self, OutlinePart.TableRow, section, r, cells);
            }
        }

        if (obj.Kind is CatalogObjectKind.View or CatalogObjectKind.MaterializedView && details.Definition is { } definition)
        {
            IReadOnlyList<string> definitionLines = OutlineLines.DefinitionLines(definition);
            for (int i = 0; i < definitionLines.Count; i++)
            {
                yield return new OutlineTarget(self, OutlinePart.DefinitionLine, CatalogSection.Definition, i, [TextWidth.Clean(definitionLines[i])]);
            }
        }
    }

    // The first matching target after a position, in the outline's order. The loop starts at the position's object and skips what comes before.
    private OutlineTarget? After(IReadOnlyList<CatalogObject> objects, OutlinePosition from, Func<OutlineTarget, bool> matches)
    {
        for (int visible = Math.Max(0, from.Visible); visible < objects.Count; visible++)
        {
            foreach (OutlineTarget target in TargetsOf(objects[visible]))
            {
                if (PositionOf(visible, target).CompareTo(from) > 0 && matches(target))
                {
                    return target;
                }
            }
        }

        return null;
    }

    // The last matching target before a position, in the outline's order. An object's targets are in order, so its scan stops at the position.
    private OutlineTarget? Before(IReadOnlyList<CatalogObject> objects, OutlinePosition from, Func<OutlineTarget, bool> matches)
    {
        for (int visible = Math.Min(from.Visible, objects.Count - 1); visible >= 0; visible--)
        {
            OutlineTarget? last = null;
            foreach (OutlineTarget target in TargetsOf(objects[visible]))
            {
                if (PositionOf(visible, target).CompareTo(from) >= 0)
                {
                    break;
                }

                if (matches(target))
                {
                    last = target;
                }
            }

            if (last is not null)
            {
                return last;
            }
        }

        return null;
    }

    private static OutlinePosition PositionOf(int visible, OutlineTarget target) => target.Part switch
    {
        OutlinePart.Name => new OutlinePosition(visible, 0, 0),
        OutlinePart.Metadata => new OutlinePosition(visible, 1, target.Index),
        _ => new OutlinePosition(visible, SectionRank(target.Section!.Value), target.Index),
    };

    private static int SectionRank(CatalogSection section) => 2 + (int)section;

    // The number of lines of the same kind, of the same object and section, directly before a line: the index of the line among its siblings.
    private static int CountBefore(IReadOnlyList<OutlineLine> lines, int line, OutlineLineKind kind, CatalogObjectRef obj, CatalogSection? section)
    {
        int count = 0;
        for (int i = line - 1; i >= 0 && lines[i].Kind == kind && lines[i].Object == obj && lines[i].Section == section; i--)
        {
            count++;
        }

        return count;
    }
}
