namespace Dbx.Core.Schema;

/// <summary>Where an object's columns are: not loaded, being loaded, loaded or failed to load.</summary>
public enum ColumnState
{
    /// <summary>Never requested, or cleared by <see cref="SchemaColumns.Clear"/>.</summary>
    NotLoaded,

    /// <summary>Handed out by <see cref="SchemaColumns.Request"/> and not yet answered.</summary>
    Loading,

    /// <summary>Loaded; the columns are known, possibly none.</summary>
    Loaded,

    /// <summary>The load failed. It is not requested again until the cache is cleared.</summary>
    Failed,
}

/// <summary>
/// The column cache of one connection tab: the state of each object's columns and the columns once they are loaded. It is
/// single-threaded; the caller owns it on one thread. Objects are keyed by exact name.
/// </summary>
/// <remarks>
/// The usual cycle: <see cref="Request"/> gives the objects that need a load (they are now <see cref="ColumnState.Loading"/>);
/// the caller loads them and reports <see cref="Loaded"/> or <see cref="Failed"/>. Requests for loading, loaded or failed objects
/// return nothing for them.
/// </remarks>
public sealed class SchemaColumns
{
    private readonly Dictionary<SchemaObject, ObjectEntry> entries = new();

    /// <summary>
    /// The objects among <paramref name="objects"/> whose columns are not loaded. Each returned object is now loading, so a second
    /// request before the answer does not return it again. Duplicates in the input are returned once.
    /// </summary>
    /// <param name="objects">The objects whose columns are wanted.</param>
    /// <returns>The objects to load, in the order given.</returns>
    public IReadOnlyList<SchemaObject> Request(IEnumerable<SchemaObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var needed = new List<SchemaObject>();
        foreach (SchemaObject obj in objects)
        {
            if (StateOf(obj) == ColumnState.NotLoaded)
            {
                entries[obj] = new ObjectEntry(ColumnState.Loading, []);
                needed.Add(obj);
            }
        }

        return needed;
    }

    /// <summary>
    /// Records the outcome of a load. Every object in <paramref name="objects"/> becomes loaded; an object missing from
    /// <paramref name="columns"/> (one that no longer exists) becomes loaded with no columns.
    /// </summary>
    /// <param name="objects">The objects that were loaded, normally those returned by <see cref="Request"/>.</param>
    /// <param name="columns">The columns found, by object, in ordinal order. Objects not in it have none.</param>
    public void Loaded(IEnumerable<SchemaObject> objects, IReadOnlyDictionary<SchemaObject, IReadOnlyList<SchemaColumn>> columns)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(columns);
        foreach (SchemaObject obj in objects)
        {
            IReadOnlyList<SchemaColumn> found = columns.TryGetValue(obj, out IReadOnlyList<SchemaColumn>? list) ? list : [];
            entries[obj] = new ObjectEntry(ColumnState.Loaded, found);
        }
    }

    /// <summary>Records that the load of these objects failed. They are not requested again until <see cref="Clear"/>.</summary>
    /// <param name="objects">The objects whose load failed.</param>
    public void Failed(IEnumerable<SchemaObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        foreach (SchemaObject obj in objects)
        {
            entries[obj] = new ObjectEntry(ColumnState.Failed, []);
        }
    }

    /// <summary>Forgets every object. The next <see cref="Request"/> returns them again; used by a schema refresh.</summary>
    public void Clear() => entries.Clear();

    /// <summary>The state of an object's columns.</summary>
    /// <param name="obj">The object.</param>
    public ColumnState StateOf(SchemaObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return entries.TryGetValue(obj, out ObjectEntry? entry) ? entry.State : ColumnState.NotLoaded;
    }

    /// <summary>The columns of an object, in ordinal order, when it is loaded.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The columns, or null when the object is not loaded.</returns>
    public IReadOnlyList<SchemaColumn>? ColumnsOf(SchemaObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return entries.TryGetValue(obj, out ObjectEntry? entry) && entry.State == ColumnState.Loaded ? entry.Columns : null;
    }

    private sealed record ObjectEntry(ColumnState State, IReadOnlyList<SchemaColumn> Columns);
}
